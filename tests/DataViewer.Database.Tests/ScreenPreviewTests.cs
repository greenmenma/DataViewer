using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Database.Tests;

[Collection(SqlServerDatabase.Name)]
public sealed class SqlServerPreviewTests(SqlServerFixture fixture) : ScreenPreviewTests(fixture)
{
    protected override string UnusualTypesSql
        => "SELECT CAST('a' AS nvarchar(max)) AS LONG_TEXT, CAST('<a/>' AS xml) AS XML_VALUE, CAST(1 AS varbinary(10)) AS BIN, CAST('a' AS varchar(5)) AS SHORT_TEXT";
}

[Collection(OracleDatabase.Name)]
public sealed class OraclePreviewTests(OracleFixture fixture) : ScreenPreviewTests(fixture)
{
    protected override string UnusualTypesSql => OracleTypes;
}

[Collection(Oracle11Database.Name)]
public sealed class Oracle11PreviewTests(Oracle11Fixture fixture) : ScreenPreviewTests(fixture)
{
    protected override string UnusualTypesSql => OracleTypes;
}

[Collection(PostgreSqlDatabase.Name)]
public sealed class PostgreSqlPreviewTests(PostgreSqlFixture fixture) : ScreenPreviewTests(fixture)
{
    protected override string UnusualTypesSql
        => """SELECT '{}'::json AS "LONG_TEXT", '<a/>'::xml AS "XML_VALUE", '\x01'::bytea AS "BIN", 'a'::text AS "SHORT_TEXT" """;
}

/// <summary>試し実行と表の一覧を、実物の DB で確かめる。</summary>
public abstract class ScreenPreviewTests
{
    protected const string OracleTypes
        = "SELECT TO_CLOB('a') AS LONG_TEXT, XMLTYPE('<a/>').getClobVal() AS XML_VALUE, HEXTORAW('01') AS BIN, CAST('a' AS VARCHAR2(5)) AS SHORT_TEXT FROM DUAL";

    private readonly DatabaseFixture _fixture;

