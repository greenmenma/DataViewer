using System.Diagnostics;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Database.Tests;

[Collection(SqlServerDatabase.Name)]
public sealed class SqlServerFilterTests(SqlServerFixture fixture) : ScreenFilterTests(fixture);

[Collection(OracleDatabase.Name)]
public sealed class OracleFilterTests(OracleFixture fixture) : ScreenFilterTests(fixture);

[Collection(Oracle11Database.Name)]
public sealed class Oracle11FilterTests(Oracle11Fixture fixture) : ScreenFilterTests(fixture);

[Collection(PostgreSqlDatabase.Name)]
public sealed class PostgreSqlFilterTests(PostgreSqlFixture fixture) : ScreenFilterTests(fixture);

public sealed class FilterCoverageTests
{
    [Fact]
    public void 全型と全比較の組み合わせを網羅している()
        => Assert.Empty(Enum.GetValues<ColumnType>()
            .SelectMany(type => FilterValidator.OperatorsOf(type).Select(op => (type, op)))
            .Except(FilterCases.Covered()));
}

/// <summary>画面で組み立てた検索条件が、実物の DB で期待どおりに働くか。</summary>
public abstract class ScreenFilterTests
{
    // PostgreSQL は、引用符のない列名を小文字にする
    private const string AllColumns = """
        SELECT ID AS "ID", T AS "T", C AS "C", N AS "N", BIG AS "BIG", D AS "D", TS AS "TS", B AS "B" FROM FILTER_CASES
        """;

    private static readonly SortKey[] ById = [new("ID", SortDirection.Asc)];

    private readonly DatabaseFixture _fixture;

