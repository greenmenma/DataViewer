using System.Text.Json;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Tests;

public sealed class ScreenValidatorTests
{
    private static readonly ScreenColumn Id = new("ID", "番号", ColumnType.Number);
    private static readonly ScreenColumn Name = new("NAME", "名前", ColumnType.Text);

    private static readonly ScreenConfig Screen = new(
        "受注", "/orders", "c1", new ScreenSource(SourceMode.Sql, Sql: "SELECT ID, NAME FROM T", KeyColumns: ["ID"]), [Id, Name]);

    private static readonly SaveConfig Connection = new(ConfigType.Connection, "c1",
        new ConnectionConfig("基幹", DatabaseProvider.Oracle, "db", null, "X", false, false, new("u", "p"), null), 0);

    private static SaveConfig Save(string id, ScreenConfig screen) => new(ConfigType.Screen, id, screen, 0);

    private static ConfigSnapshot Snapshot(params ConfigChange[] changes) => ConfigSnapshot.Empty.With([Connection, .. changes]);

    private static string[] FieldsOf(ScreenConfig screen)
        => [.. ScreenValidator.ValidateInput(screen, Snapshot()).Select(x => x.Field)];

    private static string[] ErrorsAfter(params ConfigChange[] changes)
    {
        var after = Snapshot(changes);
        IConfigValidator[] validators = [new ScreenValidator(), new MenuValidator(), new PermissionValidator()];
        return [.. validators.SelectMany(x => x.Validate(after)).Select(x => x.Field)];
    }

    private static SaveConfig Menu(MenuLinkType type, string target)
        => new(ConfigType.Menu, "m1", new MenuConfig(null, 0, "メニュー", "", "#2F7D5B", "#FFFFFF", "builtin:folder", type, target), 0);

    [Fact]
    public void 正しい定義は受け付ける()
    {
        Assert.Empty(FieldsOf(Screen));
        Assert.Empty(FieldsOf(Screen with { Source = new ScreenSource(SourceMode.Table, "APP", "受注 明細") }));
        Assert.Empty(ErrorsAfter(Save("s1", Screen), Menu(MenuLinkType.Screen, "s1")));
    }

    [Fact]
    public void メニューや検索画面と重なるURLは使えない()
    {
        Assert.Contains("path", ErrorsAfter(Save("s1", Screen), Save("s2", Screen with { Path = "/ORDERS" })));
        Assert.Contains("target", ErrorsAfter(Save("s1", Screen), Menu(MenuLinkType.Page, "/Orders")));
        Assert.Equal(["path"], FieldsOf(Screen with { Path = "/admin/x" }));
    }

    [Theory]
    [InlineData("1=1) OR (1=1")]
    [InlineData("(1=1")]
    [InlineData("1=1; DELETE FROM T")]
    [InlineData("1=1 /*")]
    [InlineData("ID IN (DELETE FROM T)")]
    [InlineData("OWNER = :other")]
    [InlineData("{{filter}}")]
    [InlineData("-- なし")]
    public void 行の条件の抜け道を受け付けない(string rowFilter)
        => Assert.Equal(["restrictions[0].rowFilterSql"],
            FieldsOf(Screen with { Restrictions = [new("g1", RowFilterSql: rowFilter)] }));

    [Theory]
    [InlineData("OWNER = :userId OR (KIND = ')' AND 1=1) -- 範囲")]
    [InlineData("")]
    public void 正しい行の条件は受け付ける(string rowFilter)
        => Assert.Empty(FieldsOf(Screen with { Restrictions = [new("g1", RowFilterSql: rowFilter)] }));

