using DataViewer.Core.Editing;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Tests;

public sealed class UpdatePlannerTests
{
    private static readonly TargetTable Orders = new(null, "ORDERS");

    private static readonly TableInfo OrdersInfo = new(["ORDER_NO", "CUSTOMER", "AMOUNT", "TOTAL", "SEQ", "NOTE"], ["ORDER_NO"], new HashSet<string> { "TOTAL" });

    private static ScreenColumn Column(string name) => new(name, name, ColumnType.Text);

    private static ScreenConfig Config(UpdateMode mode = UpdateMode.Auto, TargetTable? table = null, string[]? keys = null, params string[] columns)
        => new("受注", "/orders", "c", new(SourceMode.Sql, Sql: "SELECT * FROM ORDERS", KeyColumns: keys ?? ["ORDER_NO"]),
            [.. (columns.Length == 0 ? ["ORDER_NO", "CUSTOMER", "AMOUNT"] : columns).Select(Column)])
        {
            Edit = new(Enabled: true, Mode: mode, Table: table),
        };

    private static ScreenResultColumn Described(string name, string? table = "ORDERS", string? baseColumn = null, bool isAutoIncrement = false, bool isReadOnly = false, bool isLong = false)
        => new(name, "varchar", true, false, isLong, null, table, baseColumn ?? (table is null ? null : name), isAutoIncrement, isReadOnly);

    private static readonly ScreenResultColumn[] Simple = [Described("ORDER_NO"), Described("CUSTOMER"), Described("AMOUNT")];

    [Fact]
    public void 一つの表の列だけで主キーを含めば自動で更新できる()
    {
        Assert.Equal(Orders, UpdatePlanner.FindTarget(Config(), Simple));

        var plan = UpdatePlanner.Plan(Config(), Simple, OrdersInfo);

        Assert.True(plan.CanEdit, string.Join(" ", plan.Reasons));
        Assert.Equal(Orders, plan.Table);
        Assert.Equal(["AMOUNT", "CUSTOMER", "ORDER_NO"], plan.ColumnMap.Keys.Order());
        Assert.Equal(["ORDER_NO"], plan.ReadOnlyColumns);
    }

    [Fact]
    public void 別名の列は元の列名に対応付ける()
    {
        var plan = UpdatePlanner.Plan(Config(columns: ["ORDER_NO", "NAME"]), [Described("ORDER_NO"), Described("NAME", baseColumn: "CUSTOMER")], OrdersInfo);

        Assert.Equal("CUSTOMER", plan.ColumnMap["NAME"]);
    }

    [Fact]
    public void 二つの表の列が混ざれば理由を示して自動にしない()
    {
        ScreenResultColumn[] joined = [Described("ORDER_NO"), Described("CUSTOMER", table: "CUSTOMERS"), Described("AMOUNT")];

        Assert.Null(UpdatePlanner.FindTarget(Config(), joined));
        var plan = UpdatePlanner.Plan(Config(), joined, null);

        Assert.False(plan.CanEdit);
        var reason = Assert.Single(plan.Reasons);
        Assert.Contains("ORDERS", reason);
        Assert.Contains("CUSTOMERS", reason);
    }

    [Fact]
    public void 元の表が分かる列がなければ自動にしない()
    {
        var plan = UpdatePlanner.Plan(Config(), [Described("ORDER_NO", table: null), Described("CUSTOMER", table: null), Described("AMOUNT", table: null)], null);

        Assert.False(plan.CanEdit);
        Assert.Contains("更新先の表を指定してください", Assert.Single(plan.Reasons));
    }

    [Fact]
    public void 主キーの一部が結果になければ自動にしない()
    {
        var info = OrdersInfo with { PrimaryKey = ["ORDER_NO", "LINE_NO"] };

        var plan = UpdatePlanner.Plan(Config(), Simple, info);

        Assert.False(plan.CanEdit);
        Assert.Contains("LINE_NO", Assert.Single(plan.Reasons));
    }

    [Fact]
    public void 主キーのない表は自動にしない()
    {
        var plan = UpdatePlanner.Plan(Config(), Simple, OrdersInfo with { PrimaryKey = [] });

        Assert.False(plan.CanEdit);
        Assert.Contains("主キーがありません", Assert.Single(plan.Reasons));
    }

    [Fact]
    public void 行を一意にする列が主キーと違えば自動にしない()
    {
        var plan = UpdatePlanner.Plan(Config(keys: ["CUSTOMER"]), Simple, OrdersInfo);

        Assert.False(plan.CanEdit);
        Assert.Contains("ORDER_NO", Assert.Single(plan.Reasons));
    }

