using System.Data.Common;
using DataViewer.Core.Configuration;
using DataViewer.Core.Editing;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Database.Tests;

[Collection(SqlServerDatabase.Name)]
public sealed class SqlServerWriterTests(SqlServerFixture fixture) : ScreenWriterTests(fixture)
{
    protected override string Create => """
        CREATE TABLE DV_EDIT_SAVE (ID INT PRIMARY KEY, NAME NVARCHAR(50) NOT NULL, NOTE NVARCHAR(50) NULL, AMOUNT DECIMAL(38, 0) NULL,
          CODE CHAR(5) NULL, RATE FLOAT NULL, AT DATETIME NULL, AT2 DATETIME2 NULL, OFS DATETIMEOFFSET NULL, OWNER NVARCHAR(10) NULL, VER INT NULL)
        """;

    protected override string Seed(int id, string owner) => $"""
        INSERT INTO DV_EDIT_SAVE VALUES ({id}, N'名前{id}', N'', 12345678901234567890123456789012345678, 'A', 0.1,
          '2026-01-01T10:00:00.123', '2026-01-01T10:00:00.1234567', '2026-01-01T10:00:00.1234567+09:00', N'{owner}', 1)
        """;
}

[Collection(OracleDatabase.Name)]
public sealed class OracleWriterTests(OracleFixture fixture) : ScreenWriterTests(fixture)
{
    protected override string Create => OracleCreate;

    protected override string Seed(int id, string owner) => OracleSeed(id, owner);
}

[Collection(Oracle11Database.Name)]
public sealed class Oracle11WriterTests(Oracle11Fixture fixture) : ScreenWriterTests(fixture)
{
    protected override string Create => OracleCreate;

    protected override string Seed(int id, string owner) => OracleSeed(id, owner);
}

[Collection(PostgreSqlDatabase.Name)]
public sealed class PostgreSqlWriterTests(PostgreSqlFixture fixture) : ScreenWriterTests(fixture)
{
    protected override string Create => """
        CREATE TABLE DV_EDIT_SAVE (ID INT PRIMARY KEY, NAME VARCHAR(50) NOT NULL, NOTE VARCHAR(50), AMOUNT NUMERIC(38, 0),
          CODE CHAR(5), RATE DOUBLE PRECISION, AT TIMESTAMP(3), AT2 TIMESTAMP, OFS TIMESTAMPTZ, OWNER VARCHAR(10), VER INT)
        """;

    protected override string Seed(int id, string owner) => $"""
        INSERT INTO DV_EDIT_SAVE VALUES ({id}, '名前{id}', '', 12345678901234567890123456789012345678, 'A', 0.1,
          '2026-01-01 10:00:00.123', '2026-01-01 10:00:00.123456', '2026-01-01 10:00:00.123456+09:00', '{owner}', 1)
        """;
}

/// <summary>保存の実行を、実物の DB で確かめる。手順は保存の API と同じ（ChangeSteps）。</summary>
public abstract class ScreenWriterTests
{
    protected const string OracleCreate = """
        CREATE TABLE DV_EDIT_SAVE (ID NUMBER(10) PRIMARY KEY, NAME VARCHAR2(50) NOT NULL, NOTE VARCHAR2(50), AMOUNT NUMBER(38),
          CODE CHAR(5), RATE BINARY_DOUBLE, AT DATE, AT2 TIMESTAMP(6), OFS TIMESTAMP(6) WITH TIME ZONE, OWNER VARCHAR2(10), VER NUMBER(10))
        """;

    private readonly DatabaseFixture _fixture;