    protected ScreenFilterTests(DatabaseFixture fixture)
    {
        _fixture = fixture;
        Assert.SkipWhen(fixture.Unavailable is not null, fixture.Unavailable ?? "");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<ScreenResult> ExecuteAsync(SqlStatement statement, int timeoutSeconds = 30, CancellationToken? ct = null)
        => _fixture.CreateScreenDatabase().ExecuteAsync("c", statement, timeoutSeconds, false, ct ?? Ct);

    /// <summary>試し実行で型を調べた状態にする。</summary>
    private async Task<ScreenView> ViewAsync(string sql = AllColumns, params string[] rowFilters)
    {
        var types = (await ExecuteAsync(new(AllColumns, []))).Columns.ToDictionary(x => x.Name, x => x.DbType);
        var columns = FilterCases.Columns(x => types[x]);
        return new("s", new ScreenConfig("x", "/x", "c", new(SourceMode.Sql, Sql: sql), columns), _fixture.Config.Provider, columns, rowFilters,
            new Dictionary<string, object?> { ["userId"] = "U1", ["displayName"] = null, ["today"] = FilterCases.Today.ToDateTime(default) });
    }

    private async Task<int[]> IdsAsync(ScreenView view, FilterNode filter)
    {
        Assert.Empty(FilterValidator.Validate(filter, view.Columns));
        var query = new ScreenQuery(view, filter, FilterCases.Today);
        var result = await ExecuteAsync(query.Rows(["ID"], ById, 0, 100, null));
        Assert.Equal(result.Rows.Count.ToString(), (await ExecuteAsync(query.Count())).Rows[0][0]);
        return [.. result.Rows.Select(x => int.Parse(x[0]!))];
    }

    [Theory]
    [ClassData(typeof(FilterCases))]
    public async Task 全比較と全型で期待した行だけが返る(string column, FilterOperator op, string[] values, int[] expected)
        => Assert.Equal(expected, await IdsAsync(await ViewAsync(), new FilterCondition(column, op, values)));

    [Fact]
    public async Task 値を桁落ちなく決まった形の文字で返す()
    {
        var view = await ViewAsync();

        var result = await ExecuteAsync(new ScreenQuery(view, new FilterGroup(FilterOp.And, []), FilterCases.Today)
            .Rows(["BIG", "N", "T", "D", "TS", "B"], ById, 0, 4, null));

        Assert.Equal(["99999999999999999999999999999999999999", "0", "abc"], [result.Rows[0][0], TrimZeros(result.Rows[0][1]), result.Rows[0][2]]);
        Assert.Equal("-99999999999999999999999999999999999998", result.Rows[1][0]);
        Assert.Equal("1.5", TrimZeros(result.Rows[2][1]));
        Assert.StartsWith("2026-12-01", result.Rows[3][3]);
        Assert.Equal("2026-12-01T23:59:59.5", result.Rows[3][4]);
        Assert.Equal("2026-12-01T10:30:00", result.Rows[1][4]);
        Assert.Contains(result.Rows[0][5], new[] { "true", "1" });
        Assert.Null(result.Rows[3][5]);

        static string? TrimZeros(string? x) => x!.Contains('.') ? x.TrimEnd('0').TrimEnd('.') : x;
    }

    [Fact]
    public async Task 組み込みパラメーターを定義と行の条件の両方で使える()
    {
        var view = await ViewAsync(
            AllColumns + "\nWHERE {{filter}} AND TS <= :today AND :userId = 'U1' AND :displayName IS NULL -- 今日まで", "\"ID\" < 9 AND :USERID = 'U1' -- 範囲");
        var columns = view.Columns.Select(x => x with { FilterExpression = x.Name }).ToList();

        var ids = await IdsAsync(view with { Columns = columns }, new FilterCondition("N", FilterOperator.Gte, ["0"]));

        Assert.Equal([1, 2, 3, 6, 7], ids);
    }

    [Fact]
    public async Task 行の条件が行と件数と合計のすべてに効く()
    {
        var view = await ViewAsync(AllColumns, "\"ID\" <= 5 OR \"ID\" = 7", "\"ID\" <> 2");
        view = view with { Columns = [.. view.Columns.Select(x => x.Name == "ID" ? x with { Aggregate = Aggregate.Sum } : x)] };

        // 件数は IdsAsync の中で確かめている
        var all = await IdsAsync(view, new FilterGroup(FilterOp.And, []));
        Assert.Equal([1, 3, 4, 5, 7], all);
        var some = await IdsAsync(view, new FilterGroup(FilterOp.Or,
            [new FilterCondition("ID", FilterOperator.In, ["1", "2", "6"]), new FilterCondition("ID", FilterOperator.Gt, ["5"])]));
        Assert.Equal([1, 7], some);
        var totals = await ExecuteAsync(new ScreenQuery(view, new FilterGroup(FilterOp.And, []), FilterCases.Today).Totals(["ID"]));
        Assert.Equal("20", totals.Rows[0][0]);
    }

    [Fact]
    public async Task 途中のページを取れる()
    {
        var query = new ScreenQuery(await ViewAsync(), new FilterGroup(FilterOp.And, []), FilterCases.Today);

        var result = await ExecuteAsync(query.Rows(["ID"], [new("ID", SortDirection.Desc)], 3, 2, null));

        Assert.Equal(["ID"], result.Columns.Select(x => x.Name));
        Assert.Equal(["9", "8"], result.Rows.Select(x => x[0]));
    }

    [Fact]
    public async Task SQLの誤りと時間切れと接続の失敗を区別する()
    {
        await Assert.ThrowsAsync<QueryFailedException>(() => ExecuteAsync(new("SELECT X FROM NO_SUCH_TABLE", [])));
        await Assert.ThrowsAsync<QueryTimeoutException>(() => ExecuteAsync(new(_fixture.SlowSql, []), timeoutSeconds: 2));
        if (_fixture.RunningSql is { } running)
        {
            // 時間切れのときも、DB 側で止まっている
            await Task.Delay(1_500, Ct);
            Assert.Equal("0", (await ExecuteAsync(new(running, []))).Rows[0][0]);
        }
    }

    [Fact]
    public async Task 取り消すと問い合わせが止まる()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        source.CancelAfter(TimeSpan.FromSeconds(1));
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ExecuteAsync(new(_fixture.SlowSql, []), ct: source.Token));

        Assert.InRange(watch.Elapsed.TotalSeconds, 0.5, 3);
        if (_fixture.RunningSql is { } running)
        {
            // 待つのをやめただけでなく、DB 側でも止まっている
            await Task.Delay(1_500, Ct);
            Assert.Equal("0", (await ExecuteAsync(new(running, []))).Rows[0][0]);
        }
    }

    [Fact]
    public async Task 日付と日時の列の最小と最大を取る()
    {
        var view = await ViewAsync(AllColumns, "\"ID\" <> 10");
        var all = await ViewAsync();

        GanttRange? RangeOf(ScreenResult result) => GanttRange.From([result.Rows[0][0], result.Rows[0][1]], [result.Rows[0][2], result.Rows[0][3]]);
        SqlStatement Query(ScreenView v) => new ScreenQuery(v, new FilterGroup(FilterOp.And, []), FilterCases.Today).Totals([], ["D", "TS"], ["D", "TS"]);

        // 年をまたぐ。日付の列と日時の列が混ざっていても、先頭の日付で比べる
        Assert.Equal(new GanttRange("2026-11-30", "2027-01-03"), RangeOf(await ExecuteAsync(Query(all))));
        // 行の条件が効く
        Assert.Equal(new GanttRange("2026-11-30", "2026-12-28"), RangeOf(await ExecuteAsync(Query(view))));
    }
}
