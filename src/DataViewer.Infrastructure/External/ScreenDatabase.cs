using System.Data;
using System.Data.Common;
using System.Diagnostics;
using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;
using DataViewer.Core.Settings;
using Microsoft.Extensions.Logging;

namespace DataViewer.Infrastructure.External;

public sealed partial class ScreenDatabase(IConfigStore store, ConnectionSecrets secrets, ILogger<ScreenDatabase> logger) : IScreenDatabase
{
    public async Task<ScreenResult> ExecuteAsync(
        string connectionId, SqlStatement statement, int timeoutSeconds, bool withKeyInfo, CancellationToken ct)
    {
        var snapshot = await store.GetSnapshotAsync(ct);
        var config = ConnectionRunner.Find(snapshot, connectionId);
        var timeZone = snapshot.GetTimeZone();
        var watch = Stopwatch.StartNew();
        try
        {
            var result = await ConnectionRunner.RunAsync(
                secrets, config, config.Read, TimeSpan.FromSeconds(timeoutSeconds),
                (connection, dialect, token) => ReadAsync(connection, dialect, statement, timeoutSeconds, withKeyInfo, timeZone, token), ct);
            LogExecuted(config.Name, watch.ElapsedMilliseconds, result.Rows.Count, statement.Text);
            return result;
        }
        catch (OperationCanceledException)
        {
            LogCanceled(config.Name, watch.ElapsedMilliseconds, statement.Text);
            throw;
        }
        catch (ConnectionRunner.Failure ex)
        {
            LogFailed(config.Name, watch.ElapsedMilliseconds, ex.Message, statement.Text);
            throw ex switch
            {
                { IsConnected: false } => new ExternalDatabaseException($"「{config.Name}」に接続できません。{ex.Message}"),
                { IsTimeout: true } => new QueryTimeoutException(config.Name),
                _ => new QueryFailedException(ex.Message),
            };
        }
    }

    public async Task<IReadOnlyList<ScreenResultColumn>> StreamAsync(
        string connectionId, SqlStatement statement, TimeSpan limit, Func<IReadOnlyList<string?>, CancellationToken, ValueTask> onRow,
        CancellationToken ct)
    {
        var snapshot = await store.GetSnapshotAsync(ct);
        var config = ConnectionRunner.Find(snapshot, connectionId);
        var timeZone = snapshot.GetTimeZone();
        var watch = Stopwatch.StartNew();
        // 渡す側の失敗は、DB の失敗に置き換えずにそのまま投げる。読むのをやめさせるため、取り消しで止める
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Exception? failure = null;
        var count = 0;
        async ValueTask Deliver(IReadOnlyList<string?> row, CancellationToken token)
        {
            try
            {
                await onRow(row, token);
                count++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
            {
                failure = ex;
                await stop.CancelAsync();
                throw;
            }
        }

        try
        {
            var columns = await ConnectionRunner.RunAsync(
                secrets, config, config.Read, limit,
                async (connection, dialect, token) =>
                {
                    var seconds = (int)Math.Min(int.MaxValue - 5, Math.Ceiling(limit.TotalSeconds));
                    IReadOnlyList<ScreenResultColumn> found = [];
                    await ReadEachAsync(connection, dialect, statement, seconds, false, timeZone, x => found = x, Deliver, token);
                    return found;
                },
                stop.Token);
            LogStreamed(config.Name, watch.ElapsedMilliseconds, count, statement.Text);
            return columns;
        }
        catch (Exception) when (failure is not null)
        {
            LogStreamFailed(config.Name, watch.ElapsedMilliseconds, count, failure.GetType().Name, statement.Text);
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
            throw;
        }
        catch (OperationCanceledException)
        {
            LogCanceled(config.Name, watch.ElapsedMilliseconds, statement.Text);
            throw;
        }
        catch (ConnectionRunner.Failure ex)
        {
            LogFailed(config.Name, watch.ElapsedMilliseconds, ex.Message, statement.Text);
            throw ex switch
            {
                { IsConnected: false } => new ExternalDatabaseException($"「{config.Name}」に接続できません。{ex.Message}"),
                { IsTimeout: true } => new QueryTimeoutException(config.Name),
                _ => new QueryFailedException(ex.Message),
            };
        }
    }

    public async Task<IReadOnlyList<ScreenResultColumn>> DescribeAsync(
        string connectionId, SqlStatement statement, int timeoutSeconds, CancellationToken ct)
    {
        var snapshot = await store.GetSnapshotAsync(ct);
        var config = ConnectionRunner.Find(snapshot, connectionId);
        var timeZone = snapshot.GetTimeZone();
        try
        {
            return await ConnectionRunner.RunAsync(
                secrets, config, config.Read, TimeSpan.FromSeconds(timeoutSeconds),
                (connection, dialect, token) => DescribeAsync(connection, dialect, statement, timeoutSeconds, timeZone, token), ct);
        }
        catch (ConnectionRunner.Failure ex)
        {
            LogFailed(config.Name, 0, ex.Message, statement.Text);
            throw ex switch
            {
                { IsConnected: false } => new ExternalDatabaseException($"「{config.Name}」に接続できません。{ex.Message}"),
                { IsTimeout: true } => new QueryTimeoutException(config.Name),
                _ => new QueryFailedException(ex.Message),
            };
        }
    }

    private static async Task<IReadOnlyList<ScreenResultColumn>> DescribeAsync(
        DbConnection connection, SqlDialect dialect, SqlStatement statement, int timeoutSeconds, TimeZoneInfo timeZone, CancellationToken ct)
    {
        await using var transaction = await dialect.PrepareAsync(connection, timeZone, ct);
        await using var command = dialect.CreateCommand(connection);
        command.Transaction = transaction;
        command.CommandText = statement.Text;
        command.CommandTimeout = timeoutSeconds + 5;
        foreach (var value in statement.Parameters)
        {
            command.Parameters.Add(dialect.CreateParameter(value, timeZone));
        }

        // 実行はせず、列の情報だけを読む
        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.KeyInfo | CommandBehavior.SchemaOnly, ct);
        var schema = await reader.GetColumnSchemaAsync(ct);
        return [.. schema.Take(reader.VisibleFieldCount).Select(x => new ScreenResultColumn(
            x.ColumnName, x.DataTypeName ?? "", x.AllowDBNull ?? true, x.IsKey == true, x.IsLong == true || x.ColumnSize == int.MaxValue,
            Empty(x.BaseSchemaName), Empty(x.BaseTableName), Empty(x.BaseColumnName), x.IsAutoIncrement == true, x.IsReadOnly == true && x.IsExpression != true))];
    }