    protected ScreenPreviewTests(DatabaseFixture fixture)
    {
        _fixture = fixture;
        Assert.SkipWhen(fixture.Unavailable is not null, fixture.Unavailable ?? "");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>長い文字、XML、バイナリ、短い文字の 4 列を返す。</summary>
    protected abstract string UnusualTypesSql { get; }

    private async Task<ScreenPreview> PreviewAsync(ScreenSource source)
    {
        var config = new ScreenConfig("x", "/x", "c", source, []);
        var view = new ScreenView("s", config, _fixture.Config.Provider, [], [], new Dictionary<string, object?>());
        var statement = new ScreenQuery(view, new FilterGroup(FilterOp.And, []), new DateOnly(2026, 12, 27)).Preview(50);
        var result = await _fixture.CreateScreenDatabase().ExecuteAsync("c", statement, 30, true, Ct);
        result = await TableCatalog.AddPrimaryKeyAsync(_fixture.CreateDatabase(), "c", _fixture.Config.Provider, source, result, Ct);
        return ScreenPreview.Create(config, _fixture.Config.Provider, result, statement.Text, TimeSpan.Zero);
    }

    private async Task RecreateAsync(string table, string columns)
    {
        try
        {
            await _fixture.ExecuteAsync($"DROP TABLE {table}");
        }
        catch (System.Data.Common.DbException)
        {
            // まだない
        }

        await _fixture.ExecuteAsync($"CREATE TABLE {table} ({columns})");
    }

    [Fact]
    public async Task 主キーを候補に示し_なければ警告する()
    {
        await RecreateAsync("KEY_CASES", "A INT NOT NULL, B INT NOT NULL, C INT, CONSTRAINT PK_KEY_CASES PRIMARY KEY (A, B)");
        await _fixture.ExecuteAsync("INSERT INTO KEY_CASES VALUES (1, 1, 5)", "INSERT INTO KEY_CASES VALUES (1, 2, 5)");

        // 引用符のない名前は、Oracle では大文字、PostgreSQL では小文字になる
        var name = _fixture.Config.Provider == DatabaseProvider.PostgreSql ? "key_cases" : "KEY_CASES";
        var all = await PreviewAsync(new(SourceMode.Table, Table: name));
        Assert.Equal(["A", "B"], all.SuggestedKeyColumns.Select(x => x.ToUpperInvariant()).Order());
        Assert.Contains(all.Warnings, x => x.Contains("行を一意にする列"));

        // Oracle のドライバーは、SQL の結果の主キーを教えてくれない
        var bySql = await PreviewAsync(new(SourceMode.Sql, Sql: "SELECT C, B, A FROM KEY_CASES"));
        Assert.Equal(_fixture.Config.Provider == DatabaseProvider.Oracle ? 0 : 2, bySql.SuggestedKeyColumns.Count);

        // 主キーの一部しかなければ、行を見分けられない
        Assert.Empty((await PreviewAsync(new(SourceMode.Sql, Sql: "SELECT A, C FROM KEY_CASES"))).SuggestedKeyColumns);
    }

    [Fact]
    public async Task 扱えない型の列を区別する()
    {
        var columns = (await PreviewAsync(new(SourceMode.Sql, Sql: UnusualTypesSql))).Columns;

        Assert.Equal([true, true, false, true], columns.Select(x => x.IsSupported));
        Assert.Equal([false, false, false, true], columns.Select(x => x.Sortable));
    }

    [Fact]
    public async Task 引用符や空白を含む表の名前でも検索でき_一覧から見つけられる()
    {
        const string name = "Order's 明細 [2026]";
        var quoted = SqlSyntax.For(_fixture.Config.Provider).Quote(name);
        await RecreateAsync(quoted, "ID INT");
        await _fixture.ExecuteAsync($"INSERT INTO {quoted} VALUES (7)");

        var tables = await TableCatalog.FindAsync(_fixture.CreateDatabase(), "c", _fixture.Config.Provider, "'s 明細 [", Ct);
        var table = Assert.Single(tables);
        Assert.Equal((name, false), (table.Name, table.IsView));

        var preview = await PreviewAsync(new(SourceMode.Table, table.Schema, table.Name));
        Assert.Equal("7", preview.Rows.Single().Single());
    }

    [Fact]
    public async Task 列のコメントを_表からもSQLからも読める()
    {
        var provider = _fixture.Config.Provider;
        await RecreateAsync("COMMENT_CASES", "ID INT, CUSTOMER INT");
        await _fixture.ExecuteAsync(provider == DatabaseProvider.SqlServer
            ? "EXEC sys.sp_addextendedproperty 'MS_Description', N'得意先', 'SCHEMA', 'dbo', 'TABLE', 'COMMENT_CASES', 'COLUMN', 'CUSTOMER'"
            : "COMMENT ON COLUMN COMMENT_CASES.CUSTOMER IS '得意先'");

        var name = provider == DatabaseProvider.PostgreSql ? "comment_cases" : "COMMENT_CASES";
        var column = provider == DatabaseProvider.PostgreSql ? "customer" : "CUSTOMER";
        Assert.Equal(new Dictionary<string, string> { [column] = "得意先" }, await CommentsAsync(new(SourceMode.Table, Table: name)));

        if (provider == DatabaseProvider.Oracle)
        {
            await _fixture.ExecuteAsync("CREATE OR REPLACE SYNONYM COMMENT_ALIAS FOR COMMENT_CASES");
            Assert.Equal(new Dictionary<string, string> { [column] = "得意先" }, await CommentsAsync(new(SourceMode.Table, Table: "COMMENT_ALIAS")));
        }

        // Oracle のドライバーは、SQL の結果の元の表を教えてくれないことがある
        var bySql = await CommentsAsync(new(SourceMode.Sql, Sql: "SELECT ID, CUSTOMER AS C FROM COMMENT_CASES"));
        if (provider != DatabaseProvider.Oracle)
        {
            Assert.Equal("得意先", Assert.Single(bySql).Value);
        }
    }

    private async Task<IReadOnlyDictionary<string, string>> CommentsAsync(ScreenSource source)
    {
        var view = new ScreenView("s", new ScreenConfig("x", "/x", "c", source, []), _fixture.Config.Provider, [], [], new Dictionary<string, object?>());
        var statement = new ScreenQuery(view, new FilterGroup(FilterOp.And, []), new DateOnly(2026, 12, 27)).Preview(50);
        var result = await _fixture.CreateScreenDatabase().ExecuteAsync("c", statement, 30, true, Ct);
        return await TableCatalog.FindCommentsAsync(_fixture.CreateDatabase(), "c", _fixture.Config.Provider, source, result, Ct);
    }
}
