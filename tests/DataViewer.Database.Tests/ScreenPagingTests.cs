using System.Diagnostics;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using DataViewer.Infrastructure.External;
using Microsoft.Extensions.Logging;

namespace DataViewer.Database.Tests;

[Collection(SqlServerDatabase.Name)]
public sealed class SqlServerPagingTests(SqlServerFixture fixture) : ScreenPagingTests(fixture);

[Collection(OracleDatabase.Name)]
public sealed class OraclePagingTests(OracleFixture fixture) : ScreenPagingTests(fixture);

[Collection(Oracle11Database.Name)]
public sealed class Oracle11PagingTests(Oracle11Fixture fixture) : ScreenPagingTests(fixture);

[Collection(PostgreSqlDatabase.Name)]
public sealed class PostgreSqlPagingTests(PostgreSqlFixture fixture) : ScreenPagingTests(fixture);

/// <param name="Code">行を一意にする列。</param>
public sealed record PagingCaseRow(
    string Code, string? Text, string? Ascii, string? Number, string? Big, string? Time, string? Fixed);

/// <summary>続きを読むテストの 1,000 行。NULL、同じ値、並びにくい文字を混ぜる。</summary>
public static class PagingCases
{
    private static readonly string[] Texts = ["東京", "とうきょう", "トウキョウ", "ﾄｳｷｮｳ", "髙橋", "高橋", "abc", "ABC", "Abc", "a b", "a-b", "a_b", "", "Ａ", "é", "%", "[x]", "ー"];
    private static readonly string[] Asciis = ["abc", "ABC", "a-c", "a c", "ab", "a_c", "co-op", "coop", "CO-OP", "~", "0", "10", "9", "-1"];

    public static IReadOnlyList<PagingCaseRow> Rows { get; } = [.. Enumerable.Range(0, 1_000).Select(Create)];

    private static PagingCaseRow Create(int i)
    {
        // 毎回同じ並びになる、偏りのない番号
        var random = new Random(i);
        string? Value(Func<string> value) => random.Next(10) < 3 ? null : value();
        return new(
            FormattableString.Invariant($"{(i % 2 == 0 ? "k-" : "K")}{i * 7919 % 1000:D4}"),
            Value(() => Texts[random.Next(Texts.Length)]),
            Value(() => Asciis[random.Next(Asciis.Length)]),
            Value(() => FormattableString.Invariant($"{random.Next(-20, 20) / 4.0}")),
            Value(() => "9999999999999999999999999999999999999" + random.Next(10)),
            Value(() => $"2026-12-01T10:30:00.{random.Next(4)}{random.Next(3)}7{random.Next(2)}01"),
            Value(() => Asciis[random.Next(Asciis.Length)]));
    }
}

/// <summary>続きを最後まで読めるか、集計と速さは十分かを、実物の DB で確かめる。</summary>
public abstract class ScreenPagingTests
{
    private const string PagingSql = """
        SELECT CODE AS "CODE", T AS "T", V AS "V", N AS "N", BIG AS "BIG", TS AS "TS", C AS "C" FROM PAGING_CASES
        """;

    private const string LargeSql = """
        SELECT ID AS "ID", NAME AS "NAME", PRICE AS "PRICE" FROM LARGE_CASES
        """;

    private static readonly DateOnly Today = new(2026, 12, 27);

    private static readonly FilterGroup All = new(FilterOp.And, []);

    private readonly DatabaseFixture _fixture;

