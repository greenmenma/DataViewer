using System.Collections.Concurrent;
using DataViewer.Core.Queries;

namespace DataViewer.Tests.Shared;

/// <summary>検索画面の問い合わせの代用品。渡された SQL を記録し、決めた結果を返す。</summary>
public sealed class FakeScreenDatabase : IScreenDatabase
{
    public ConcurrentQueue<SqlStatement> Statements { get; } = new();

    public Func<SqlStatement, CancellationToken, Task<ScreenResult>> OnExecute { get; set; }
        = (_, _) => Task.FromResult(new ScreenResult([], []));

    public Task<ScreenResult> ExecuteAsync(
        string connectionId, SqlStatement statement, int timeoutSeconds, bool withKeyInfo, CancellationToken ct)
    {
        Statements.Enqueue(statement);
        return OnExecute(statement, ct);
    }

    /// <summary>全件の読み出し。既定は、ExecuteAsync と同じ結果を 1 行ずつ渡す。</summary>
    public Func<SqlStatement, Func<IReadOnlyList<string?>, CancellationToken, ValueTask>, CancellationToken, Task<IReadOnlyList<ScreenResultColumn>>>? OnStream
    {
        get;
        set;
    }

    /// <summary>最後の全件の読み出しに渡された制限時間。</summary>
    public TimeSpan? StreamLimit { get; private set; }

    public async Task<IReadOnlyList<ScreenResultColumn>> StreamAsync(
        string connectionId, SqlStatement statement, TimeSpan limit, Func<IReadOnlyList<string?>, CancellationToken, ValueTask> onRow,
        CancellationToken ct)
    {
        Statements.Enqueue(statement);
        StreamLimit = limit;
        if (OnStream is { } stream)
        {
            return await stream(statement, onRow, ct);
        }

        var result = await OnExecute(statement, ct);
        foreach (var row in result.Rows)
        {
            ct.ThrowIfCancellationRequested();
            await onRow(row, ct);
        }

        return result.Columns;
    }

    /// <summary>元の表を調べる問い合わせへの応答。既定は、列の情報なし。</summary>
    public Func<SqlStatement, IReadOnlyList<ScreenResultColumn>> OnDescribe { get; set; } = _ => [];

    public Task<IReadOnlyList<ScreenResultColumn>> DescribeAsync(string connectionId, SqlStatement statement, int timeoutSeconds, CancellationToken ct)
    {
        Statements.Enqueue(statement);
        return Task.FromResult(OnDescribe(statement));
    }

    /// <param name="columns">「名前:DB の型」の形。</param>
    public static ScreenResult Rows(string[] columns, params string?[][] rows)
        => new([.. columns.Select(x => x.Split(':')).Select(x => new ScreenResultColumn(x[0], x[1], true, false))], rows);
}