    [Fact]
    public void 計算列と自動採番とLOBとキーは編集できない列にする()
    {
        var config = Config(columns: ["ORDER_NO", "CUSTOMER", "TOTAL", "SEQ", "NOTE", "UPPER_NAME"]);
        ScreenResultColumn[] described =
        [
            Described("ORDER_NO"), Described("CUSTOMER"), Described("TOTAL"), Described("SEQ", isAutoIncrement: true),
            Described("NOTE", isLong: true), Described("UPPER_NAME", table: null),
        ];

        var plan = UpdatePlanner.Plan(config, described, OrdersInfo);

        Assert.True(plan.CanEdit, string.Join(" ", plan.Reasons));
        Assert.Equal(["NOTE", "ORDER_NO", "SEQ", "TOTAL"], plan.ReadOnlyColumns.Order());
        Assert.DoesNotContain("UPPER_NAME", plan.ColumnMap.Keys);
    }

    [Fact]
    public void 表を指定すれば同じ名前の列だけを対応付ける()
    {
        var config = Config(UpdateMode.Table, Orders, keys: ["order_no"], columns: ["order_no", "CUSTOMER", "LABEL"]);

        var plan = UpdatePlanner.Plan(config, [], OrdersInfo);

        Assert.True(plan.CanEdit, string.Join(" ", plan.Reasons));
        Assert.Equal(Orders, plan.Table);
        Assert.Equal("ORDER_NO", plan.ColumnMap["order_no"]);
        Assert.Equal("CUSTOMER", plan.ColumnMap["CUSTOMER"]);
        Assert.DoesNotContain("LABEL", plan.ColumnMap.Keys);
    }

    [Fact]
    public void 表を指定しても別の表から来た同じ名前の列は対応付けない()
    {
        // SELECT o.ORDER_NO, c.NOTE FROM ORDERS o JOIN CUSTOMERS c ... で、更新先を ORDERS にしたとき
        var config = Config(UpdateMode.Table, Orders, keys: ["ORDER_NO"], columns: ["ORDER_NO", "NOTE", "AMOUNT"]);
        ScreenResultColumn[] described = [Described("ORDER_NO"), Described("NOTE", table: "CUSTOMERS"), Described("AMOUNT", table: null)];

        var plan = UpdatePlanner.Plan(config, described, OrdersInfo);

        Assert.True(plan.CanEdit, string.Join(" ", plan.Reasons));
        Assert.DoesNotContain("NOTE", plan.ColumnMap.Keys);
        // 元の表が分からない列は、名前で対応付ける
        Assert.Equal("AMOUNT", plan.ColumnMap["AMOUNT"]);
    }

    [Fact]
    public void 結合した表のキーの列は更新先の表のキーとして対応付ける()
    {
        // SELECT c.ORDER_NO, x.NOTE FROM HEADERS c JOIN ORDERS x ON x.ORDER_NO = c.ORDER_NO で、更新先を ORDERS にしたとき
        var config = Config(UpdateMode.Table, Orders, keys: ["ORDER_NO"], columns: ["ORDER_NO", "NOTE"]);
        ScreenResultColumn[] described = [Described("ORDER_NO", table: "HEADERS"), Described("NOTE")];

        var plan = UpdatePlanner.Plan(config, described, OrdersInfo);

        Assert.True(plan.CanEdit, string.Join(" ", plan.Reasons));
        Assert.Equal("ORDER_NO", plan.ColumnMap["ORDER_NO"]);
    }

    [Fact]
    public void ビューから読んで元の表を指定したときは名前で対応付ける()
    {
        // 元の表としてビューの名前が返り、更新先の表がどの列の元にもないときは、見分けられないため外さない
        var config = Config(UpdateMode.Table, Orders, keys: ["ORDER_NO"], columns: ["ORDER_NO", "CUSTOMER"]);
        ScreenResultColumn[] described = [Described("ORDER_NO", table: "V_ORDERS"), Described("CUSTOMER", table: "V_ORDERS")];

        var plan = UpdatePlanner.Plan(config, described, OrdersInfo);

        Assert.True(plan.CanEdit, string.Join(" ", plan.Reasons));
        Assert.Equal(["CUSTOMER", "ORDER_NO"], plan.ColumnMap.Keys.Order());
    }

    [Fact]
    public void 指定した表が見つからなければ理由を示す()
    {
        var plan = UpdatePlanner.Plan(Config(UpdateMode.Table, Orders), [], null);

        Assert.False(plan.CanEdit);
        Assert.Contains("ORDERS", Assert.Single(plan.Reasons));
    }

    [Fact]
    public void SQLで更新するときは全列を対応付ける()
    {
        var plan = UpdatePlanner.Plan(Config(UpdateMode.Sql), [], null);

        Assert.True(plan.CanEdit);
        Assert.Null(plan.Table);
        Assert.Equal(["AMOUNT", "CUSTOMER", "ORDER_NO"], plan.ColumnMap.Keys.Order());
        Assert.Equal(["ORDER_NO"], plan.ReadOnlyColumns);
    }

    [Fact]
    public void 行を一意にする列がなければ編集できない()
    {
        var plan = UpdatePlanner.Plan(Config(keys: []), Simple, OrdersInfo);

        Assert.False(plan.CanEdit);
        Assert.Contains("行を一意にする列を選んでください。", plan.Reasons);
    }
}
