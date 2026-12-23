using System.Diagnostics;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Database.Tests;

[Collection(SqlServerDatabase.Name)]
public sealed class SqlServerStreamTests(SqlServerFixture fixture) : ScreenStreamTests(fixture);

[Collection(OracleDatabase.Name)]
public sealed class OracleStreamTests(OracleFixture fixture) : ScreenStreamTests(fixture);

[Collection(Oracle11Database.Name)]
public sealed class Oracle11StreamTests(Oracle11Fixture fixture) : ScreenStreamTests(fixture);

[Collection(PostgreSqlDatabase.Name)]
public sealed class PostgreSqlStreamTests(PostgreSqlFixture fixture) : ScreenStreamTests(fixture);

/// <summary>出力のために全件を 1 行ずつ読めるかを、実物の DB で確かめる。</summary>
public abstract class ScreenStreamTests
{
    private const string LargeSql = """
        SELECT ID AS "ID", NAME AS "NAME", PRICE AS "PRICE" FROM LARGE_CASES
        """;

    private static readonly DateOnly Today = new(2026, 12, 27);

    private readonly DatabaseFixture _fixture;

    protected ScreenStreamTests(DatabaseFixture fixture)
    {
        _fixture = fixture;
        Assert.SkipWhen(fixture.Unavailable is not null, fixture.Unavailable ?? "");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<ScreenQuery> LargeQueryAsync(FilterNode? filter = null, params string[] rowFilters)
    {
        var types = (await _fixture.CreateScreenDatabase().ExecuteAsync("c", new($"SELECT * FROM ({LargeSql}) x WHERE 1 = 0", []), 30, false, Ct))
            .Columns.ToDictionary(x => x.Name, x => x.DbType);
        ScreenColumn[] columns =
        [
            new("ID", "番号", ColumnType.Number, types["ID"]),
            new("NAME", "品名", ColumnType.Text, types["NAME"]),
            new("PRICE", "価格", ColumnType.Number, types["PRICE"]),
        ];
        var view = new ScreenView("s", new ScreenConfig("x", "/x", "c", new(SourceMode.Sql, Sql: LargeSql, KeyColumns: ["ID"]), columns),
            _fixture.Config.Provider, columns, rowFilters, new Dictionary<string, object?>());
        return new ScreenQuery(view, filter ?? new FilterGroup(FilterOp.And, []), Today);
    }

    private Task<IReadOnlyList<ScreenResultColumn>> StreamAsync(
        SqlStatement statement, Func<IReadOnlyList<string?>, CancellationToken, ValueTask> onRow, TimeSpan? limit = null, CancellationToken? ct = null)
        => _fixture.CreateScreenDatabase().StreamAsync("c", statement, limit ?? TimeSpan.FromMinutes(2), onRow, ct ?? Ct);

    private async Task AssertStoppedAsync()
    {
        if (_fixture.RunningSql is { } running)
        {
            // 待つのをやめただけでなく、DB 側でも止まっている
            await Task.Delay(1_500, Ct);
            Assert.Equal("0", (await _fixture.CreateScreenDatabase().ExecuteAsync("c", new(running, []), 30, false, Ct)).Rows[0][0]);
        }
    }

    [Fact]
    public async Task 全件を並び順どおりに1行ずつ渡す()
    {
        var query = await LargeQueryAsync();
        var (count, first, last, previous, isOrdered) = (0, (string?)null, (string?)null, int.MaxValue, true);

        var columns = await StreamAsync(query.All(["ID", "NAME"], [new("ID", SortDirection.Desc)]), (row, _) =>
        {
            var id = int.Parse(row[0]!, System.Globalization.CultureInfo.InvariantCulture);
            isOrdered &= id < previous;
            (previous, last) = (id, row[0]);
            first ??= row[0];
            Assert.Equal("品名", row[1]);
            count++;
            return ValueTask.CompletedTask;
        });

        Assert.Equal(["ID", "NAME"], columns.Select(x => x.Name));
        Assert.Equal(100_000, count);
        Assert.Equal("100000", first);
        Assert.Equal("1", last);
        Assert.True(isOrdered);
    }

    [Fact]
    public async Task 行の制限と条件が効く()
    {
        var query = await LargeQueryAsync(new FilterCondition("ID", FilterOperator.Gte, ["51"]), "\"ID\" <= 100");
        var ids = new List<string?>();

        await StreamAsync(query.All(["ID"], []), (row, _) =>
        {
            ids.Add(row[0]);
            return ValueTask.CompletedTask;
        });

        Assert.Equal(Enumerable.Range(51, 50).Select(x => x.ToString(System.Globalization.CultureInfo.InvariantCulture)), ids);
    }

    [Fact]
    public async Task 読む途中で取り消すと読むのをやめる()
    {
        var query = await LargeQueryAsync();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var count = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => StreamAsync(query.All(["ID"], []), (_, _) =>
        {
            if (++count == 10)
            {
                source.Cancel();
            }

            return ValueTask.CompletedTask;
        }, ct: source.Token));

        Assert.InRange(count, 10, 99_999);
    }

    [Fact]
    public async Task 読み始める前に取り消すとDB側でも止まる()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        source.CancelAfter(TimeSpan.FromSeconds(1));
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => StreamAsync(new(_fixture.SlowSql, []), (_, _) => ValueTask.CompletedTask, ct: source.Token));

        Assert.InRange(watch.Elapsed.TotalSeconds, 0.5, 3);
        await AssertStoppedAsync();
    }

    [Fact]
    public async Task 渡す側が失敗したら読むのをやめてその例外を投げる()
    {
        var query = await LargeQueryAsync();
        var count = 0;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => StreamAsync(query.All(["ID"], []), (_, _) =>
            ++count == 5 ? throw new InvalidOperationException("書けません") : ValueTask.CompletedTask));

        Assert.Equal("書けません", error.Message);
        Assert.Equal(5, count);
    }

    [Fact]
    public async Task 読み終わる前に時間切れになったら打ち切る()
    {
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<QueryTimeoutException>(
            () => StreamAsync(new(_fixture.SlowSql, []), (_, _) => ValueTask.CompletedTask, TimeSpan.FromSeconds(2)));

        Assert.InRange(watch.Elapsed.TotalSeconds, 1.5, 5);
        await AssertStoppedAsync();
    }
}
