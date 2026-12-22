using System.Data.Common;
using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;
using DataViewer.Core.Settings;

namespace DataViewer.Infrastructure.External;

public sealed class ExternalDatabase(IConfigStore store, ConnectionSecrets secrets) : IExternalDatabase
{
    // null なら、保存されている設定を使う
    private ConfigSnapshot? _snapshot;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    public IExternalDatabase With(ConfigSnapshot snapshot)
        => new ExternalDatabase(store, secrets) { _snapshot = snapshot };

    public async Task<QueryResult> QueryAsync(
        string connectionId,
        string sql,
        IReadOnlyDictionary<string, object?> parameters,
        int maxRows,
        CancellationToken ct)
    {
        var snapshot = _snapshot ?? await store.GetSnapshotAsync(ct);
        var config = ConnectionRunner.Find(snapshot, connectionId);
        var timeZone = snapshot.GetTimeZone();
        var template = SqlTemplate.Parse(sql, config.Provider);
        template.EnsureParameters(parameters);

        return await RunAsync(config, config.Read, async (connection, dialect, token) =>
        {
            await using var transaction = await dialect.PrepareAsync(connection, timeZone, token);
            await using var command = dialect.CreateCommand(connection);
            command.Transaction = transaction;
            command.CommandText = template.Render(dialect.ParameterMarker);
            foreach (var name in template.ParameterNames)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = name;
                parameter.Value = parameters[name] ?? DBNull.Value;
                command.Parameters.Add(parameter);
            }

            await using var reader = await command.ExecuteReaderAsync(token);
            var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
            var rows = new List<IReadOnlyList<object?>>();
            while (rows.Count < maxRows && await reader.ReadAsync(token))
            {
                var values = new object?[columns.Length];
                for (var i = 0; i < values.Length; i++)
                {
                    values[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                }

                rows.Add(values);
            }

            // 残りの行を読み切らずに終える
            command.Cancel();
            return new QueryResult(columns, rows);
        }, ct);
    }

    public async Task TestAsync(ConnectionConfig config, CancellationToken ct)
    {
        await TestAccountAsync(config, config.Read, "参照用", ct);
        if (config.Write is not null)
        {
            await TestAccountAsync(config, config.Write, "更新用", ct);
        }
    }

    private async Task TestAccountAsync(
        ConnectionConfig config, ConnectionAccount? account, string label, CancellationToken ct)
    {
        try
        {
            await RunAsync(config, account, async (connection, dialect, token) =>
            {
                await using var command = dialect.CreateCommand(connection);
                command.CommandText = dialect.TestSql;
                return await command.ExecuteScalarAsync(token);
            }, ct);
        }
        catch (ExternalDatabaseException ex)
        {
            throw new ExternalDatabaseException($"{label}のアカウントで接続できません。{ex.Message}");
        }
    }

    private async Task<T> RunAsync<T>(
        ConnectionConfig config,
        ConnectionAccount? account,
        Func<DbConnection, SqlDialect, CancellationToken, Task<T>> action,
        CancellationToken ct)
    {
        try
        {
            return await ConnectionRunner.RunAsync(secrets, config, account, Limit, action, ct);
        }
        catch (ConnectionRunner.Failure ex)
        {
            throw new ExternalDatabaseException(ex.Message);
        }
    }
}
