using System.Data.Common;
using System.Diagnostics;
using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;
using DataViewer.Core.Settings;
using Microsoft.Extensions.Logging;

namespace DataViewer.Infrastructure.External;

/// <summary>検索画面からの変更を、更新用のアカウントの 1 トランザクションで書く。</summary>
public sealed partial class ScreenWriter(IConfigStore store, ConnectionSecrets secrets, ILogger<ScreenWriter> logger) : IScreenWriter
{
    public const string OutOfRangeBefore = "この行は見られる範囲の外にあります。";
    public const string OutOfRangeAfter = "見られる範囲の外になる変更はできません。";

    public async Task<WriteResult> SaveAsync(string connectionId, IReadOnlyList<WriteStep> steps, int timeoutSeconds, CancellationToken ct)
    {
        var snapshot = await store.GetSnapshotAsync(ct);
        var config = ConnectionRunner.Find(snapshot, connectionId);
        var timeZone = snapshot.GetTimeZone();
        var watch = Stopwatch.StartNew();
        var commit = new CommitGate();
        try
        {
            var result = await ConnectionRunner.RunAsync(
                secrets, config, config.Write ?? config.Read, TimeSpan.FromSeconds(timeoutSeconds),
                (connection, dialect, token) => RunAsync(connection, dialect, config.Provider, steps, timeoutSeconds, timeZone, commit, token), ct,
                commit.TryAbandon);
            LogSaved(config.Name, watch.ElapsedMilliseconds, steps.Count, result.Committed, Sql(steps));
            return result;
        }
        catch (CommitUnknownException ex)
        {
            LogFailed(config.Name, watch.ElapsedMilliseconds, ex.Message, Sql(steps));
            throw;
        }
        catch (ConnectionRunner.Failure ex)
        {
            LogFailed(config.Name, watch.ElapsedMilliseconds, ex.Message, Sql(steps));
            throw ex switch
            {
                { IsConnected: false } => new ExternalDatabaseException($"「{config.Name}」に接続できません。{ex.Message}"),
                { IsTimeout: true } => new QueryTimeoutException(config.Name),
                _ => new QueryFailedException(ex.Message),
            };
        }
    }

    private static async Task<WriteResult> RunAsync(
        DbConnection connection, SqlDialect dialect, DatabaseProvider provider, IReadOnlyList<WriteStep> steps, int timeoutSeconds,
        TimeZoneInfo timeZone, CommitGate commit, CancellationToken ct)
    {
        // 中止や打ち切りで抜けたときは、破棄で取り消される
        await using var transaction = await dialect.BeginWriteAsync(connection, timeZone, ct);
        var results = new List<StepResult>();
        foreach (var step in steps)
        {
            StepResult result;
            try
            {
                result = await RunStepAsync(step);
            }
            catch (DbException ex)
            {
                // PostgreSQL は、失敗の後のトランザクションでは何も実行できない
                results.Add(new(step.ClientId, ChangeOutcome.Failed, "保存できませんでした。", Detail: ex.Message));
                break;
            }

            results.Add(result);
        }

        var committed = results.Count == steps.Count && results.All(x => x.Outcome == ChangeOutcome.Saved);
        if (!committed)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return new(false, results);
        }

        if (!commit.TryStartCommit())
        {
            // 待つ側はもう「取り消した」と返している
            await transaction.RollbackAsync(CancellationToken.None);
            throw new OperationCanceledException("打ち切った後のため、確定しません。");
        }

        try
        {
            // 確定は途中で止めない。止めても、DB で確定したかは分からない
            await transaction.CommitAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException)
        {
            throw new CommitUnknownException(ex.Message);
        }

        return new(true, results);

        async Task<StepResult> RunStepAsync(WriteStep step)
        {
            if (step.Lock is { } locking)
            {
                // 行がなくても進める（削除済みかは、この後の確認で見分ける）
                await ReadAsync(locking);
            }

            if (step.CheckBefore is { } before && await CountAsync(before) == 0)
            {
                return step.ReadCurrent is { } read && await ReadAsync(read) is null
                    ? new(step.ClientId, ChangeOutcome.Deleted, "ほかの人が削除しました。")
                    : new(step.ClientId, ChangeOutcome.OutOfRange, OutOfRangeBefore);
            }

            var affected = await ExecuteAsync(step.Statement);
            if (affected > 1)
            {
                // 行を一意にする列が、実際には一意でない
                return new(step.ClientId, ChangeOutcome.Failed, "複数の行が変わるため、保存できませんでした。");
            }

            if (affected == 0)
            {
                if (step.ReadCurrent is not { } read)
                {
                    return new(step.ClientId, ChangeOutcome.Conflict, "ほかの人が変更したか、削除しました。");
                }

                return await ReadAsync(read) is { } current
                    ? new(step.ClientId, ChangeOutcome.Conflict, "ほかの人が変更しました。", current)
                    : new(step.ClientId, ChangeOutcome.Deleted, "ほかの人が削除しました。");
            }

            if (step.CheckAfter is { } after && await CountAsync(after) == 0)
            {
                return new(step.ClientId, ChangeOutcome.OutOfRange, OutOfRangeAfter);
            }

            return new(step.ClientId, ChangeOutcome.Saved, Saved: step.ReadAfter is { } saved ? await ReadAsync(saved) : null);
        }

        DbCommand Command(SqlStatement statement)
        {
            var command = dialect.CreateCommand(connection);
            command.Transaction = transaction;
            command.CommandText = statement.Text;
            command.CommandTimeout = timeoutSeconds + 5;
            foreach (var value in statement.Parameters)
            {
                command.Parameters.Add(dialect.CreateParameter(value, timeZone));
            }

            return command;
        }

        async Task<int> ExecuteAsync(SqlStatement statement)
        {
            if (provider == DatabaseProvider.SqlServer)
            {
                // SQL Server の変わった行の数は、トリガーの中の文の分も足される。文そのものの数を @@ROWCOUNT で読む
                await using var counted = Command(statement with { Text = statement.Text + "\nSELECT @@ROWCOUNT" });
                return Convert.ToInt32(await counted.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
            }

            await using var command = Command(statement);
            return await command.ExecuteNonQueryAsync(ct);
        }

        async Task<long> CountAsync(SqlStatement statement)
        {
            await using var command = Command(statement);
            return Convert.ToInt64(await command.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
        }

        // 1 行目の値を、検索結果と同じ形の文字にする。行がなければ null
        async Task<IReadOnlyList<string?>?> ReadAsync(SqlStatement statement)
        {
            await using var command = Command(statement);
            dialect.PrepareForText(command);
            await using var reader = await command.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
            {
                return null;
            }

            var values = new string?[reader.FieldCount];
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = reader.IsDBNull(i) ? null : dialect.ReadText(reader, i, reader.GetDataTypeName(i), timeZone);
            }

            return values;
        }
    }

    /// <summary>実行した SQL の種類。行ごとに同じ形なので、重ならないものを最大 10 個。</summary>
    private static string Sql(IReadOnlyList<WriteStep> steps)
        => string.Join("\n---\n", steps.Select(x => x.Statement.Text).Distinct().Take(10));

    // 値には個人情報が含まれることがあるため記録しない
    [LoggerMessage(LogLevel.Information, "更新 {Connection} {Elapsed}ms {Rows}行 確定={Committed}\n{Sql}")]
    private partial void LogSaved(string connection, long elapsed, int rows, bool committed, string sql);

    [LoggerMessage(LogLevel.Warning, "更新の失敗 {Connection} {Elapsed}ms {Reason}\n{Sql}")]
    private partial void LogFailed(string connection, long elapsed, string reason, string sql);
}