    [Fact]
    public void 目印を使うなら検索できる列すべてに内側の列名が要る()
    {
        var source = Screen.Source with { Sql = "SELECT ID, NAME FROM T t WHERE {{filter}}" };
        var id = Id with { FilterExpression = "t.ID" };

        Assert.Equal(["columns[1].filterExpression"], FieldsOf(Screen with { Source = source, Columns = [id, Name] }));
        Assert.Empty(FieldsOf(Screen with { Source = source, Columns = [id, Name with { Filterable = false }] }));
        Assert.Empty(FieldsOf(Screen with { Source = source, Columns = [id, Name with { FilterExpression = "UPPER(t.NAME)" }] }));
        // 目印がないのに指定しても効かない
        Assert.Equal(["columns[0].filterExpression"], FieldsOf(Screen with { Columns = [id, Name] }));
        Assert.Equal(["columns[1].filterExpression"],
            FieldsOf(Screen with { Source = source, Columns = [id, Name with { FilterExpression = "1) OR (1" }] }));
    }

    [Theory]
    [InlineData(ColumnType.Text, null, Aggregate.Sum, false)]
    [InlineData(ColumnType.Text, null, Aggregate.Min, false)]
    [InlineData(ColumnType.Text, null, Aggregate.Count, true)]
    [InlineData(ColumnType.Date, null, Aggregate.Avg, false)]
    [InlineData(ColumnType.Date, null, Aggregate.Max, true)]
    [InlineData(ColumnType.Boolean, null, Aggregate.Max, false)]
    [InlineData(ColumnType.Number, "#,##0.00", Aggregate.Sum, true)]
    [InlineData(ColumnType.Number, "0.0%", null, true)]
    [InlineData(ColumnType.Number, "0.00000000000", null, false)]
    [InlineData(ColumnType.Number, "yyyy", null, false)]
    [InlineData(ColumnType.DateTime, "yyyy年M月d日 HH:mm:ss", null, true)]
    [InlineData(ColumnType.Date, "MM-dd", null, true)]
    [InlineData(ColumnType.Date, "yy/MM", null, false)]
    [InlineData(ColumnType.Date, "/", null, false)]
    [InlineData(ColumnType.Text, "0", null, false)]
    public void 列の型に合わない集計と書式を受け付けない(ColumnType type, string? format, Aggregate? aggregate, bool isValid)
        => Assert.Equal(isValid,
            FieldsOf(Screen with { Columns = [Id, new("X", "値", type, Format: format, Aggregate: aggregate)] }).Length == 0);

    [Fact]
    public void 知らない列をキーや初期ソートや制限に使えない()
    {
        Assert.Equal(["source.keyColumns"], FieldsOf(Screen with { Source = Screen.Source with { KeyColumns = ["id"] } }));
        Assert.Equal(["initialSort"], FieldsOf(Screen with { InitialSort = [new("X", SortDirection.Asc)] }));
        Assert.Equal(["initialSort"], FieldsOf(Screen with { InitialSort = [new("ID", SortDirection.Asc), new("ID", SortDirection.Desc)] }));
        Assert.Equal(["initialSort"],
            FieldsOf(Screen with { Columns = [Id, Name with { Sortable = false }], InitialSort = [new("NAME", SortDirection.Asc)] }));
        Assert.Equal(["restrictions[0].hiddenColumns", "restrictions[1].readOnlyColumns"],
            FieldsOf(Screen with { Restrictions = [new("g1", HiddenColumns: ["X"]), new("g2", ReadOnlyColumns: ["X"])] }));
    }

