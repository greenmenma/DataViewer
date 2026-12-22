using System.Collections.Concurrent;
using DataViewer.Core.Queries;

namespace DataViewer.Integration.Tests;

/// <summary>外部 DB の代用品。渡された SQL とパラメーターを記録し、決めた結果を返す。</summary>
public sealed class FakeExternalDatabase : IExternalDatabase
{
    public ConcurrentQueue<(string ConnectionId, string Sql, IReadOnlyDictionary<string, object?> Parameters)> Queries { get; } = new();

    public ConcurrentQueue<ConnectionConfig> Tests { get; } = new();

    public Func<string, IReadOnlyDictionary<string, object?>, CancellationToken, Task<QueryResult>> OnQuery { get; set; }
        = (_, _, _) => Task.FromResult(new QueryResult([], []));

    public Func<ConnectionConfig, Task> OnTest { get; set; } = _ => Task.CompletedTask;

    public Task<QueryResult> QueryAsync(
        string connectionId, SqlTemplate sql, IReadOnlyDictionary<string, object?> parameters, int maxRows, CancellationToken ct)
    {
        var text = sql.Render(x => ":" + x);
        Queries.Enqueue((connectionId, text, parameters));
        return OnQuery(text, parameters, ct);
    }

    public Task TestAsync(ConnectionConfig config, CancellationToken ct)
    {
        Tests.Enqueue(config);
        return OnTest(config);
    }

    public static QueryResult Rows(string[] columns, params object?[][] rows) => new(columns, rows);
}
