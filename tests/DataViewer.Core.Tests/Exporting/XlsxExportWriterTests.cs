using DataViewer.Core.Exporting;
using DataViewer.Core.Screens;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;

namespace DataViewer.Core.Tests.Exporting;

public sealed class XlsxExportWriterTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly ExportColumn[] Columns =
    [
        new("T", "文字", ColumnType.Text, null, null, 140),
        new("N", "数値", ColumnType.Number, "#,##0.00", null),
        new("I", "整数", ColumnType.Number, null, null),
        new("D", "日付", ColumnType.Date, null, null),
        new("TS", "日時", ColumnType.DateTime, "yyyy/MM/dd HH:mm:ss", null),
        new("B", "真偽", ColumnType.Boolean, null, null),
        new("S", "状態", ColumnType.Text, null, new Dictionary<string, string> { ["1"] = "未出荷" }),
    ];

    private static async Task<MemoryStream> WriteAsync(IReadOnlyList<ExportColumn> columns, int maxRows, params string?[][] rows)
    {
        var output = new MemoryStream();
        await using (var writer = new XlsxExportWriter(output, columns, "受注[一覧]:2026/12", maxRows))
        {
            foreach (var row in rows)
            {
                await writer.WriteRowAsync(row, Ct);
            }

            await writer.CompleteAsync(Ct);
        }

        output.Position = 0;
        return output;
    }

    private static Task<MemoryStream> WriteAsync(params string?[][] rows) => WriteAsync(Columns, XlsxExportWriter.MaxRows, rows);

    private static readonly string?[] Sample =
        ["=SUM(A1)", "1234.5", "1234567890123456789", "2026-12-23", "2026-12-23T12:00:00", "true", "1"];

    [Fact]
    public async Task 書いたファイルはOpenXmlの検査を通る()
    {
        using var stream = await WriteAsync(Sample, [null, null, null, null, null, null, null], ["a\u0001b", "-0.5", "0", "1899-12-31", "読めない", "false", "9"]);
        using var document = SpreadsheetDocument.Open(stream, false);

        var errors = new OpenXmlValidator().Validate(document, Ct).Select(x => $"{x.Path?.XPath}: {x.Description}").ToList();

        Assert.Empty(errors);
        Assert.Equal("受注_一覧__2026_12", document.WorkbookPart!.Workbook!.Sheets!.Elements<Sheet>().Single().Name!.Value);
    }

    [Fact]
    public async Task 型ごとに値を書く()
    {
        using var stream = await WriteAsync(
            Sample, ["a\u0001b", "-0.5", "0", "1899-12-31", "読めない", "false", "9"], [null, null, null, null, null, null, null]);
        using var document = SpreadsheetDocument.Open(stream, false);
        var part = document.WorkbookPart!;
        var rows = part.WorksheetParts.Single().Worksheet!.GetFirstChild<SheetData>()!.Elements<Row>().ToList();
        var formats = part.WorkbookStylesPart!.Stylesheet!;

        string? FormatOf(Cell cell)
        {
            var xf = formats.CellFormats!.Elements<CellFormat>().ElementAt((int)(cell.StyleIndex?.Value ?? 0));
            var id = xf.NumberFormatId?.Value ?? 0;
            return id == 0 ? "General" : formats.NumberingFormats?.Elements<NumberingFormat>().Single(x => x.NumberFormatId! == id).FormatCode!.Value;
        }

        Assert.Equal(["文字", "数値", "整数", "日付", "日時", "真偽", "状態"], rows[0].Elements<Cell>().Select(x => x.InnerText));
        var cells = rows[1].Elements<Cell>().ToList();
        // = で始まる文字は数式にしない
        Assert.Equal(CellValues.InlineString, cells[0].DataType!.Value);
        Assert.Null(cells[0].CellFormula);
        Assert.Equal("=SUM(A1)", cells[0].InnerText);
        Assert.Equal(("1234.5", "#,##0.00"), (cells[1].CellValue!.Text, FormatOf(cells[1])));
        // 15 桁を超える数値は文字で書き、桁を失わない
        Assert.Equal((CellValues.InlineString, "1234567890123456789"), (cells[2].DataType!.Value, cells[2].InnerText));
        Assert.Equal(("46379", "yyyy/mm/dd"), (cells[3].CellValue!.Text, FormatOf(cells[3])));
        Assert.Equal(("46379.5", "yyyy/mm/dd hh:mm:ss"), (cells[4].CellValue!.Text, FormatOf(cells[4])));
        Assert.Equal("はい", cells[5].InnerText);
        Assert.Equal("未出荷", cells[6].InnerText);

        var next = rows[2].Elements<Cell>().ToList();
        // 制御文字は XML に書けないため除く
        Assert.Equal("ab", next[0].InnerText);
        Assert.Equal("-0.5", next[1].CellValue!.Text);
        // 書式のない整数は、指数表記にならない表示形式にする
        Assert.Equal(("0", "0"), (next[2].CellValue!.Text, FormatOf(next[2])));
        Assert.Equal((CellValues.InlineString, "1899/12/31"), (next[3].DataType!.Value, next[3].InnerText));
        Assert.Equal("読めない", next[4].InnerText);
        Assert.Equal("いいえ", next[5].InnerText);
        Assert.Equal("9", next[6].InnerText);

        // 値がない行はセルを書かない
        Assert.DoesNotContain(rows[3].Elements<Cell>(), x => x.InnerText.Length > 0);
    }

    [Fact]
    public async Task 書式のない小数は指数表記にならない表示形式にする()
    {
        using var stream = await WriteAsync(
            ["", "1", "12345678901.5", "", "", "", ""], ["", "1", "0.000001", "", "", "", ""]);
        using var document = SpreadsheetDocument.Open(stream, false);
        var part = document.WorkbookPart!;
        var rows = part.WorksheetParts.Single().Worksheet!.GetFirstChild<SheetData>()!.Elements<Row>().ToList();
        var formats = part.WorkbookStylesPart!.Stylesheet!;
        string? FormatOf(Cell cell)
        {
            var xf = formats.CellFormats!.Elements<CellFormat>().ElementAt((int)(cell.StyleIndex?.Value ?? 0));
            var id = xf.NumberFormatId?.Value ?? 0;
            return id == 0 ? "General" : formats.NumberingFormats?.Elements<NumberingFormat>().Single(x => x.NumberFormatId! == id).FormatCode!.Value;
        }

        foreach (var row in rows.Skip(1))
        {
            var cell = row.Elements<Cell>().Single(x => x.CellReference!.Value!.StartsWith('C'));
            Assert.Equal("0.0##############", FormatOf(cell));
        }
    }

    [Fact]
    public async Task シート名を31文字で切るとき文字の途中で切らない()
    {
        var output = new MemoryStream();
        await using (var writer = new XlsxExportWriter(output, Columns, new string('あ', 30) + "😀", XlsxExportWriter.MaxRows))
        {
            await writer.CompleteAsync(Ct);
        }

        output.Position = 0;
        using var document = SpreadsheetDocument.Open(output, false);
        Assert.Equal(new string('あ', 30), document.WorkbookPart!.Workbook!.Sheets!.Elements<Sheet>().Single().Name!.Value);
    }

    [Fact]
    public async Task 長すぎる文字はセルの上限で切る()
    {
        using var stream = await WriteAsync([new string('あ', 40_000), null, null, null, null, null, null]);
        using var document = SpreadsheetDocument.Open(stream, false);

        var cell = document.WorkbookPart!.WorksheetParts.Single().Worksheet!.Descendants<Row>().ElementAt(1).Elements<Cell>().First();
        Assert.Equal(32_767, cell.InnerText.Length);
    }

    [Fact]
    public async Task 見出しを太字にして1行目を固定する()
    {
        using var stream = await WriteAsync(Sample);
        using var document = SpreadsheetDocument.Open(stream, false);
        var part = document.WorkbookPart!;
        var sheet = part.WorksheetParts.Single().Worksheet!;

        var pane = sheet.Descendants<Pane>().Single();
        Assert.Equal((1d, PaneStateValues.Frozen, "A2"), (pane.VerticalSplit!.Value, pane.State!.Value, pane.TopLeftCell!.Value));
        var header = sheet.Descendants<Row>().First().Elements<Cell>().First();
        var xf = part.WorkbookStylesPart!.Stylesheet!.CellFormats!.Elements<CellFormat>().ElementAt((int)header.StyleIndex!.Value);
        var font = part.WorkbookStylesPart!.Stylesheet!.Fonts!.Elements<Font>().ElementAt((int)xf.FontId!.Value);
        Assert.NotNull(font.Bold);
        // 列の幅は画面の幅（px）÷ 7
        Assert.Equal(20d, sheet.Descendants<Column>().First().Width!.Value);
    }

    [Fact]
    public async Task 上限を超えたら例外にする()
    {
        var output = new MemoryStream();
        await using var writer = new XlsxExportWriter(output, Columns, "s", maxRows: 2);
        await writer.WriteRowAsync(Sample, Ct);
        await writer.WriteRowAsync(Sample, Ct);

        var error = await Assert.ThrowsAsync<ExportLimitException>(() => writer.WriteRowAsync(Sample, Ct).AsTask());

        Assert.Equal("Excel の 1 シートに入る 1,048,575 行を超えています。CSV で出力するか、条件を絞ってください。", error.Message);
    }

    [Theory]
    [InlineData(ExportFormat.Xlsx)]
    [InlineData(ExportFormat.Csv)]
    public async Task 十万行三十列を書いてもメモリが増え続けない(ExportFormat format)
    {
        ExportColumn[] columns = [.. Enumerable.Range(0, 30).Select(i => new ExportColumn(
            $"C{i}", $"列{i}", (i % 3) switch { 0 => ColumnType.Text, 1 => ColumnType.Number, _ => ColumnType.DateTime }, null, null))];
        await using var output = new CountingStream();
        await using var writer = ExportWriters.Create(format, output, columns, CsvEncoding.Utf8Bom, false, "s");
        var start = GC.GetTotalMemory(true);
        var growth = 0L;

        for (var i = 0; i < 100_000; i++)
        {
            string?[] row = [.. Enumerable.Range(0, 30).Select(c => (c % 3) switch
            {
                0 => $"品名{i}-{c}の説明の文字",
                1 => (i * 31 + c).ToString(System.Globalization.CultureInfo.InvariantCulture),
                _ => "2026-12-23T10:30:00",
            })];
            await writer.WriteRowAsync(row, Ct);
            if (i == 90_000)
            {
                growth = GC.GetTotalMemory(true) - start;
            }
        }

        await writer.CompleteAsync(Ct);
        Assert.InRange(growth, long.MinValue, 32L * 1024 * 1024);
        Assert.True(output.Length > 1_000_000);
    }

    /// <summary>書いたバイト数だけを数える。</summary>
    private sealed class CountingStream : Stream
    {
        private long _length;

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => _length;

        public override long Position { get => _length; set => throw new NotSupportedException(); }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => _length += count;

        public override void Write(ReadOnlySpan<byte> buffer) => _length += buffer.Length;

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            _length += buffer.Length;
            return ValueTask.CompletedTask;
        }
    }
}