    [Fact]
    public void 範囲と必須の項目を確かめる()
    {
        Assert.Equal(["name"], FieldsOf(Screen with { Name = "" }));
        Assert.Equal(["columns"], FieldsOf(Screen with { Columns = [], Source = Screen.Source with { KeyColumns = [] } }));
        Assert.Equal(["columns[1].name"], FieldsOf(Screen with { Columns = [Id, Id] }));
        Assert.Empty(FieldsOf(Screen with { Columns = [Id, Id with { Name = "id" }] }));
        Assert.Equal(["columns[0].width"], FieldsOf(Screen with { Columns = [Id with { Width = 39 }] }));
        Assert.Equal(["paging.pageSize"], FieldsOf(Screen with { Paging = new(PagingMode.Page, 501) }));
        Assert.Equal(["source.timeoutSeconds"], FieldsOf(Screen with { Source = Screen.Source with { TimeoutSeconds = 301 } }));
        Assert.Equal(["source.table"], FieldsOf(Screen with { Source = new ScreenSource(SourceMode.Table) }));
        Assert.Equal(["source.withClause"], FieldsOf(Screen with { Source = Screen.Source with { WithClause = "WITH a AS (SELECT 1 FROM DUAL)" } }));
        Assert.Empty(FieldsOf(Screen with { Source = Screen.Source with { WithClause = "a AS (SELECT 1 FROM DUAL)" } }));
        Assert.Equal(["source.sql"], FieldsOf(Screen with { Source = Screen.Source with { Sql = "SELECT 1 FROM DUAL) q, (SELECT 2 FROM DUAL" } }));
        Assert.Equal(["columns[0].options"],
            FieldsOf(Screen with { Columns = [Id with { Options = new([new("1", "一")], "SELECT 1, 2 FROM DUAL") }] }));
        Assert.Equal(["restrictions[1].groupId"],
            FieldsOf(Screen with { Restrictions = [new("g1", ["NAME"]), new("g1", ["ID"])] }));
    }

    [Fact]
    public void SQLServerでは定義のSQLをWITHで始められない()
    {
        var snapshot = ConfigSnapshot.Empty;
        var screen = Screen with { Source = Screen.Source with { Sql = "WITH a AS (SELECT 1 AS ID) SELECT ID FROM a" } };

        Assert.Equal("source.sql", Assert.Single(ScreenValidator.ValidateInput(screen, snapshot)).Field);
        Assert.Empty(ScreenValidator.ValidateInput(screen, Snapshot()));
    }

    [Fact]
    public void 使われている接続とグループと検索画面は削除できない()
    {
        var snapshot = Snapshot(
            Save("s1", Screen with { Restrictions = [new("g1", ["NAME"])] }), Menu(MenuLinkType.Screen, "s1"));

        Assert.Equal(["検索画面「受注」"], ConfigUsage.OfConnection(snapshot, "c1"));
        Assert.Equal(["検索画面「受注」の列と行の制限"], ConfigUsage.OfGroup(snapshot, "g1"));
        Assert.Equal(["メニュー「メニュー」"], ConfigUsage.OfScreen(snapshot, "s1"));
        Assert.Empty(ConfigUsage.OfScreen(snapshot, "s2"));
    }

    [Fact]
    public void ないものを参照する定義は保存できない()
    {
        Assert.Contains("connectionId", ErrorsAfter(Save("s1", Screen with { ConnectionId = "なし" })));
        Assert.Contains("restrictions[0].groupId", ErrorsAfter(Save("s1", Screen with { Restrictions = [new("なし", ["NAME"])] })));
        Assert.Contains("target", ErrorsAfter(Menu(MenuLinkType.Screen, "なし")));
        var permissions = new SaveConfig(ConfigType.Permissions, "Screen:s1", new PermissionsConfig([]), 0);
        Assert.Contains("resource", ErrorsAfter(permissions));
        Assert.Empty(ErrorsAfter(Save("s1", Screen), permissions));
    }

    [Fact]
    public void 目印は文字列とコメントの中では無視する()
    {
        var plain = SqlTemplate.Parse("SELECT '{{filter}}' FROM T -- {{filter}}", DatabaseProvider.Oracle);
        var marked = SqlTemplate.Parse("SELECT '{{filter}}' FROM T WHERE A = :userId AND {{filter}}", DatabaseProvider.Oracle);

        Assert.False(plain.HasFilterMarker);
        Assert.True(marked.HasFilterMarker);
        Assert.Equal("SELECT '{{filter}}' FROM T WHERE A = @userId AND (B = 1)", marked.Render(x => "@" + x, "(B = 1)"));
    }

    [Fact]
    public void 目印は検索画面以外のSQLでは使えない()
        => Assert.NotNull(SqlInput.Validate("SELECT 1 FROM DUAL WHERE {{filter}}", DatabaseProvider.Oracle, [], []));