    private static async Task<ScreenResult> ReadAsync(
        DbConnection connection, SqlDialect dialect, SqlStatement statement, int timeoutSeconds, bool withKeyInfo,
        TimeZoneInfo timeZone, CancellationToken ct)
    {
        IReadOnlyList<ScreenResultColumn> columns = [];
        var rows = new List<IReadOnlyList<string?>>();
        await ReadEachAsync(connection, dialect, statement, timeoutSeconds, withKeyInfo, timeZone, x => columns = x, (row, _) =>
        {
            rows.Add(row);
            return ValueTask.CompletedTask;
        }, ct);
        return new ScreenResult(columns, rows);
    }

    /// <param name="onColumns">行を読む前に、結果の列を受け取る。</param>
    private static async Task ReadEachAsync(
        DbConnection connection, SqlDialect dialect, SqlStatement statement, int timeoutSeconds, bool withKeyInfo,
        TimeZoneInfo timeZone, Action<IReadOnlyList<ScreenResultColumn>> onColumns,
        Func<IReadOnlyList<string?>, CancellationToken, ValueTask> onRow, CancellationToken ct)
    {
        await using var transaction = await dialect.PrepareAsync(connection, timeZone, ct);
        await using var command = dialect.CreateCommand(connection);
        command.Transaction = transaction;
        command.CommandText = statement.Text;
        // こちらの打ち切りを先に働かせる
        command.CommandTimeout = timeoutSeconds + 5;
        dialect.PrepareForText(command);
        foreach (var value in statement.Parameters)
        {
            command.Parameters.Add(dialect.CreateParameter(value, timeZone));
        }

        // 中止の指示を受け取らないドライバーでも、DB 側の処理を止める
        await using var registration = ct.Register(() => Cancel(command));
        await using var reader = await command.ExecuteReaderAsync(withKeyInfo ? CommandBehavior.KeyInfo : CommandBehavior.Default, ct);
        var schema = withKeyInfo ? await reader.GetColumnSchemaAsync(ct) : null;
        // 主キーの一部が結果にないと、行を見分けられない
        var hasWholeKey = schema?.Skip(reader.VisibleFieldCount).Any(x => x.IsKey == true) == false;
        var columns = Enumerable.Range(0, reader.VisibleFieldCount)
            .Select(i => new ScreenResultColumn(
                reader.GetName(i), reader.GetDataTypeName(i), schema?[i].AllowDBNull ?? true, hasWholeKey && schema![i].IsKey == true,
                schema?[i].IsLong == true || schema?[i].ColumnSize == int.MaxValue,
                Empty(schema?[i].BaseSchemaName), Empty(schema?[i].BaseTableName), Empty(schema?[i].BaseColumnName)))
            .ToArray();
        onColumns(columns);
        while (await reader.ReadAsync(ct))
        {
            var values = new string?[columns.Length];
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = reader.IsDBNull(i) ? null : dialect.ReadText(reader, i, columns[i].DbType, timeZone);
            }

            await onRow(values, ct);
        }
    }

    private static string? Empty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private static void Cancel(DbCommand command)
    {
        try
        {
            command.Cancel();
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException)
        {
            // すでに終わっている
        }
    }

    // 値には個人情報が含まれることがあるため記録しない
    [LoggerMessage(LogLevel.Information, "検索 {Connection} {Elapsed}ms {Rows}行\n{Sql}")]
    private partial void LogExecuted(string connection, long elapsed, int rows, string sql);

    [LoggerMessage(LogLevel.Information, "全件の読み出し {Connection} {Elapsed}ms {Rows}行\n{Sql}")]
    private partial void LogStreamed(string connection, long elapsed, int rows, string sql);

    [LoggerMessage(LogLevel.Warning, "全件の読み出しの中断 {Connection} {Elapsed}ms {Rows}行 {Reason}\n{Sql}")]
    private partial void LogStreamFailed(string connection, long elapsed, int rows, string reason, string sql);

    [LoggerMessage(LogLevel.Information, "検索の取り消し {Connection} {Elapsed}ms\n{Sql}")]
    private partial void LogCanceled(string connection, long elapsed, string sql);

    [LoggerMessage(LogLevel.Warning, "検索の失敗 {Connection} {Elapsed}ms {Reason}\n{Sql}")]
    private partial void LogFailed(string connection, long elapsed, string reason, string sql);
}
