using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Tests;

public sealed class ScreenPreviewTests
{
    private static ScreenConfig Config(string sql, params string[] keys)
        => new("x", "/x", "c", new(SourceMode.Sql, Sql: sql, KeyColumns: keys), []);

    private static ScreenPreview Analyze(
        ScreenConfig config, DatabaseProvider provider, ScreenResultColumn[] columns, string?[][]? rows = null, int milliseconds = 10)
        => ScreenPreview.Create(config, provider, new ScreenResult(columns, rows ?? []), "SELECT 1", TimeSpan.FromMilliseconds(milliseconds));

    private static ScreenResultColumn Column(string name, string type, bool isKey = false, bool isLong = false) => new(name, type, true, isKey, isLong);

    [Theory]
    [InlineData(DatabaseProvider.SqlServer, "nvarchar", ColumnType.Text, true, true)]
    [InlineData(DatabaseProvider.SqlServer, "decimal", ColumnType.Number, true, true)]
    [InlineData(DatabaseProvider.SqlServer, "datetime2", ColumnType.DateTime, true, true)]
    [InlineData(DatabaseProvider.SqlServer, "bit", ColumnType.Boolean, true, true)]
    [InlineData(DatabaseProvider.SqlServer, "ntext", ColumnType.Text, true, false)]
    [InlineData(DatabaseProvider.SqlServer, "timestamp", ColumnType.Text, false, false)]
    [InlineData(DatabaseProvider.Oracle, "Decimal", ColumnType.Number, true, true)]
    [InlineData(DatabaseProvider.Oracle, "Date", ColumnType.DateTime, true, true)]
    [InlineData(DatabaseProvider.Oracle, "TimeStamp", ColumnType.DateTime, true, true)]
    [InlineData(DatabaseProvider.Oracle, "NClob", ColumnType.Text, true, false)]
    [InlineData(DatabaseProvider.Oracle, "Blob", ColumnType.Text, false, false)]
    [InlineData(DatabaseProvider.PostgreSql, "text", ColumnType.Text, true, true)]
    [InlineData(DatabaseProvider.PostgreSql, "numeric(12,2)", ColumnType.Number, true, true)]
    [InlineData(DatabaseProvider.PostgreSql, "timestamp without time zone", ColumnType.DateTime, true, true)]
    [InlineData(DatabaseProvider.PostgreSql, "date", ColumnType.Date, true, true)]
    [InlineData(DatabaseProvider.PostgreSql, "jsonb", ColumnType.Text, true, false)]
    [InlineData(DatabaseProvider.PostgreSql, "integer[]", ColumnType.Text, true, false)]
    [InlineData(DatabaseProvider.PostgreSql, "bytea", ColumnType.Text, false, false)]
    public void DBの型から_扱い方を決める(DatabaseProvider provider, string dbType, ColumnType type, bool isSupported, bool canSearch)
    {
        var column = Analyze(Config("SELECT 1"), provider, [Column("A", dbType)]).Columns.Single();

        Assert.Equal((type, isSupported, canSearch, canSearch), (column.Type, column.IsSupported, column.Sortable, column.Filterable));
    }

    [Fact]
    public void 長さに上限のない文字は_表示だけにする()
        => Assert.False(Analyze(Config("SELECT 1"), DatabaseProvider.SqlServer, [Column("A", "nvarchar", isLong: true)]).Columns.Single().Sortable);

    [Fact]
    public void 主キーを候補に示し_行が抜けるおそれを警告する()
    {
        ScreenResultColumn[] columns = [Column("ID", "int", isKey: true), Column("NAME", "nvarchar")];
        string?[][] rows = [["1", "a"], ["2", "a"], ["3", null]];

        var none = Analyze(Config("SELECT 1"), DatabaseProvider.SqlServer, columns, rows);
        Assert.Equal(["ID"], none.SuggestedKeyColumns);
        Assert.Contains("行を一意にする列", none.Warnings.Single());

        Assert.Empty(Analyze(Config("SELECT 1", "ID"), DatabaseProvider.SqlServer, columns, rows).Warnings);
        Assert.Contains("重複", Analyze(Config("SELECT 1", "NAME"), DatabaseProvider.SqlServer, columns, rows[..2]).Warnings.Single());
        Assert.Contains("空", Analyze(Config("SELECT 1", "NAME"), DatabaseProvider.SqlServer, columns, rows[1..]).Warnings.Single());
        Assert.Contains("「OLD」", Analyze(Config("SELECT 1", "OLD"), DatabaseProvider.SqlServer, columns, rows).Warnings.Single());
    }

    [Fact]
    public void 主キーの値が重複していれば候補にしない()
        => Assert.Empty(Analyze(Config("SELECT 1"), DatabaseProvider.SqlServer, [Column("ID", "int", isKey: true)], [["1"], ["1"]]).SuggestedKeyColumns);

    [Theory]
    [InlineData("SELECT A FROM T ORDER BY A", true)]
    [InlineData("SELECT A FROM T order\n by A", true)]
    [InlineData("SELECT ROW_NUMBER() OVER (ORDER BY A) FROM T", false)]
    [InlineData("SELECT A FROM T -- ORDER BY A", false)]
    public void 外側の並べ替えだけを警告する(string sql, bool isWarned)
        => Assert.Equal(isWarned, Analyze(Config(sql, "ID"), DatabaseProvider.PostgreSql, [Column("ID", "integer")]).Warnings.Any(x => x.Contains("ORDER BY")));

    [Fact]
    public void 列名の重複と遅い問い合わせを警告する()
    {
        var preview = Analyze(Config("SELECT 1", "ID"), DatabaseProvider.PostgreSql, [Column("ID", "integer"), Column("ID", "integer")], milliseconds: 5_200);

        Assert.Contains(preview.Warnings, x => x.Contains("「ID」"));
        Assert.Contains(preview.Warnings, x => x.Contains("5.2 秒"));
    }
}
