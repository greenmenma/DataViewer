using System.Collections.Concurrent;
using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;

namespace DataViewer.Tests.Shared;

/// <summary>外部 DB の代用品。渡された SQL とパラメーターを記録し、決めた結果を返す。</summary>
public sealed class FakeExternalDatabase : IExternalDatabase
{
    public ConcurrentQueue<(string ConnectionId, string Sql, IReadOnlyDictionary<string, object?> Parameters)> Queries { get; } = new();

    public ConcurrentQueue<ConnectionConfig> Tests { get; } = new();

    public Func<string, IReadOnlyDictionary<string, object?>, CancellationToken, Task<QueryResult>> OnQuery { get; set; }
        = (_, _, _) => Task.FromResult(new QueryResult([], []));

    public Func<ConnectionConfig, Task> OnTest { get; set; } = _ => Task.CompletedTask;

    /// <summary>応答しない接続先。</summary>
    public HashSet<string> UnreachableHosts { get; } = [];

    public IExternalDatabase With(ConfigSnapshot snapshot) => new View(this, snapshot);

    public Task<QueryResult> QueryAsync(
        string connectionId, string sql, IReadOnlyDictionary<string, object?> parameters, int maxRows, CancellationToken ct)
    {
        var template = SqlTemplate.Parse(sql, DatabaseProvider.SqlServer);
        template.EnsureParameters(parameters);
        var text = template.Render(x => ":" + x);
        Queries.Enqueue((connectionId, text, parameters));
        return OnQuery(text, parameters, ct);
    }

    public Task TestAsync(ConnectionConfig config, CancellationToken ct)
    {
        Tests.Enqueue(config);
        return OnTest(config);
    }

    private sealed class View(FakeExternalDatabase database, ConfigSnapshot snapshot) : IExternalDatabase
    {
        public IExternalDatabase With(ConfigSnapshot other) => database.With(other);

        public Task<QueryResult> QueryAsync(
            string connectionId, string sql, IReadOnlyDictionary<string, object?> parameters, int maxRows, CancellationToken ct)
            => snapshot.Find<ConnectionConfig>(ConfigType.Connection, connectionId) is { } x
                && database.UnreachableHosts.Contains(x.Value.Host)
                    ? throw new ExternalDatabaseException("接続できません。")
                    : database.QueryAsync(connectionId, sql, parameters, maxRows, ct);

        public Task TestAsync(ConnectionConfig config, CancellationToken ct) => database.TestAsync(config, ct);
    }

    public static QueryResult Rows(string[] columns, params object?[][] rows) => new(columns, rows);
}
