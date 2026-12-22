using System.Data.Common;
using DataViewer.Core.Configuration;
using DataViewer.Core.Editing;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Database.Tests;

[Collection(SqlServerDatabase.Name)]
public sealed class SqlServerUpdatePlannerTests(SqlServerFixture fixture) : UpdatePlannerTests(fixture)
{
    protected override string[] Setup =>
    [
        "CREATE TABLE DV_EDIT_MAIN (ID INT PRIMARY KEY, SEQ INT IDENTITY(1,1), NAME NVARCHAR(50), TOTAL AS (ID * 2), NOTE NVARCHAR(MAX))",
        "CREATE TABLE DV_EDIT_OTHER (ID INT PRIMARY KEY, LABEL NVARCHAR(20))",
        "CREATE VIEW DV_EDIT_VIEW AS SELECT ID, NAME FROM DV_EDIT_MAIN",
    ];
}

[Collection(OracleDatabase.Name)]
public sealed class OracleUpdatePlannerTests(OracleFixture fixture) : UpdatePlannerTests(fixture)
{
    protected override string[] Setup =>
    [
        "CREATE TABLE DV_EDIT_MAIN (ID NUMBER(10) PRIMARY KEY, SEQ NUMBER GENERATED ALWAYS AS IDENTITY, NAME VARCHAR2(50), TOTAL NUMBER GENERATED ALWAYS AS (ID * 2) VIRTUAL, NOTE CLOB)",
        "CREATE TABLE DV_EDIT_OTHER (ID NUMBER(10) PRIMARY KEY, LABEL VARCHAR2(20))",
        "CREATE VIEW DV_EDIT_VIEW AS SELECT ID, NAME FROM DV_EDIT_MAIN",
    ];
}

[Collection(Oracle11Database.Name)]
public sealed class Oracle11UpdatePlannerTests(Oracle11Fixture fixture) : UpdatePlannerTests(fixture)
{
    protected override string[] Setup =>
    [
        "CREATE TABLE DV_EDIT_MAIN (ID NUMBER(10) PRIMARY KEY, SEQ NUMBER(10), NAME VARCHAR2(50), TOTAL NUMBER GENERATED ALWAYS AS (ID * 2) VIRTUAL, NOTE CLOB)",
        "CREATE TABLE DV_EDIT_OTHER (ID NUMBER(10) PRIMARY KEY, LABEL VARCHAR2(20))",
        "CREATE VIEW DV_EDIT_VIEW AS SELECT ID, NAME FROM DV_EDIT_MAIN",
    ];
}

[Collection(PostgreSqlDatabase.Name)]
public sealed class PostgreSqlUpdatePlannerTests(PostgreSqlFixture fixture) : UpdatePlannerTests(fixture)
{
    protected override string[] Setup =>
    [
        "CREATE TABLE DV_EDIT_MAIN (ID INT PRIMARY KEY, SEQ INT GENERATED ALWAYS AS IDENTITY, NAME VARCHAR(50), TOTAL INT GENERATED ALWAYS AS (ID * 2) STORED, NOTE TEXT)",
        "CREATE TABLE DV_EDIT_OTHER (ID INT PRIMARY KEY, LABEL VARCHAR(20))",
        "CREATE VIEW DV_EDIT_VIEW AS SELECT ID, NAME FROM DV_EDIT_MAIN",
    ];
}

/// <summary>更新方法の判定を、実物の DB の列の情報とカタログで確かめる。</summary>
public abstract class UpdatePlannerTests
{
    private readonly DatabaseFixture _fixture;