    [Fact]
    public void 項目を省いた古い定義も読める()
    {
        const string json = """
            { "source": { "mode": "sql", "sql": "SELECT 1" }, "columns": [{ "name": "ID", "label": "番号", "type": "number" }, null] }
            """;

        var screen = JsonSerializer.Deserialize<ScreenConfig>(json, ConfigJson.Options)!;

        Assert.Equal(("", 30, PagingMode.Infinite, 1), (screen.Name, screen.Source.TimeoutSeconds, screen.Paging.Mode, screen.SchemaVersion));
        var column = Assert.Single(screen.Columns);
        Assert.Equal((120, true, true, true), (column.Width, column.Visible, column.Filterable, column.Sortable));
        Assert.Empty(screen.InitialSort);
        Assert.Empty(screen.Restrictions);
        Assert.Empty(screen.Source.KeyColumns);
        Assert.Equal(["name", "path"], FieldsOf(screen));
    }

    [Fact]
    public void 省略された編集の設定は編集しない設定として読める()
    {
        // 段階 3 で保存した定義
        const string json = """
            {"name":"受注","path":"/orders","connectionId":"c1","source":{"mode":"sql","sql":"SELECT 1 ID FROM DUAL","keyColumns":["ID"]},
             "columns":[{"name":"ID","label":"番号","type":"number"}]}
            """;

        var screen = JsonSerializer.Deserialize<ScreenConfig>(json, ConfigJson.Options)!;

        Assert.False(screen.Edit.Enabled);
        Assert.Equal(DataViewer.Core.Editing.UpdateMode.Auto, screen.Edit.Mode);
        Assert.True(screen.Columns[0].Editable);
        Assert.Null(screen.Columns[0].Validation);
    }

    [Fact]
    public void 編集の設定を読み書きできる()
    {
        var screen = Screen with
        {
            Edit = new(Enabled: true, AllowDelete: true, Mode: DataViewer.Core.Editing.UpdateMode.Table, Table: new("APP", "ORDERS"), VersionColumn: "NAME"),
            Columns = [Id, Name with { Editable = false, Validation = new(Required: true, MaxLength: 20) }],
        };

        var json = JsonSerializer.Serialize(screen, ConfigJson.Options);
        var read = JsonSerializer.Deserialize<ScreenConfig>(json, ConfigJson.Options)!;

        Assert.Contains("\"mode\":\"table\"", json);
        Assert.Equal(screen.Edit, read.Edit);
        Assert.Equal(screen.Columns[1].Validation, read.Columns[1].Validation);
        Assert.False(read.Columns[1].Editable);
    }

    [Fact]
    public void キーのない画面は編集を許可できない()
    {
        var screen = Screen with { Source = Screen.Source with { KeyColumns = [] }, Edit = new(Enabled: true) };

        Assert.Equal(["edit.enabled"], FieldsOf(screen));
    }

    [Fact]
    public void 編集の方式ごとに必要な項目を確かめる()
    {
        Assert.Equal(["edit.table"], FieldsOf(Screen with { Edit = new(Enabled: true, Mode: DataViewer.Core.Editing.UpdateMode.Table) }));
        Assert.Equal(
            ["edit.updateSql", "edit.insertSql", "edit.deleteSql"],
            FieldsOf(Screen with { Edit = new(Enabled: true, AllowInsert: true, AllowDelete: true, Mode: DataViewer.Core.Editing.UpdateMode.Sql) }));
        Assert.Equal(["edit.versionColumn"], FieldsOf(Screen with { Edit = new(Enabled: true, VersionColumn: "X") }));
        // 編集を許可しない間は、途中の設定を残せる
        Assert.Empty(FieldsOf(Screen with { Edit = new(Mode: DataViewer.Core.Editing.UpdateMode.Sql) }));
    }