    protected ScreenWriterTests(DatabaseFixture fixture)
    {
        _fixture = fixture;
        Assert.SkipWhen(fixture.Unavailable is not null, fixture.Unavailable ?? "");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected abstract string Create { get; }

    /// <summary>ID の行を 1 行入れる。値はどの DB でも同じ意味にする。</summary>
    protected abstract string Seed(int id, string owner);

    protected static string OracleSeed(int id, string owner) => $"""
        INSERT INTO DV_EDIT_SAVE VALUES ({id}, '名前{id}', '', 12345678901234567890123456789012345678, 'A', 0.1,
          TO_DATE('2026-01-01 10:00:00', 'YYYY-MM-DD HH24:MI:SS'), TIMESTAMP '2026-01-01 10:00:00.123456',
          TIMESTAMP '2026-01-01 10:00:00.123456 +09:00', '{owner}', 1)
        """;

    private sealed record Session(ScreenView View, UpdatePlan Plan, Dictionary<int, (Dictionary<string, string?> Values, RowKey Key)> Rows)
    {
        /// <summary>PostgreSQL は名前を小文字で返すため、大文字と小文字を区別せずに探す。</summary>
        public string N(string name) => View.Columns.First(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Name;

        public string? Value(int id, string column) => Rows[id].Values[N(column)];
    }

    private async Task SetUpAsync(params int[] ids)
    {
        foreach (var sql in new[] { "DROP TABLE DV_EDIT_SAVE" })
        {
            try
            {
                await _fixture.ExecuteAsync(sql);
            }
            catch (DbException)
            {
                // 初回はない
            }
        }

        await _fixture.ExecuteAsync([Create, .. ids.Select(x => Seed(x, x % 2 == 0 ? "B" : "A"))]);
    }

    /// <summary>試し実行、更新方法の判定、検索を、画面と同じ手順で行う。</summary>
    private async Task<Session> OpenAsync(string[]? rowFilters = null, Func<ScreenEdit, ScreenEdit>? edit = null, int limit = 100)
    {
        var screens = _fixture.CreateScreenDatabase();
        var provider = _fixture.Config.Provider;
        var source = new ScreenSource(SourceMode.Sql, Sql: "SELECT * FROM DV_EDIT_SAVE");
        var probe = new ScreenConfig("x", "/x", "c", source, []);
        var empty = new ScreenView("s", probe, provider, [], [], new Dictionary<string, object?>());
        var preview = ScreenPreview.Create(probe, provider,
            await screens.ExecuteAsync("c", new ScreenQuery(empty, new FilterGroup(FilterOp.And, []), DateOnly.MinValue).Preview(1), 30, true, Ct), "", TimeSpan.Zero);
        var columns = preview.Columns.Select(x => new ScreenColumn(x.Name, x.Name, x.Type, x.DbType)).ToList();
        var id = columns.First(x => x.Name.Equals("ID", StringComparison.OrdinalIgnoreCase)).Name;
        var config = probe with { Source = source with { KeyColumns = [id] }, Columns = columns };
        config = config with { Edit = edit?.Invoke(new ScreenEdit(Enabled: true, AllowInsert: true, AllowDelete: true)) ?? new(Enabled: true, AllowInsert: true, AllowDelete: true) };
        var described = await screens.DescribeAsync("c", new ScreenQuery(empty with { Config = config }, new FilterGroup(FilterOp.And, []), DateOnly.MinValue).Describe(), 30, Ct);
        var target = UpdatePlanner.FindTarget(config, described);
        var table = target is null ? null : await TableCatalog.DescribeTableAsync(_fixture.CreateDatabase(), "c", provider, target, Ct);
        var plan = UpdatePlanner.Plan(config, described, table);
        Assert.True(plan.CanEdit, string.Join(" ", plan.Reasons));

        var view = new ScreenView("s", config, provider, columns, rowFilters ?? [], new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["userId"] = "U1" });
        var names = columns.Select(x => x.Name).ToList();
        var result = await screens.ExecuteAsync("c", new ScreenQuery(view with { RowFilters = [] }, new FilterGroup(FilterOp.And, []), DateOnly.MinValue)
            .Rows(names, [], 0, limit, null), 30, false, Ct);
        var rows = result.Rows.ToDictionary(
            x => int.Parse(x[0]!, System.Globalization.CultureInfo.InvariantCulture),
            x => (names.Index().ToDictionary(c => c.Item, c => x[c.Index]),
                new RowKey([new(x[0], result.Columns[0].DbType)], config.Edit.VersionColumn is { } v ? new(x[names.IndexOf(v)], result.Columns[names.IndexOf(v)].DbType) : null)));
        return new(view, plan, rows);
    }

    private async Task<WriteResult> SaveAsync(Session session, ChangeSet changes, ConnectionConfig? config = null, int timeoutSeconds = 30)
    {
        var keys = changes.Updates.Concat(changes.Deletes)
            .ToDictionary(x => x.ClientId, x => session.Rows[int.Parse(x.RowKey!, System.Globalization.CultureInfo.InvariantCulture)].Key);
        var steps = ChangeSteps.Build(new ChangeCompiler(session.View, session.Plan, DateOnly.MinValue), session.View, changes, keys);
        return await _fixture.CreateScreenWriter(config).SaveAsync("c", steps, timeoutSeconds, Ct);
    }

    private static RowChange Update(Session s, int id, params (string Column, string? Value)[] values)
        => new($"u{id}", id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            values.ToDictionary(x => s.N(x.Column), x => x.Value),
            values.ToDictionary(x => s.N(x.Column), x => s.Value(id, x.Column)));

    private static RowChange Delete(int id) => new($"d{id}", id.ToString(System.Globalization.CultureInfo.InvariantCulture), new Dictionary<string, string?>(), new Dictionary<string, string?>());

    private static RowChange Insert(Session s, int id, string owner = "A")
        => new($"n{id}", null, new Dictionary<string, string?> { [s.N("ID")] = $"{id}", [s.N("NAME")] = $"追加{id}", [s.N("OWNER")] = owner }, new Dictionary<string, string?>());

    private async Task<Dictionary<int, string?>> NamesAsync()
    {
        var session = await OpenAsync();
        return session.Rows.ToDictionary(x => x.Key, x => session.Value(x.Key, "NAME"));
    }

    private static void AssertSaved(WriteResult result)
        => Assert.True(result.Committed, string.Join(" ", result.Steps.Select(x => $"{x.ClientId}:{x.Outcome}:{x.Message}:{x.Detail}")));

    [Fact]
    public async Task 削除と変更と追加をまとめて保存する()
    {
        await SetUpAsync(1, 2, 3);
        var s = await OpenAsync();

        var result = await SaveAsync(s, new([Insert(s, 4)], [Update(s, 2, ("NAME", "変更後"))], [Delete(1)]));

        AssertSaved(result);
        Assert.Equal(new Dictionary<int, string?> { [2] = "変更後", [3] = "名前3", [4] = "追加4" }, await NamesAsync());
        // 変更した行は、保存した後の値を読み直す
        var saved = result.Steps.Single(x => x.ClientId == "u2").Saved!;
        Assert.Equal("変更後", saved[s.View.Columns.ToList().FindIndex(x => x.Name == s.N("NAME"))]);
    }

    [Fact]
    public async Task 三行目が制約に反したら一行目と二行目も残らない()
    {
        await SetUpAsync(1, 2, 3);
        var s = await OpenAsync();

        var result = await SaveAsync(s, new([Insert(s, 5), Insert(s, 3)], [Update(s, 2, ("NAME", "変更後"))], []));

        Assert.False(result.Committed);
        var failed = result.Steps[^1];
        Assert.Equal(("n3", ChangeOutcome.Failed), (failed.ClientId, failed.Outcome));
        Assert.NotNull(failed.Detail);
        Assert.Equal(new Dictionary<int, string?> { [1] = "名前1", [2] = "名前2", [3] = "名前3" }, await NamesAsync());
    }

    [Fact]
    public async Task ほかの人が変えた行は競合として相手の値を返す()
    {
        await SetUpAsync(1);
        var s = await OpenAsync();
        await _fixture.ExecuteAsync("UPDATE DV_EDIT_SAVE SET NAME = N'ほかの人' WHERE ID = 1");

        var result = await SaveAsync(s, new([], [Update(s, 1, ("NAME", "自分"))], []));

        Assert.False(result.Committed);
        var step = Assert.Single(result.Steps);
        Assert.Equal(ChangeOutcome.Conflict, step.Outcome);
        Assert.Equal(["ほかの人"], step.Current!);
    }

    [Theory]
    [InlineData("CODE", "B")]
    [InlineData("NOTE", "x")]
    [InlineData("AMOUNT", "1")]
    [InlineData("RATE", "0.2")]
    [InlineData("AT", "2026-02-01T00:00:00")]
    [InlineData("AT2", "2026-02-01T00:00:00")]
    [InlineData("OFS", "2026-02-01T00:00:00")]
    [InlineData("VER", "2")]
    public async Task 相手が変えていなければ競合にしない(string column, string value)
    {
        await SetUpAsync(1);
        // 版の列（VER）では、元の値が NULL の場合を確かめる
        await _fixture.ExecuteAsync("UPDATE DV_EDIT_SAVE SET VER = NULL WHERE ID = 1 AND 'VER' = '" + column + "'");
        var s = await OpenAsync();

        var result = await SaveAsync(s, new([], [Update(s, 1, (column, value))], []));

        AssertSaved(result);
        // 固定長の文字は、末尾が空白で埋まって返る
        Assert.Equal(value, (await OpenAsync()).Value(1, column)?.Replace(".000", "", StringComparison.Ordinal).TrimEnd());
    }

    [Fact]
    public async Task ほかの人が削除した行は削除済みとして返す()
    {
        await SetUpAsync(1, 3);
        var s = await OpenAsync();
        await _fixture.ExecuteAsync("DELETE FROM DV_EDIT_SAVE WHERE ID IN (1, 3)");

        var result = await SaveAsync(s, new([], [Update(s, 1, ("NAME", "自分"))], [Delete(3)]));

        Assert.Equal([ChangeOutcome.Deleted, ChangeOutcome.Deleted], result.Steps.Select(x => x.Outcome));
    }

    [Fact]
    public async Task 版の列があればそれで競合を確かめる()
    {
        await SetUpAsync(1, 3);
        var s = await OpenAsync(edit: x => x with { VersionColumn = _fixture.Config.Provider == DatabaseProvider.PostgreSql ? "ver" : "VER" });
        // 名前は変えず、版だけを進める
        await _fixture.ExecuteAsync("UPDATE DV_EDIT_SAVE SET OWNER = 'Z', VER = VER + 1 WHERE ID = 1");

        var result = await SaveAsync(s, new([], [Update(s, 1, ("NAME", "自分")), Update(s, 3, ("NAME", "自分"))], []));

        Assert.Equal([ChangeOutcome.Conflict, ChangeOutcome.Saved], result.Steps.Select(x => x.Outcome));
    }

    [Fact]
    public async Task 見られる範囲の外の行と範囲の外へ出す変更は保存しない()
    {
        await SetUpAsync(1, 2);
        var s = await OpenAsync(rowFilters: ["OWNER = 'A'"]);

        foreach (var (changes, message) in new (ChangeSet, string)[]
        {
            (new([], [Update(s, 2, ("NAME", "x"))], []), "この行は見られる範囲の外にあります。"),
            (new([], [], [Delete(2)]), "この行は見られる範囲の外にあります。"),
            (new([], [Update(s, 1, ("OWNER", "B"))], []), "見られる範囲の外になる変更はできません。"),
            (new([Insert(s, 9, "B")], [], []), "見られる範囲の外になる変更はできません。"),
        })
        {
            var result = await SaveAsync(s, changes);

            var step = Assert.Single(result.Steps);
            Assert.Equal((ChangeOutcome.OutOfRange, message), (step.Outcome, step.Message));
        }

        AssertSaved(await SaveAsync(s, new([Insert(s, 7, "A")], [Update(s, 1, ("NAME", "範囲内"))], [])));
        Assert.Equal(new Dictionary<int, string?> { [1] = "範囲内", [2] = "名前2", [7] = "追加7" }, await NamesAsync());
    }

    [Fact]
    public async Task 更新用のアカウントで実行する()
    {
        await SetUpAsync(1);
        var s = await OpenAsync();
        var good = _fixture.Config.Read!;
        var bad = _fixture.Account(good.UserName, "wrong-password");

        AssertSaved(await SaveAsync(s, new([], [Update(s, 1, ("NAME", "更新用"))], []), _fixture.Config with { Read = bad, Write = good }));
        await Assert.ThrowsAsync<ExternalDatabaseException>(
            () => SaveAsync(s, new([], [Update(s, 1, ("NOTE", "x"))], []), _fixture.Config with { Read = good, Write = bad }));
    }

    [Fact]
    public async Task 更新用SQLの画面も同じ決まりで保存する()
    {
        await SetUpAsync(1, 3);
        var s = await OpenAsync(edit: x => x with
        {
            Mode = UpdateMode.Sql,
            UpdateSql = "UPDATE DV_EDIT_SAVE SET NAME = :NAME WHERE ID = :old_ID AND NAME = :old_NAME -- 元の名前と同じときだけ",
        });
        await _fixture.ExecuteAsync("UPDATE DV_EDIT_SAVE SET NAME = N'ほかの人' WHERE ID = 3");

        var result = await SaveAsync(s, new([], [Update(s, 1, ("NAME", "SQLで")), Update(s, 3, ("NAME", "SQLで"))], []));

        Assert.Equal([ChangeOutcome.Saved, ChangeOutcome.Conflict], result.Steps.Select(x => x.Outcome));
        Assert.False(result.Committed);
        AssertSaved(await SaveAsync(s, new([], [Update(s, 1, ("NAME", "SQLで"))], [])));
        Assert.Equal("SQLで", (await NamesAsync())[1]);
    }

    private string Version => _fixture.Config.Provider == DatabaseProvider.PostgreSql ? "ver" : "VER";

    [Fact]
    public async Task 版の列で競合したら今の版を返し_その版で上書きできる()
    {
        await SetUpAsync(1);
        var s = await OpenAsync(edit: x => x with { VersionColumn = Version });
        await _fixture.ExecuteAsync("UPDATE DV_EDIT_SAVE SET NAME = N'ほかの人', VER = VER + 1 WHERE ID = 1");

        var first = Assert.Single((await SaveAsync(s, new([], [Update(s, 1, ("NAME", "自分"))], []))).Steps);

        Assert.Equal(ChangeOutcome.Conflict, first.Outcome);
        Assert.Equal(["ほかの人", "2"], first.Current!);
        var key = s.Rows[1].Key;
        s.Rows[1] = (s.Rows[1].Values, key with { Version = key.Version! with { Value = first.Current![^1] } });
        AssertSaved(await SaveAsync(s, new([], [Update(s, 1, ("NAME", "自分"))], [])));
        Assert.Equal("自分", (await NamesAsync())[1]);
    }

    [Fact]
    public async Task 版の列がなければ削除でも元の値で競合を確かめる()
    {
        await SetUpAsync(1, 3);
        var s = await OpenAsync();
        await _fixture.ExecuteAsync("UPDATE DV_EDIT_SAVE SET NAME = N'ほかの人' WHERE ID = 1");
        RowChange DeleteWith(int id) => Delete(id) with { Original = new Dictionary<string, string?> { [s.N("NAME")] = s.Value(id, "NAME") } };

        var result = await SaveAsync(s, new([], [], [DeleteWith(1), DeleteWith(3)]));

        Assert.Equal(ChangeOutcome.Conflict, result.Steps[0].Outcome);
        Assert.Equal(["ほかの人"], result.Steps[0].Current!);
        Assert.Equal(2, (await NamesAsync()).Count);
    }

    [Fact]
    public async Task SQLServerでトリガーが別の行を変えても_変えた行の数を正しく数える()
    {
        Assert.SkipWhen(_fixture.Config.Provider != DatabaseProvider.SqlServer, "SQL Server だけの問題");
        await SetUpAsync(1, 3);
        // SET NOCOUNT ON のないトリガー。版の列を自動で進める
        await _fixture.ExecuteAsync("CREATE TRIGGER DV_EDIT_SAVE_T ON DV_EDIT_SAVE AFTER UPDATE AS UPDATE DV_EDIT_SAVE SET VER = VER + 1 WHERE ID IN (SELECT ID FROM inserted)");
        var s = await OpenAsync();

        AssertSaved(await SaveAsync(s, new([], [Update(s, 1, ("NAME", "トリガー"))], [Delete(3)])));
        Assert.Equal(new Dictionary<int, string?> { [1] = "トリガー" }, await NamesAsync());
    }

    [Fact]
    public async Task 確定の途中で時間切れになったら_結果不明とする()
    {
        Assert.SkipWhen(_fixture.Config.Provider != DatabaseProvider.PostgreSql, "確定を遅らせるトリガーは PostgreSQL で作る");
        await SetUpAsync(1);
        await _fixture.ExecuteAsync(
            "CREATE OR REPLACE FUNCTION DV_SLOW() RETURNS trigger LANGUAGE plpgsql AS $$BEGIN PERFORM pg_sleep(3); RETURN NULL; END$$",
            "CREATE CONSTRAINT TRIGGER DV_SLOW_T AFTER UPDATE ON DV_EDIT_SAVE DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION DV_SLOW()");
        var s = await OpenAsync();

        await Assert.ThrowsAsync<CommitUnknownException>(() => SaveAsync(s, new([], [Update(s, 1, ("NAME", "遅い確定"))], []), timeoutSeconds: 1));

        await Task.Delay(TimeSpan.FromSeconds(4), Ct);
        Assert.Equal("遅い確定", (await NamesAsync())[1]);
    }

    [Fact]
    public async Task 空白だけの固定長の文字も_相手が変えていなければ競合にしない()
    {
        await SetUpAsync(1);
        await _fixture.ExecuteAsync("UPDATE DV_EDIT_SAVE SET CODE = '     ' WHERE ID = 1");
        var s = await OpenAsync();

        AssertSaved(await SaveAsync(s, new([], [Update(s, 1, ("CODE", "B"))], [])));
    }

    [Fact]
    public async Task 行の制限がある人の千行の変更を_制限時間の中で保存する()
    {
        var ids = Enumerable.Range(1, 1_000).ToArray();
        await SetUpAsync();
        await _fixture.ExecuteAsync(ids.Select(x => Seed(x, "A")));
        var s = await OpenAsync(rowFilters: ["OWNER = 'A'"], limit: 1_000);
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var result = await SaveAsync(s, new([], [.. ids.Select(x => Update(s, x, ("NOTE", "千行")))], []), timeoutSeconds: 120);

        AssertSaved(result);
        TestContext.Current.SendDiagnosticMessage($"{_fixture.Config.Provider}: 行の制限付きで 1,000 行の変更 {watch.ElapsedMilliseconds}ms");
        Assert.SkipWhen(_fixture.TimingUnreliable is not null, _fixture.TimingUnreliable ?? "");
        // 画面の既定の制限時間（30 秒）に十分収まる
        Assert.InRange(watch.ElapsedMilliseconds, 0, 15_000);
    }
}
