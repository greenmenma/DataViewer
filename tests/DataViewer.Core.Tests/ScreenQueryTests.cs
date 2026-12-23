using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Tests;

public sealed class ScreenQueryTests
{
    private static readonly DateOnly Today = new(2026, 12, 27);

    private static readonly ScreenColumn[] Columns =
    [
        new("ID", "番号", ColumnType.Number, "int"),
        new("NAME", "名前", ColumnType.Text, "varchar2"),
        new("DAY", "日", ColumnType.Date),
        new("ON", "有効", ColumnType.Boolean, "bit"),
    ];

    private static ScreenView View(
        DatabaseProvider provider = DatabaseProvider.Oracle, string sql = "SELECT * FROM T", string[]? rowFilters = null,
        IReadOnlyList<ScreenColumn>? columns = null, string[]? keys = null)
        => new("s1", new ScreenConfig("x", "/x", "c", new(SourceMode.Sql, Sql: sql, KeyColumns: keys!), columns ?? Columns),
            provider, columns ?? Columns, rowFilters ?? [], new Dictionary<string, object?> { ["userId"] = "U1", ["today"] = new DateTime(2026, 12, 27) });

    private static FilterCondition When(string column, FilterOperator op, params string[] values) => new(column, op, values);

    private static FilterGroup And(params FilterNode[] items) => new(FilterOp.And, items);

    private static FilterGroup Or(params FilterNode[] items) => new(FilterOp.Or, items);

    private static SqlStatement Count(ScreenView view, FilterNode? filter = null) => new ScreenQuery(view, filter ?? And(), Today).Count();

