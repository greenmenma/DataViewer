using DataViewer.Core.Editing;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Tests;

public sealed class ChangeCompilerTests
{
    private static readonly DateOnly Today = new(2026, 12, 27);

    private static readonly ScreenColumn[] Columns =
    [
        new("ID", "番号", ColumnType.Number, "int"),
        new("NAME", "名前", ColumnType.Text, "nvarchar"),
        new("AMOUNT", "金額", ColumnType.Number, "decimal"),
        new("CODE", "記号", ColumnType.Text, "char"),
        new("VER", "版", ColumnType.DateTime, "datetime2"),
    ];

    private static readonly UpdatePlan Plan = new(
        true, new("APP", "ORDERS"),
        new Dictionary<string, string> { ["ID"] = "ID", ["NAME"] = "CUSTOMER_NAME", ["AMOUNT"] = "AMOUNT", ["CODE"] = "CODE", ["VER"] = "VER" },
        ["ID"], [], ["VER"]);

    private static readonly RowKey Key = new([new("7", "int")], new("2026-12-01T10:00:00", "datetime2"));

    private static ScreenView View(DatabaseProvider provider = DatabaseProvider.Oracle, ScreenEdit? edit = null, string[]? rowFilters = null)
        => new("s1", new ScreenConfig("受注", "/orders", "c", new(SourceMode.Sql, Sql: "SELECT * FROM V_ORDERS", KeyColumns: ["ID"]), Columns)
        {
            Edit = edit ?? new(Enabled: true),
        }, provider, Columns, rowFilters ?? [], new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["userId"] = "U1" });

    private static ChangeCompiler Compiler(DatabaseProvider provider = DatabaseProvider.Oracle, ScreenEdit? edit = null, UpdatePlan? plan = null, string[]? rowFilters = null)
        => new(View(provider, edit, rowFilters), plan ?? Plan, Today);

    private static RowChange Change(Dictionary<string, string?> values, Dictionary<string, string?>? original = null)
        => new("r1", "key", values, original ?? []);

    private static string Flat(string sql) => string.Join(' ', sql.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Values(SqlStatement statement) => string.Join(", ", statement.Parameters.Select(x => $"{x.Name}={x.Value ?? "NULL"}:{x.DbType}"));

    [Theory]
    [InlineData(DatabaseProvider.Oracle, """UPDATE "APP"."ORDERS" SET "CUSTOMER_NAME" = :v0, "AMOUNT" = :v1 WHERE "ID" = :k0 AND "CUSTOMER_NAME" = :c0 AND "AMOUNT" IS NULL""")]
    [InlineData(DatabaseProvider.SqlServer, """UPDATE [APP].[ORDERS] SET [CUSTOMER_NAME] = @v0, [AMOUNT] = @v1 WHERE [ID] = @k0 AND [CUSTOMER_NAME] = @c0 AND [AMOUNT] IS NULL""")]
    [InlineData(DatabaseProvider.PostgreSql, """UPDATE "APP"."ORDERS" SET "CUSTOMER_NAME" = @v0, "AMOUNT" = @v1 WHERE "ID" = @k0 AND "CUSTOMER_NAME" = @c0 AND "AMOUNT" IS NULL""")]
    public void 変更は変えた列だけを更新しキーと元の値で絞る(DatabaseProvider provider, string expected)
    {
        var statement = Compiler(provider).Update(
            Change(new() { ["NAME"] = "佐藤", ["AMOUNT"] = "" }, new() { ["NAME"] = "鈴木", ["AMOUNT"] = null }), Key with { Version = null });

        Assert.Equal(expected, Flat(statement.Text));
        Assert.Equal("v0=佐藤:nvarchar, v1=NULL:decimal, k0=7:int, c0=鈴木:nvarchar", Values(statement));
    }

    [Fact]
    public void 版の列があれば元の値の代わりに使う()
    {
        var compiler = Compiler(edit: new(Enabled: true, VersionColumn: "VER"));

        var update = compiler.Update(Change(new() { ["NAME"] = "佐藤" }, new() { ["NAME"] = "鈴木" }), Key);
        var delete = compiler.Delete(Change([]), Key);
        var noVersion = compiler.Delete(Change([]), Key with { Version = new(null, "datetime2") });

        Assert.Equal("""UPDATE "APP"."ORDERS" SET "CUSTOMER_NAME" = :v0 WHERE "ID" = :k0 AND "VER" = :c0""", Flat(update.Text));
        Assert.Equal("v0=佐藤:nvarchar, k0=7:int, c0=2026-12-01T10:00:00:datetime2", Values(update));
        Assert.Equal("""DELETE FROM "APP"."ORDERS" WHERE "ID" = :k0 AND "VER" = :c0""", Flat(delete.Text));
        Assert.Equal("""DELETE FROM "APP"."ORDERS" WHERE "ID" = :k0 AND "VER" IS NULL""", Flat(noVersion.Text));
    }

    [Fact]
    public void 版の列がなければ削除はキーだけで絞る()
        => Assert.Equal("""DELETE FROM "APP"."ORDERS" WHERE "ID" = :k0""", Flat(Compiler().Delete(Change([]), Key).Text));

    [Fact]
    public void 元の値がNULLでも競合を正しく確かめる()
    {
        // Oracle には空文字がなく、空文字の元の値は NULL と同じ
        var oracle = Compiler().Update(Change(new() { ["NAME"] = "a" }, new() { ["NAME"] = "" }), Key);
        var server = Compiler(DatabaseProvider.SqlServer).Update(Change(new() { ["NAME"] = "a" }, new() { ["NAME"] = "" }), Key);

        Assert.EndsWith("\"CUSTOMER_NAME\" IS NULL", Flat(oracle.Text));
        Assert.EndsWith("[CUSTOMER_NAME] = @c0", Flat(server.Text));
        Assert.Equal("c0=:nvarchar", Values(server).Split(", ")[^1]);
    }

    [Fact]
    public void 固定長の列は末尾の空白を除いて比べる()
    {
        var statement = Compiler().Update(Change(new() { ["CODE"] = "B" }, new() { ["CODE"] = "A  " }), Key);

        // Oracle は空白だけの値の RTRIM が NULL になるため、空白 1 つとして比べる
        Assert.EndsWith("""NVL(RTRIM("CODE"), ' ') = NVL(RTRIM(:c0), ' ')""", Flat(statement.Text));
        // 固定長の型のパラメーターは、末尾が空白で埋まって比べられなくなる
        Assert.Equal("c0=A  :", Values(statement).Split(", ")[^1]);
    }

    [Fact]
    public void 追加は入力した列だけを入れる()
    {
        var statement = Compiler(DatabaseProvider.SqlServer).Insert(new("n1", null, new Dictionary<string, string?> { ["ID"] = "9", ["NAME"] = "" }, new Dictionary<string, string?>()));

        Assert.Equal("INSERT INTO [APP].[ORDERS] ([ID], [CUSTOMER_NAME]) VALUES (@v0, @v1)", Flat(statement.Text));
        Assert.Equal("v0=9:int, v1=NULL:nvarchar", Values(statement));
    }

    [Theory]
    [InlineData(DatabaseProvider.Oracle, "\"A\"\"B\".\"C]D\"")]
    [InlineData(DatabaseProvider.SqlServer, "[A\"B].[C]]D]")]
    public void 表の名前と列の名前の引用符を無害にする(DatabaseProvider provider, string expected)
    {
        var plan = Plan with { Table = new("A\"B", "C]D") };

        Assert.Contains(expected, Compiler(provider, plan: plan).Delete(Change([]), Key).Text);
    }

    [Fact]
    public void 今の値はキーで表から読み_行の制限は付けない()
    {
        var statement = Compiler(rowFilters: ["OWNER = :userId"]).ReadCurrent(Key, ["NAME", "AMOUNT"]);

        Assert.Equal("""SELECT "CUSTOMER_NAME", "AMOUNT" FROM "APP"."ORDERS" WHERE "ID" = :k0""", Flat(statement.Text));
    }

    [Fact]
    public void 見られる範囲にあるかは検索の定義と行の制限とキーで数える()
    {
        var compiler = Compiler(rowFilters: ["OWNER = :userId -- 末尾"]);

        var existing = compiler.IsVisible(Key);
        var inserted = compiler.IsVisible(new RowChange("n1", null, new Dictionary<string, string?> { ["ID"] = "9" }, new Dictionary<string, string?>()));

        Assert.Equal("""SELECT COUNT(*) FROM ( SELECT * FROM V_ORDERS ) q WHERE (OWNER = :userId -- 末尾 ) AND q."ID" = :k0""", Flat(existing.Text));
        Assert.Equal("userId=U1:, k0=7:int", Values(existing));
        Assert.Equal("userId=U1:, k0=9:int", Values(inserted));
    }

    [Fact]
    public void 更新用SQLには新しい値と元の値と利用者の情報を渡す()
    {
        var edit = new ScreenEdit(Enabled: true, Mode: UpdateMode.Sql, VersionColumn: "VER",
            UpdateSql: "UPDATE T SET NAME = :name, AMOUNT = :AMOUNT, BY_USER = :userId WHERE ID = :old_ID AND VER = :old_VER AND NAME = :old_NAME -- 末尾",
            InsertSql: "INSERT INTO T (ID, NAME) VALUES (:ID, :NAME)",
            DeleteSql: "DELETE FROM T WHERE ID = :old_ID");
        var compiler = Compiler(DatabaseProvider.SqlServer, edit, Plan with { Table = null });

        var update = compiler.Update(Change(new() { ["NAME"] = "佐藤" }, new() { ["NAME"] = "鈴木", ["AMOUNT"] = "5" }), Key);
        var insert = compiler.Insert(new("n1", null, new Dictionary<string, string?> { ["ID"] = "9" }, new Dictionary<string, string?>()));

        Assert.Equal("UPDATE T SET NAME = @p0, AMOUNT = @p1, BY_USER = @p2 WHERE ID = @p3 AND VER = @p4 AND NAME = @p5 -- 末尾\n", update.Text);
        Assert.Equal("p0=佐藤:nvarchar, p1=5:decimal, p2=U1:, p3=7:int, p4=2026-12-01T10:00:00:datetime2, p5=鈴木:nvarchar", Values(update));
        // 入力しなかった列は NULL
        Assert.Equal("p0=9:int, p1=NULL:nvarchar", Values(insert));
        Assert.Equal("DELETE FROM T WHERE ID = @p0\n", compiler.Delete(Change([]), Key).Text);
    }

    [Fact]
    public void 追加のSQLにも利用者の情報を渡す()
    {
        var edit = new ScreenEdit(Enabled: true, Mode: UpdateMode.Sql, UpdateSql: "UPDATE T SET NAME = :NAME WHERE ID = :old_ID",
            InsertSql: "INSERT INTO T (ID, BY_USER) VALUES (:ID, :userId)");

        var insert = Compiler(DatabaseProvider.SqlServer, edit, Plan with { Table = null })
            .Insert(new("n1", null, new Dictionary<string, string?> { ["ID"] = "9" }, new Dictionary<string, string?>()));

        Assert.Equal("p0=9:int, p1=U1:", Values(insert));
    }

    [Fact]
    public void 列と同じ名前の本人の情報があっても列の値を使う()
    {
        // 前から保存されている設定でも、本人の行を消さないようにする
        ScreenColumn[] columns = [new("USERID", "利用者", ColumnType.Text, "nvarchar"), new("NAME", "名前", ColumnType.Text, "nvarchar")];
        var edit = new ScreenEdit(Enabled: true, Mode: UpdateMode.Sql, UpdateSql: "UPDATE USERS SET NAME = :NAME WHERE USERID = :USERID",
            DeleteSql: "DELETE FROM USERS WHERE USERID = :USERID");
        var view = new ScreenView("s1", new ScreenConfig("利用者", "/users", "c", new(SourceMode.Sql, Sql: "SELECT * FROM USERS", KeyColumns: ["USERID"]), columns)
        {
            Edit = edit,
        }, DatabaseProvider.SqlServer, columns, [], new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["userId"] = "ME" });
        var compiler = new ChangeCompiler(view, Plan with { Table = null }, Today);
        var key = new RowKey([new("OTHER", "nvarchar")], null);

        Assert.Equal("p0=OTHER:nvarchar", Values(compiler.Delete(Change([]), key)));
        Assert.Equal("p0=新しい:nvarchar, p1=OTHER:nvarchar", Values(compiler.Update(Change(new() { ["NAME"] = "新しい" }), key)));
    }

    [Theory]
    [InlineData(DatabaseProvider.SqlServer, "p0=佐藤:nvarchar, p1=:char, p2=7:int, p3=:char")]
    [InlineData(DatabaseProvider.Oracle, "p0=佐藤:nvarchar, p1=NULL:char, p2=7:int, p3=NULL:char")]
    public void 更新用SQLでは変えていない列の空文字をそのまま渡す(DatabaseProvider provider, string expected)
    {
        var edit = new ScreenEdit(Enabled: true, Mode: UpdateMode.Sql,
            UpdateSql: "UPDATE T SET NAME = :NAME, CODE = :CODE WHERE ID = :old_ID AND CODE = :old_CODE");

        var update = Compiler(provider, edit, Plan with { Table = null })
            .Update(Change(new() { ["NAME"] = "佐藤" }, new() { ["NAME"] = "鈴木", ["CODE"] = "" }), Key with { Version = null });

        Assert.Equal(expected, Values(update));
    }

    [Theory]
    [InlineData("123\n")]
    [InlineData("1.5\n")]
    public void 数値の末尾の改行は数値と認めない(string value)
    {
        Assert.NotNull(EditValue.FormatError(ColumnType.Number, value));
    }
}
