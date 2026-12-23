using DataViewer.Core.Exporting;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Tests.Exporting;

public sealed class ExportValuesTests
{
    private static ExportColumn Column(ColumnType type, string? format = null, Dictionary<string, string>? options = null)
        => new("C", "列", type, format, options);

    [Theory]
    [InlineData("2026-12-23", 46379.0)]
    [InlineData("2026-12-23T00:00:00", 46379.0)]
    [InlineData("2028-02-29", 46812.0)]
    [InlineData("1900-03-01", 61.0)]
    [InlineData("2026-12-23T12:00:00", 46379.5)]
    [InlineData("2026-12-23T06:00:00.5000000", 46379.25 + 0.5 / 86400)]
    [InlineData("2026-12-23T12:00:00+09:00", 46379.5)]
    [InlineData("1900-02-28", null)]
    [InlineData("0001-01-01", null)]
    [InlineData("2026-02-30", null)]
    [InlineData("不明", null)]
    public void シリアル値に変える(string value, double? expected)
    {
        var actual = ExportValues.SerialOf(value);

        if (expected is null)
        {
            Assert.Null(actual);
        }
        else
        {
            Assert.Equal(expected.Value, actual!.Value, 9);
        }
    }

    [Theory]
    [InlineData("123456789012345", true)]
    [InlineData("1234567890123456", false)]
    [InlineData("12345678901234.5", true)]
    [InlineData("1234567890123.456", false)]
    [InlineData("100000000000000000000", true)]
    [InlineData("0.000000000000001", true)]
    [InlineData("-0.5", true)]
    [InlineData("0", true)]
    [InlineData("1E+20", false)]
    [InlineData("0001", false)]
    [InlineData("", false)]
    [InlineData("1,000", false)]
    public void Excelの数値として書けるか(string value, bool expected)
        => Assert.Equal(expected, ExportValues.FitsExcelNumber(value));

    [Theory]
    [InlineData(ColumnType.DateTime, "yyyy/MM/dd HH:mm", "yyyy/mm/dd hh:mm")]
    [InlineData(ColumnType.DateTime, "yyyy/M/d HH:mm:ss", "yyyy/m/d hh:mm:ss")]
    [InlineData(ColumnType.DateTime, null, "yyyy/mm/dd hh:mm")]
    [InlineData(ColumnType.Date, null, "yyyy/mm/dd")]
    [InlineData(ColumnType.Date, "yyyy年M月d日", "yyyy\"年\"m\"月\"d\"日\"")]
    [InlineData(ColumnType.Number, "#,##0.00", "#,##0.00")]
    [InlineData(ColumnType.Number, "0.0%", "0.0%")]
    [InlineData(ColumnType.Number, null, "General")]
    public void 画面の書式をExcelの表示形式にする(ColumnType type, string? format, string expected)
        => Assert.Equal(expected, ExportValues.ExcelFormatOf(type, format));

    [Theory]
    [InlineData(ColumnType.Date, "2026-12-01", "2026/12/01")]
    [InlineData(ColumnType.Date, "2026-12-01T00:00:00", "2026/12/01")]
    [InlineData(ColumnType.DateTime, "2026-12-01T10:30:05.1230000", "2026/12/01 10:30:05")]
    [InlineData(ColumnType.DateTime, "2026-12-01T10:30:00+09:00", "2026/12/01 10:30:00")]
    [InlineData(ColumnType.Boolean, "true", "はい")]
    [InlineData(ColumnType.Boolean, "false", "いいえ")]
    [InlineData(ColumnType.Number, "1234567.890", "1234567.890")]
    [InlineData(ColumnType.Text, " 前後の空白 ", " 前後の空白 ")]
    [InlineData(ColumnType.Date, "読めない", "読めない")]
    public void CSVの文字にする(ColumnType type, string value, string expected)
        => Assert.Equal(expected, ExportValues.CsvTextOf(Column(type), value, false));

    [Fact]
    public void 選択肢の列は表示名にし_ない値はそのまま()
    {
        var column = Column(ColumnType.Text, options: new() { ["1"] = "未出荷" });

        Assert.Equal("未出荷", ExportValues.CsvTextOf(column, "1", false));
        Assert.Equal("9", ExportValues.CsvTextOf(column, "9", false));
        Assert.Equal("", ExportValues.CsvTextOf(column, null, false));
    }

    [Fact]
    public void 数式対策は文字の値だけに効く()
    {
        Assert.Equal("'=SUM(A1)", ExportValues.CsvTextOf(Column(ColumnType.Text), "=SUM(A1)", true));
        Assert.Equal("'+1", ExportValues.CsvTextOf(Column(ColumnType.Text), "+1", true));
        Assert.Equal("'-1", ExportValues.CsvTextOf(Column(ColumnType.Text), "-1", true));
        Assert.Equal("'@x", ExportValues.CsvTextOf(Column(ColumnType.Text), "@x", true));
        Assert.Equal("'=危険", ExportValues.CsvTextOf(Column(ColumnType.Number, options: new() { ["1"] = "=危険" }), "1", true));
        Assert.Equal("-5", ExportValues.CsvTextOf(Column(ColumnType.Number), "-5", true));
        Assert.Equal("=SUM(A1)", ExportValues.CsvTextOf(Column(ColumnType.Text), "=SUM(A1)", false));
    }

    [Fact]
    public void 数式対策は文字の型以外で読めない値と先頭のタブと復帰にも効く()
    {
        Assert.Equal("'\t=1", ExportValues.CsvTextOf(Column(ColumnType.Text), "\t=1", true));
        Assert.Equal("'\r=1", ExportValues.CsvTextOf(Column(ColumnType.Text), "\r=1", true));
        // 画面の型が数値でも、DB の値が数値として読めなければ対策する。数値の負の数は対象外のまま
        Assert.Equal("'=1+2", ExportValues.CsvTextOf(Column(ColumnType.Number), "=1+2", true));
        Assert.Equal("-5.5", ExportValues.CsvTextOf(Column(ColumnType.Number), "-5.5", true));
        Assert.Equal("'=x", ExportValues.CsvTextOf(Column(ColumnType.Date), "=x", true));
        Assert.Equal("'=x", ExportValues.CsvTextOf(Column(ColumnType.DateTime), "=x", true));
        Assert.Equal("'=x", ExportValues.CsvTextOf(Column(ColumnType.Boolean), "=x", true));
        Assert.Equal("=x", ExportValues.CsvTextOf(Column(ColumnType.Boolean), "=x", false));
    }
}