    private static string Flat(string sql) => string.Join(' ', sql.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public void 条件がなければ行の条件だけになる()
    {
        Assert.Equal("SELECT COUNT(*) FROM ( SELECT * FROM T ) q", Flat(Count(View()).Text));

        var statement = Count(View(rowFilters: ["OWNER = :USERID OR SHARED = 1", "AREA = 1"]));

        Assert.Equal("SELECT COUNT(*) FROM ( SELECT * FROM T ) q WHERE (OWNER = :userId OR SHARED = 1 ) AND (AREA = 1 )", Flat(statement.Text));
        Assert.Equal(new SqlValue("userId", ColumnType.Text, "U1", null), Assert.Single(statement.Parameters));
    }

    [Fact]
    public void 空のグループは無視する()
        => Assert.DoesNotContain("WHERE", Count(View(), And(Or(), And(And()))).Text);

    [Fact]
    public void 条件を入れ子のままつなぐ()
    {
        var statement = Count(View(), And(When("ID", FilterOperator.Gte, "10"), Or(When("NAME", FilterOperator.Contains, @"5%_\"), When("NAME", FilterOperator.IsNull)), Or()));

        Assert.EndsWith(@"WHERE (q.""ID"" >= :p0 AND (q.""NAME"" LIKE :p1 ESCAPE '\' OR q.""NAME"" IS NULL))", Flat(statement.Text));
        Assert.Equal(["10", @"%5\%\_\\%"], statement.Parameters.Select(x => x.Value));
    }

    [Fact]
    public void 目印の位置に条件を入れ_外側には入れない()
    {
        var columns = new[] { Columns[0] with { FilterExpression = "t.INNER_ID" } };
        var view = View(sql: "SELECT ID FROM T t WHERE {{filter}} GROUP BY ID", rowFilters: ["ID > 0"], columns: columns);

        Assert.Equal("SELECT COUNT(*) FROM ( SELECT ID FROM T t WHERE ((t.INNER_ID ) = :p0) GROUP BY ID ) q WHERE (ID > 0 )",
            Flat(Count(view, And(When("ID", FilterOperator.Eq, "1"))).Text));
        Assert.Contains("WHERE 1 = 1 GROUP BY", Flat(Count(view).Text));
    }

    [Fact]
    public void 末尾のコメントで外側の条件が消えない()
    {
        var text = Count(View(sql: "SELECT * FROM T -- 全件", rowFilters: ["A = 1 -- 範囲"]), And(When("ID", FilterOperator.Eq, "1"))).Text;

        foreach (var line in text.Split('\n').Where(x => x.Contains("--")))
        {
            Assert.DoesNotContain(")", line[line.IndexOf("--", StringComparison.Ordinal)..]);
        }
    }

    [Fact]
    public void 内側の列名の末尾のコメントで後ろの条件が消えない()
    {
        var columns = new[] { Columns[0] with { FilterExpression = "t.INNER_ID -- 番号" }, Columns[1] with { FilterExpression = "t.NAME" } };
        var view = View(sql: "SELECT ID, NAME FROM T t WHERE {{filter}}", columns: columns);

        var text = Count(view, And(When("ID", FilterOperator.Eq, "1"), When("NAME", FilterOperator.Eq, "a"))).Text;

        var line = text.Split('\n').Single(x => x.Contains("--"));
        Assert.DoesNotContain(":p", line[line.IndexOf("--", StringComparison.Ordinal)..]);
        Assert.Contains(":p1", text);
    }

    [Fact]
    public void 列の値の一覧は行の条件と渡した条件で絞る()
    {
        var view = View(rowFilters: ["AREA = 1"]);

        var statement = new ScreenQuery(view, And(When("NAME", FilterOperator.In, "a", "b")), Today).Values("NAME");

        Assert.Equal(@"SELECT DISTINCT q.""NAME"" FROM ( SELECT * FROM T ) q WHERE (AREA = 1 ) AND q.""NAME"" IN (:p0, :p1)", Flat(statement.Text));
    }

    [Fact]
    public void 元の表を調べるときは管理者のSQLを包まずに条件と行の制限を外す()
    {
        var view = View(sql: "SELECT ID FROM T t WHERE {{filter}} AND t.OWNER = :userId -- 末尾", rowFilters: ["ID > 0"]);
        var config = view.Config with { Source = view.Config.Source with { WithClause = "a AS (SELECT 1 X FROM DUAL)" } };

        var statement = new ScreenQuery(view with { Config = config }, And(When("ID", FilterOperator.Eq, "1")), Today).Describe();

        Assert.Equal("WITH a AS (SELECT 1 X FROM DUAL)\nSELECT ID FROM T t WHERE 1 = 1 AND t.OWNER = :userId -- 末尾\n", statement.Text);
        Assert.Equal("userId", Assert.Single(statement.Parameters).Name);
    }

    [Fact]
    public void 表の指定では表の全列を調べる()
    {
        var view = View();
        var config = view.Config with { Source = new(SourceMode.Table, "APP", "受注") };

        Assert.Equal("SELECT * FROM \"APP\".\"受注\"", new ScreenQuery(view with { Config = config }, And(), Today).Describe().Text);
    }

    [Theory]
    [InlineData(DatabaseProvider.Oracle, "q.\"a\"\"b]c\"")]
    [InlineData(DatabaseProvider.PostgreSql, "q.\"a\"\"b]c\"")]
    [InlineData(DatabaseProvider.SqlServer, "q.[a\"b]]c]")]
    public void 列名の引用符を無害にする(DatabaseProvider provider, string expected)
        => Assert.Contains(expected, Count(View(provider, columns: [new("a\"b]c", "x", ColumnType.Number)]), When("a\"b]c", FilterOperator.IsNull)).Text);

    [Fact]
    public void 表の指定ではそのまま参照する()
    {
        var view = View();
        var config = view.Config with { Source = new(SourceMode.Table, "APP", "受注 明細") };

        Assert.Equal("SELECT COUNT(*) FROM \"APP\".\"受注 明細\" q", Flat(Count(view with { Config = config }).Text));
    }

    [Fact]
    public void WITH句は先頭に置く()
    {
        var view = View();
        var config = view.Config with { Source = view.Config.Source with { WithClause = "a AS (SELECT :userId X FROM DUAL)" } };

        Assert.StartsWith("WITH a AS (SELECT :userId X FROM DUAL) SELECT COUNT(*)", Flat(Count(view with { Config = config }).Text));
    }

    [Theory]
    [InlineData(DatabaseProvider.SqlServer, "ORDER BY CASE WHEN q.[NAME] IS NULL THEN 1 ELSE 0 END, q.[NAME], q.[ID] DESC OFFSET @o ROWS FETCH NEXT @l ROWS ONLY")]
    [InlineData(DatabaseProvider.PostgreSql, "ORDER BY q.\"NAME\" NULLS LAST, q.\"ID\" DESC NULLS LAST LIMIT @l OFFSET @o")]
    public void 並び順とページ分けを付ける(DatabaseProvider provider, string expected)
    {
        var statement = new ScreenQuery(View(provider), And(), Today)
            .Rows(["DAY"], [new("NAME", SortDirection.Asc), new("ID", SortDirection.Desc)], 400, 201, null);

        Assert.EndsWith(expected, Flat(statement.Text));
        Assert.Equal([("o", "400"), ("l", "201")], statement.Parameters.Select(x => (x.Name, x.Value)));
    }

    [Fact]
    public void Oracleは11gでも動く形でページを分ける()
    {
        var query = new ScreenQuery(View(keys: ["ID"]), And(), Today);

        Assert.Equal(
            "SELECT \"DAY\", \"ID\" FROM (SELECT p.*, ROWNUM AS \"DV__N\" FROM ( SELECT q.\"DAY\", q.\"ID\" FROM ( SELECT * FROM T ) q "
                + "ORDER BY q.\"ID\" NULLS LAST ) p WHERE ROWNUM <= :o + :l) WHERE \"DV__N\" > :o ORDER BY \"DV__N\"",
            Flat(query.Rows(["DAY"], [], 400, 201, null).Text));
        Assert.Equal(
            "SELECT * FROM ( SELECT q.\"DAY\", q.\"ID\" FROM ( SELECT * FROM T ) q ORDER BY q.\"ID\" NULLS LAST ) WHERE ROWNUM <= :l",
            Flat(query.Rows(["DAY"], [], 0, 201, null).Text));
    }

    [Fact]
    public void 続きの条件は空の値を最後として扱う()
    {
        var query = new ScreenQuery(View(DatabaseProvider.PostgreSql, keys: ["ID"], rowFilters: ["A = 1 OR B = 1"]), And(), Today);
        IReadOnlyList<SortKey> sort = [new("NAME", SortDirection.Desc)];

        var after = Flat(query.Rows(["ID"], sort, 0, 10, new([new("い", "text"), new("5", "integer")])).Text);
        Assert.Contains("WHERE (A = 1 OR B = 1 ) AND ((q.\"NAME\" < @k0 OR q.\"NAME\" IS NULL) OR (q.\"NAME\" = @k0 AND (q.\"ID\" > @k1 OR q.\"ID\" IS NULL)))", after);

        var afterNull = query.Rows(["ID"], sort, 0, 10, new([new(null, "text"), new("5", "integer")]));
        Assert.Contains("WHERE (A = 1 OR B = 1 ) AND ((q.\"NAME\" IS NULL AND (q.\"ID\" > @k1 OR q.\"ID\" IS NULL)))", Flat(afterNull.Text));
        Assert.DoesNotContain(afterNull.Parameters, x => x.Name == "k0");
    }

    [Fact]
    public void 整数の合計はあふれないように直してから計算する()
    {
        var columns = new[] { Columns[0] with { Aggregate = Aggregate.Avg }, Columns[2] with { Aggregate = Aggregate.Max }, Columns[1] };

        Assert.StartsWith("SELECT AVG(CAST(q.[ID] AS decimal(38, 0))) AS [ID], MAX(q.[DAY]) AS [DAY] FROM",
            Flat(new ScreenQuery(View(DatabaseProvider.SqlServer, columns: columns), And(), Today).Totals(["ID", "DAY"]).Text));
    }

    [Theory]
    [InlineData("ID", FilterOperator.Contains, "1")]
    [InlineData("ID", FilterOperator.Eq, "abc")]
    [InlineData("ID", FilterOperator.Eq, "1e5")]
    [InlineData("ID", FilterOperator.Eq, "123456789012345678901234567890123456789")]
    [InlineData("ID", FilterOperator.Eq)]
    [InlineData("ID", FilterOperator.Eq, "1", "2")]
    [InlineData("ID", FilterOperator.Between, "2", "1")]
    [InlineData("ID", FilterOperator.Between, "1")]
    [InlineData("ID", FilterOperator.Today)]
    [InlineData("NAME", FilterOperator.Gt, "a")]
    [InlineData("NAME", FilterOperator.Eq, "")]
    [InlineData("DAY", FilterOperator.Eq, "2026-02-30")]
    [InlineData("DAY", FilterOperator.Eq, "2026/12/01")]
    [InlineData("DAY", FilterOperator.Eq, "0001-01-01")]
    [InlineData("DAY", FilterOperator.Between, "2026-12-02", "2026-12-01")]
    [InlineData("DAY", FilterOperator.LastDays, "0")]
    [InlineData("DAY", FilterOperator.LastDays, "3651")]
    [InlineData("ON", FilterOperator.In, "true")]
    [InlineData("ON", FilterOperator.Eq, "1")]
    [InlineData("なし", FilterOperator.Eq, "1")]
    public void 型に合わない比較と値を受け付けない(string column, FilterOperator op, params string[] values)
        => Assert.Single(FilterValidator.Validate(When(column, op, values), Columns));

    [Theory]
    [InlineData("ID", FilterOperator.Eq, "-12345678901234567890123456789012345.678")]
    [InlineData("ID", FilterOperator.Between, "9", "10")]
    [InlineData("DAY", FilterOperator.In, "2026-12-01", "2026-12-01T10:30")]
    [InlineData("ON", FilterOperator.Eq, "false")]
    [InlineData("NAME", FilterOperator.IsNull)]
    public void 正しい条件は受け付ける(string column, FilterOperator op, params string[] values)
        => Assert.Empty(FilterValidator.Validate(When(column, op, values), Columns));

    [Fact]
    public void 検索できない列は条件に使えない()
        => Assert.Single(FilterValidator.Validate(When("ID", FilterOperator.IsNull), [Columns[0] with { Filterable = false }]));

    [Fact]
    public void 値の合計が二千を超えると入力エラーになる()
    {
        var values = Enumerable.Range(0, 500).Select(x => $"{x}").ToArray();
        FilterNode Of(int count) => And([.. Enumerable.Repeat(When("NAME", FilterOperator.In, values), count)]);

        Assert.Empty(FilterValidator.Validate(Of(4), Columns));
        Assert.Single(FilterValidator.Validate(And(Of(4), When("NAME", FilterOperator.Eq, "x")), Columns));
    }

    [Fact]
    public void 固定長の列は末尾の空白を除いて比べる()
    {
        var columns = new[] { new ScreenColumn("C", "x", ColumnType.Text, "Char") };

        Assert.Contains("RTRIM(q.\"C\") LIKE", Count(View(columns: columns), When("C", FilterOperator.EndsWith, "1")).Text);
        var equal = Count(View(columns: columns), When("C", FilterOperator.Eq, "1"));
        Assert.Contains("q.\"C\" = :p0", equal.Text);
        Assert.Equal("Char", equal.Parameters[0].DbType);
    }

    [Fact]
    public void 文字でない型は文字に直して比べる()
    {
        var view = View(DatabaseProvider.PostgreSql, columns: [new("U", "x", ColumnType.Text, "uuid")]);

        Assert.Contains("CAST(q.\"U\" AS text) = @p0", Count(view, When("U", FilterOperator.Eq, "x")).Text);
        Assert.Contains("ORDER BY CAST(q.\"U\" AS text)", new ScreenQuery(view, And(), Today).Rows(["U"], [new("U", SortDirection.Asc)], 0, 1, null).Text);
    }

    [Fact]
    public void 合計と表示期間を1つの問い合わせで取る()
    {
        var columns = new[] { Columns[0] with { Aggregate = Aggregate.Sum }, Columns[1], Columns[2] };

        var text = Flat(new ScreenQuery(View(DatabaseProvider.SqlServer, columns: columns), And(), Today).Totals(["ID"], ["DAY"], ["DAY", "ID"]).Text);

        Assert.StartsWith("SELECT SUM(CAST(q.[ID] AS decimal(38, 0))) AS [ID], MIN(q.[DAY]) AS [__min0], MAX(q.[DAY]) AS [__max0], MAX(q.[ID]) AS [__max1] FROM", text);
    }

    [Fact]
    public void 表示期間は先頭の10文字で比べて最小と最大を選ぶ()
    {
        Assert.Equal(new GanttRange("2026-11-30", "2027-01-03"),
            GanttRange.From(["2026-12-01", null, "2026-11-30T23:59:59"], ["2027-01-03T08:00:00", "2026-12-28"]));
        Assert.Null(GanttRange.From([null], [null]));
        Assert.Equal(new GanttRange("2026-12-01", "2026-12-01"), GanttRange.From(["2026-12-01"], [null]));
    }

    [Theory]
    [InlineData(DatabaseProvider.SqlServer)]
    [InlineData(DatabaseProvider.Oracle)]
    [InlineData(DatabaseProvider.PostgreSql)]
    public void 全件はRowsと同じ条件と並び順で件数の上限を付けない(DatabaseProvider provider)
    {
        var view = View(provider, rowFilters: ["AREA = 1"], keys: ["ID"]);
        var query = new ScreenQuery(view, And(When("NAME", FilterOperator.Contains, "a")), Today);
        SortKey[] sort = [new("DAY", SortDirection.Desc)];

        var all = query.All(["NAME"], sort);
        var rows = query.Rows(["NAME"], sort, 0, 10, null);

        var text = Flat(all.Text);
        Assert.DoesNotContain("OFFSET", text);
        Assert.DoesNotContain("FETCH", text);
        Assert.DoesNotContain("ROWNUM", text);
        Assert.DoesNotContain("LIMIT", text);
        // キーを足した並び順で、条件と行の制限は Rows と同じ
        Assert.Matches(@"ORDER BY .*DAY.* DESC.*, .*ID", text);
        Assert.Contains("(AREA = 1 )", text);
        Assert.Equal(rows.Parameters.Where(x => x.Name is not (SqlSyntax.OffsetName or SqlSyntax.LimitName)), all.Parameters);
        // 並べ替えに使う列は取り出さない（出す列だけ）
        Assert.StartsWith("SELECT", text);
        Assert.DoesNotContain("DAY", text[..text.IndexOf("FROM", StringComparison.Ordinal)]);
    }
}