    [Theory]
    [InlineData("UPDATE T SET NAME = :NAME WHERE ID = :old_ID AND OWNER = :userId", null)]
    [InlineData("update T set NAME = :name where ID = :OLD_ID", null)]
    [InlineData("DELETE FROM T WHERE ID = :old_ID", "変更の SQL は UPDATE で始めてください。")]
    [InlineData("UPDATE T SET NAME = :NAME WHERE ID = :old_ID; DELETE FROM T", "SQL は 1 文だけにしてください。")]
    [InlineData("UPDATE T SET NAME = :COST WHERE ID = :old_ID", "「:COST」は使えません。")]
    [InlineData("UPDATE T SET NAME = :NAME WHERE ID = :old_ID AND {{filter}}", "「{{filter}}」は、検索画面の SQL だけで使えます。")]
    [InlineData("UPDATE T SET NAME = (SELECT 1 FROM X) DELETE FROM T", "「DELETE」は使えません。1 文だけにしてください。")]
    [InlineData("UPDATE T SET NAME = :NAME; DROP TABLE T", "SQL は 1 文だけにしてください。")]
    [InlineData("UPDATE T SET NAME = :NAME WHERE ID IN (SELECT ID FROM U) AND EXEC = 1", "「EXEC」は使えません。列名の場合は引用符で囲んでください。")]
    public void 更新用SQLは一文だけの決まった種類で知っているパラメーターだけを使う(string sql, string? message)
    {
        var errors = ScreenValidator.ValidateInput(
            Screen with { Edit = new(Enabled: true, Mode: DataViewer.Core.Editing.UpdateMode.Sql, UpdateSql: sql) }, Snapshot()).ToList();

        if (message is null)
        {
            Assert.Empty(errors);
        }
        else
        {
            var error = Assert.Single(errors);
            Assert.Equal("edit.updateSql", error.Field);
            Assert.StartsWith(message, error.Message);
        }
    }

    [Theory]
    [InlineData("DELETE FROM USERS WHERE USERID = :USERID", "edit.deleteSql")]
    [InlineData("DELETE FROM USERS WHERE USERID = :old_USERID AND BY_USER = :userid", "edit.deleteSql")]
    [InlineData("DELETE FROM USERS WHERE USERID = :old_USERID", null)]
    public void 列の名前と本人の情報の名前が重なるパラメーターは更新用SQLで使えない(string sql, string? field)
    {
        var userId = new ScreenColumn("USERID", "利用者", ColumnType.Text);
        var screen = Screen with
        {
            Source = Screen.Source with { KeyColumns = ["USERID"] },
            Columns = [userId, Name],
            Edit = new(Enabled: true, AllowDelete: true, Mode: DataViewer.Core.Editing.UpdateMode.Sql,
                UpdateSql: "UPDATE USERS SET NAME = :NAME WHERE USERID = :old_USERID", DeleteSql: sql),
        };

        var errors = ScreenValidator.ValidateInput(screen, Snapshot()).ToList();

        if (field is null)
        {
            Assert.Empty(errors);
        }
        else
        {
            var error = Assert.Single(errors);
            Assert.Equal(field, error.Field);
            Assert.Contains("本人の情報", error.Message);
        }
    }

    [Fact]
    public void 入力の検査は列の型に合う値だけを受け付ける()
    {
        Assert.Empty(FieldsOf(Screen with { Columns = [Id with { Validation = new(Min: "-1.5", Max: "10") }, Name with { Validation = new(MaxLength: 10) }] }));
        Assert.Equal(["columns[0].validation"], FieldsOf(Screen with { Columns = [Id with { Validation = new(Min: "a") }, Name] }));
        Assert.Equal(["columns[0].validation"], FieldsOf(Screen with { Columns = [Id with { Validation = new(Min: "5", Max: "1") }, Name] }));
        Assert.Equal(["columns[1].validation"], FieldsOf(Screen with { Columns = [Id, Name with { Validation = new(Min: "a") }] }));
        Assert.Equal(["columns[1].validation"], FieldsOf(Screen with { Columns = [Id, Name with { Validation = new(MaxLength: 0) }] }));
    }
}