    protected UpdatePlannerTests(DatabaseFixture fixture)
    {
        _fixture = fixture;
        Assert.SkipWhen(fixture.Unavailable is not null, fixture.Unavailable ?? "");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected abstract string[] Setup { get; }

    private async Task CreateTablesAsync()
    {
        foreach (var sql in new[] { "DROP VIEW DV_EDIT_VIEW", "DROP TABLE DV_EDIT_OTHER", "DROP TABLE DV_EDIT_MAIN" })
        {
            try
            {
                await _fixture.ExecuteAsync(sql);
            }
            catch (DbException)
            {
                // 前回の表がない
            }
        }

        await _fixture.ExecuteAsync(Setup);
    }

    /// <summary>試し実行と同じ手順で、列の情報を読んでから判定する。</summary>
    private async Task<UpdatePlan> PlanAsync(ScreenSource source)
    {
        await CreateTablesAsync();
        var screens = _fixture.CreateScreenDatabase();
        var probe = new ScreenConfig("x", "/x", "c", source, []);
        var empty = new ScreenView("s", probe, _fixture.Config.Provider, [], [], new Dictionary<string, object?>());
        var described = await screens.DescribeAsync("c", new ScreenQuery(empty, new FilterGroup(FilterOp.And, []), DateOnly.MinValue).Describe(), 30, Ct);
        // PostgreSQL は名前を小文字で返すため、列は DB が返した名前で定義する
        var key = described.First(x => x.Name.Equals("ID", StringComparison.OrdinalIgnoreCase)).Name;
        var config = probe with
        {
            Source = source with { KeyColumns = [key] },
            Columns = [.. described.Select(x => new ScreenColumn(x.Name, x.Name, ColumnType.Text))],
        };
        var target = UpdatePlanner.FindTarget(config, described);
        var table = target is null ? null : await TableCatalog.DescribeTableAsync(_fixture.CreateDatabase(), "c", _fixture.Config.Provider, target, Ct);
        return UpdatePlanner.Plan(config, described, table);
    }

    private static string[] Upper(IEnumerable<string> names) => [.. names.Select(x => x.ToUpperInvariant()).Order()];

    [Fact]
    public async Task 表を選ぶ方式は主キーのある表なら自動で更新できる()
    {
        var plan = await PlanAsync(new(SourceMode.Table, Table: _fixture.Config.Provider == DatabaseProvider.PostgreSql ? "dv_edit_main" : "DV_EDIT_MAIN"));

        Assert.True(plan.CanEdit, string.Join(" ", plan.Reasons));
        Assert.Equal("DV_EDIT_MAIN", plan.Table!.Name.ToUpperInvariant());
        Assert.Contains("NAME", Upper(plan.ColumnMap.Keys));
        // 計算列とキーは、どの DB でも編集できない
        Assert.Contains("TOTAL", Upper(plan.ReadOnlyColumns));
        Assert.Contains("ID", Upper(plan.ReadOnlyColumns));
        Assert.DoesNotContain("NAME", Upper(plan.ReadOnlyColumns));
    }

    [Fact]
    public async Task SQLが一つの表だけを読むなら自動で判定する()
    {
        var plan = await PlanAsync(new(SourceMode.Sql, Sql: "SELECT ID, NAME, TOTAL FROM DV_EDIT_MAIN WHERE {{filter}} -- 末尾"));

        Assert.True(plan.CanEdit, string.Join(" ", plan.Reasons));
        Assert.Equal(["ID", "NAME", "TOTAL"], Upper(plan.ColumnMap.Keys));
        Assert.Equal(["ID", "TOTAL"], Upper(plan.ReadOnlyColumns));
    }

    [Fact]
    public async Task 結合したSQLは自動にしない()
    {
        var plan = await PlanAsync(new(SourceMode.Sql, Sql: "SELECT p.ID, p.NAME, o.LABEL FROM DV_EDIT_MAIN p JOIN DV_EDIT_OTHER o ON o.ID = p.ID"));

        Assert.False(plan.CanEdit);
        var reason = Assert.Single(plan.Reasons).ToUpperInvariant();
        Assert.Contains("DV_EDIT_MAIN", reason);
        Assert.Contains("DV_EDIT_OTHER", reason);
    }

    [Fact]
    public async Task ビューは主キーがないか元の表に展開されて判定する()
    {
        var plan = await PlanAsync(new(SourceMode.Sql, Sql: "SELECT * FROM DV_EDIT_VIEW"));

        // SQL Server は元の表に展開して更新でき、ほかの DB はビューに主キーがないため理由を示す
        Assert.True(plan.CanEdit || plan.Reasons.Single().Contains("主キーがありません", StringComparison.Ordinal), string.Join(" ", plan.Reasons));
    }
}