    protected ScreenPagingTests(DatabaseFixture fixture)
    {
        _fixture = fixture;
        Assert.SkipWhen(fixture.Unavailable is not null, fixture.Unavailable ?? "");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<ScreenResult> ExecuteAsync(SqlStatement statement)
        => _fixture.CreateScreenDatabase().ExecuteAsync("c", statement, 60, false, Ct);

    private async Task<ScreenQuery> QueryAsync(string sql, string key, FilterNode filter, params (string Name, ColumnType Type, Aggregate? Aggregate)[] columns)
    {
        var types = (await ExecuteAsync(new($"SELECT * FROM ({sql}) x WHERE 1 = 0", []))).Columns.ToDictionary(x => x.Name, x => x.DbType);
        ScreenColumn[] defined = [.. columns.Select(x => new ScreenColumn(x.Name, x.Name, x.Type, types[x.Name], Aggregate: x.Aggregate))];
        var view = new ScreenView("s", new ScreenConfig("x", "/x", "c", new(SourceMode.Sql, Sql: sql, KeyColumns: [key]), defined),
            _fixture.Config.Provider, defined, [], new Dictionary<string, object?>());
        return new ScreenQuery(view, filter, Today);
    }

    private Task<ScreenQuery> PagingQueryAsync() => QueryAsync(PagingSql, "CODE", All,
        ("CODE", ColumnType.Text, null), ("T", ColumnType.Text, null), ("V", ColumnType.Text, null), ("N", ColumnType.Number, null),
        ("BIG", ColumnType.Number, null), ("TS", ColumnType.DateTime, null), ("C", ColumnType.Text, null));

    private Task<ScreenQuery> LargeQueryAsync(FilterNode? filter = null) => QueryAsync(LargeSql, "ID", filter ?? All,
        ("ID", ColumnType.Number, Aggregate.Count), ("NAME", ColumnType.Text, null), ("PRICE", ColumnType.Number, Aggregate.Sum));

    /// <summary>位置を使って最後まで読む。</summary>
    private async Task<List<string>> ReadToEndAsync(ScreenQuery query, IReadOnlyList<SortKey> sort, int offset)
    {
        const int size = 37;
        var codes = new List<string>();
        CursorPosition? position = null;
        var indexes = query.FullSort(sort).Select(x => query.SelectedColumns(["CODE"], sort).ToList().IndexOf(x.Column)).ToList();
        while (true)
        {
            var result = await ExecuteAsync(query.Rows(["CODE"], sort, position is null ? offset : 0, size + 1, position));
            Assert.True(query.CanContinue(["CODE"], sort, [.. result.Columns.Select(x => x.DbType)]));
            codes.AddRange(result.Rows.Take(size).Select(x => x[0]!));
            if (result.Rows.Count <= size)
            {
                return codes;
            }

            var last = result.Rows[size - 1];
            position = new([.. indexes.Select(i => new CursorValue(last[i], result.Columns[i].DbType))]);
            Assert.True(codes.Count <= PagingCases.Rows.Count, "同じ行を繰り返しています。");
        }
    }

    [Theory]
    [InlineData("CODE", SortDirection.Asc)]
    [InlineData("CODE", SortDirection.Desc)]
    [InlineData("T", SortDirection.Asc)]
    [InlineData("T", SortDirection.Desc)]
    [InlineData("V", SortDirection.Asc)]
    [InlineData("V", SortDirection.Desc)]
    [InlineData("N", SortDirection.Asc)]
    [InlineData("N", SortDirection.Desc)]
    [InlineData("BIG", SortDirection.Asc)]
    [InlineData("BIG", SortDirection.Desc)]
    [InlineData("TS", SortDirection.Asc)]
    [InlineData("TS", SortDirection.Desc)]
    [InlineData("C", SortDirection.Asc)]
    [InlineData("C", SortDirection.Desc)]
    public async Task 続きを最後まで読むと全行が一回ずつ出る(string sortColumn, SortDirection direction)
    {
        var codes = await ReadToEndAsync(await PagingQueryAsync(), [new(sortColumn, direction)], 0);

        Assert.Equal(PagingCases.Rows.Select(x => x.Code).Order(StringComparer.Ordinal), codes.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task 途中へ飛んだ後の続きも同じ並びになる()
    {
        var query = await PagingQueryAsync();
        IReadOnlyList<SortKey> sort = [new("T", SortDirection.Desc), new("N", SortDirection.Asc), new("TS", SortDirection.Desc)];

        var all = await ReadToEndAsync(query, sort, 0);

        Assert.Equal(1_000, all.Distinct().Count());
        Assert.Equal(all.Skip(450), await ReadToEndAsync(query, sort, 450));
        // 1 回で全部読んだときとも同じ
        Assert.Equal(all, (await ExecuteAsync(query.Rows(["CODE"], sort, 0, 1_000, null))).Rows.Select(x => x[0]));
    }

    [Fact]
    public async Task 整数の合計があふれず平均が切り捨てられない()
    {
        var totals = await ExecuteAsync((await LargeQueryAsync()).Totals(["ID", "PRICE"]));
        Assert.Equal(["100000", "10000050000"], totals.Rows[0]);

        var average = await QueryAsync(LargeSql, "ID", All, ("PRICE", ColumnType.Number, Aggregate.Avg));
        Assert.StartsWith("100000.5", (await ExecuteAsync(average.Totals(["PRICE"]))).Rows[0][0]);
    }

    [Fact]
    public async Task 十万行でアプリ側の処理が一秒以内に終わる()
    {
        var query = await LargeQueryAsync(new FilterCondition("PRICE", FilterOperator.Gt, ["0"]));
        var statement = query.Rows(["ID", "NAME", "PRICE"], [new("PRICE", SortDirection.Desc)], 0, 201, null);
        await ExecuteAsync(statement);

        var database = await MedianAsync(() => _fixture.ExecuteAsync(
            $"SELECT COUNT(*) FROM (SELECT ID, NAME, PRICE FROM LARGE_CASES WHERE PRICE > 0) q"));
        var total = await MedianAsync(() => ExecuteAsync(statement));

        TestContext.Current.SendDiagnosticMessage(
            $"{_fixture.Config.Provider}: 100,000 行の最初の 200 行 {total:0}ms（DB で数えるだけなら {database:0}ms）");
        Assert.SkipWhen(_fixture.TimingUnreliable is not null, _fixture.TimingUnreliable ?? "");
        // DB の時間を引かなくても収まる
        Assert.InRange(total, 0, 1_000);

        static async Task<double> MedianAsync(Func<Task> action)
        {
            var times = new List<double>();
            for (var i = 0; i < 5; i++)
            {
                var watch = Stopwatch.StartNew();
                await action();
                times.Add(watch.Elapsed.TotalMilliseconds);
            }

            return times.Order().ElementAt(2);
        }
    }

    [Fact]
    public async Task ログにSQLは残り値は残らない()
    {
        var logger = new ListLogger();
        var query = await QueryAsync(PagingSql, "CODE", new FilterCondition("V", FilterOperator.Eq, ["secret-value"]),
            ("CODE", ColumnType.Text, null), ("V", ColumnType.Text, null));

        await _fixture.CreateScreenDatabase(logger).ExecuteAsync("c", query.Rows(["CODE"], [], 0, 10, null), 60, false, Ct);

        var message = Assert.Single(logger.Messages);
        Assert.Contains("PAGING_CASES", message);
        Assert.DoesNotContain("secret-value", message);
    }

    private sealed class ListLogger : ILogger<ScreenDatabase>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }
}
