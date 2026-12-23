using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Exporting;

/// <summary>
/// 最小の .xlsx（ブック、シート 1 枚、書式）を、ZIP に 1 行ずつ書く。
/// 行をメモリに持たないよう、共有文字列表は作らず、文字はセルに直接書く。
/// </summary>
public sealed class XlsxExportWriter : IExportWriter
{
    /// <summary>1 シートに書ける行数（見出しの 1 行を除く）。</summary>
    public const int MaxRows = 1_048_575;

    /// <summary>1 つのセルに入る文字数。</summary>
    private const int MaxCellText = 32_767;

    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>書式のない数値の列で、整数に使う表示形式（General だと 12 桁以上が指数表記になる）。</summary>
    private const string IntegerFormat = "0";

    /// <summary>書式のない小数の表示形式。General だと桁の多い値や小さい値が指数表記で見えるため。</summary>
    private const string DecimalFormat = "0.0##############";

    private readonly ZipArchive _zip;
    private readonly IReadOnlyList<ExportColumn> _columns;
    private readonly int _maxRows;
    private readonly string _sheetName;
    private readonly Dictionary<string, int> _styles = new(StringComparer.Ordinal);
    private readonly int[] _columnStyles;
    private Stream? _sheetStream;
    private XmlWriter? _sheet;

    /// <param name="maxRows">書ける行数。テストで上限を確かめるときだけ小さくする。</param>
    public XlsxExportWriter(Stream output, IReadOnlyList<ExportColumn> columns, string sheetName, int maxRows = MaxRows)
    {
        _zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        _columns = columns;
        _maxRows = maxRows;
        _sheetName = SheetNameOf(sheetName);
        // 表示形式は列の一覧から先に決まる（1 番は見出しの太字）
        _columnStyles = [.. columns.Select(x => x.Type is ColumnType.Number or ColumnType.Date or ColumnType.DateTime
            ? StyleOf(ExportValues.ExcelFormatOf(x.Type, x.Format))
            : 0)];
        if (columns.Any(x => x.Type == ColumnType.Number && string.IsNullOrEmpty(x.Format)))
        {
            StyleOf(IntegerFormat);
            StyleOf(DecimalFormat);
        }
    }

    public long RowCount { get; private set; }

    public async ValueTask WriteRowAsync(IReadOnlyList<string?> values, CancellationToken ct)
    {
        if (RowCount >= _maxRows)
        {
            throw new ExportLimitException(
                $"Excel の 1 シートに入る {MaxRows.ToString("N0", CultureInfo.InvariantCulture)} 行を超えています。CSV で出力するか、条件を絞ってください。");
        }

        var sheet = await StartAsync(ct);
        RowCount++;
        await sheet.WriteStartElementAsync(null, "row", Main);
        await sheet.WriteAttributeStringAsync(null, "r", null, Text(RowCount + 1));
        for (var i = 0; i < _columns.Count; i++)
        {
            if (values[i] is { } value)
            {
                await WriteCellAsync(sheet, i, RowCount + 1, _columns[i], value);
            }
        }

        await sheet.WriteEndElementAsync();
    }

    public async ValueTask CompleteAsync(CancellationToken ct)
    {
        var sheet = await StartAsync(ct);
        await sheet.WriteEndElementAsync(); // sheetData
        await sheet.WriteEndElementAsync(); // worksheet
        await sheet.WriteEndDocumentAsync();
        await sheet.FlushAsync();
        sheet.Dispose();
        await _sheetStream!.DisposeAsync();
        _sheet = null;

        await WritePartAsync("[Content_Types].xml", ContentTypes, ct);
        await WritePartAsync("_rels/.rels", RootRelationships, ct);
        await WritePartAsync("xl/workbook.xml", Workbook(), ct);
        await WritePartAsync("xl/_rels/workbook.xml.rels", WorkbookRelationships, ct);
        await WritePartAsync("xl/styles.xml", Styles(), ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_sheet is not null)
        {
            _sheet.Dispose();
            await _sheetStream!.DisposeAsync();
        }

        // 書き終えていなくても ZIP は閉じる（中身は足りないままなので、呼ぶ側が消す）
        _zip.Dispose();
    }

    private async ValueTask<XmlWriter> StartAsync(CancellationToken ct)
    {
        if (_sheet is not null)
        {
            return _sheet;
        }

        ct.ThrowIfCancellationRequested();
        _sheetStream = _zip.CreateEntry("xl/worksheets/sheet1.xml", CompressionLevel.Fastest).Open();
        var sheet = XmlWriter.Create(_sheetStream, new XmlWriterSettings { Async = true, Encoding = new UTF8Encoding(false) });
        _sheet = sheet;
        await sheet.WriteStartDocumentAsync(true);
        await sheet.WriteStartElementAsync(null, "worksheet", Main);
        await sheet.WriteAttributeStringAsync("xmlns", "r", null, Relationships);

        // 1 行目（見出し）を固定する
        await sheet.WriteStartElementAsync(null, "sheetViews", Main);
        await sheet.WriteStartElementAsync(null, "sheetView", Main);
        await sheet.WriteAttributeStringAsync(null, "workbookViewId", null, "0");
        await sheet.WriteStartElementAsync(null, "pane", Main);
        await sheet.WriteAttributeStringAsync(null, "ySplit", null, "1");
        await sheet.WriteAttributeStringAsync(null, "topLeftCell", null, "A2");
        await sheet.WriteAttributeStringAsync(null, "activePane", null, "bottomLeft");
        await sheet.WriteAttributeStringAsync(null, "state", null, "frozen");
        await sheet.WriteEndElementAsync();
        await sheet.WriteEndElementAsync();
        await sheet.WriteEndElementAsync();

        if (_columns.Count > 0)
        {
            await sheet.WriteStartElementAsync(null, "cols", Main);
            for (var i = 0; i < _columns.Count; i++)
            {
                await sheet.WriteStartElementAsync(null, "col", Main);
                await sheet.WriteAttributeStringAsync(null, "min", null, Text(i + 1));
                await sheet.WriteAttributeStringAsync(null, "max", null, Text(i + 1));
                await sheet.WriteAttributeStringAsync(null, "width", null, Number(Math.Round(Math.Max(_columns[i].Width, 7) / 7.0, 2)));
                await sheet.WriteAttributeStringAsync(null, "customWidth", null, "1");
                await sheet.WriteEndElementAsync();
            }

            await sheet.WriteEndElementAsync();
        }

        await sheet.WriteStartElementAsync(null, "sheetData", Main);
        await sheet.WriteStartElementAsync(null, "row", Main);
        await sheet.WriteAttributeStringAsync(null, "r", null, "1");
        for (var i = 0; i < _columns.Count; i++)
        {
            await WriteTextCellAsync(sheet, Reference(i, 1), _columns[i].Label, 1);
        }

        await sheet.WriteEndElementAsync();
        return sheet;
    }

    private async Task WriteCellAsync(XmlWriter sheet, int index, long row, ExportColumn column, string value)
    {
        var reference = Reference(index, row);
        if (column.Options?.TryGetValue(value, out var label) == true)
        {
            await WriteTextCellAsync(sheet, reference, label, 0);
            return;
        }

        switch (column.Type)
        {
            case ColumnType.Number when ExportValues.FitsExcelNumber(value):
                var style = !string.IsNullOrEmpty(column.Format) ? _columnStyles[index]
                    : value.Contains('.', StringComparison.Ordinal) || value.Contains('E', StringComparison.OrdinalIgnoreCase) ? _styles[DecimalFormat]
                    : _styles[IntegerFormat];
                await WriteNumberCellAsync(sheet, reference, value, style);
                break;
            case ColumnType.Date or ColumnType.DateTime when ExportValues.SerialOf(value) is { } serial:
                await WriteNumberCellAsync(sheet, reference, Number(serial), _columnStyles[index]);
                break;
            default:
                // 書けない数値（15 桁を超えるなど）と日付は、桁や値を失わないよう文字で書く
                await WriteTextCellAsync(sheet, reference, ExportValues.CsvTextOf(column, value, false), 0);
                break;
        }
    }

    private static async Task WriteNumberCellAsync(XmlWriter sheet, string reference, string value, int style)
    {
        await sheet.WriteStartElementAsync(null, "c", Main);
        await sheet.WriteAttributeStringAsync(null, "r", null, reference);
        if (style > 0)
        {
            await sheet.WriteAttributeStringAsync(null, "s", null, Text(style));
        }

        await sheet.WriteElementStringAsync(null, "v", Main, value);
        await sheet.WriteEndElementAsync();
    }

    /// <summary>文字のセル。数式としては書かない（= で始まっても文字のまま）。</summary>
    private static async Task WriteTextCellAsync(XmlWriter sheet, string reference, string text, int style)
    {
        await sheet.WriteStartElementAsync(null, "c", Main);
        await sheet.WriteAttributeStringAsync(null, "r", null, reference);
        if (style > 0)
        {
            await sheet.WriteAttributeStringAsync(null, "s", null, Text(style));
        }

        await sheet.WriteAttributeStringAsync(null, "t", null, "inlineStr");
        await sheet.WriteStartElementAsync(null, "is", Main);
        await sheet.WriteStartElementAsync(null, "t", Main);
        await sheet.WriteAttributeStringAsync("xml", "space", null, "preserve");
        await sheet.WriteStringAsync(CellText(text));
        await sheet.WriteEndElementAsync();
        await sheet.WriteEndElementAsync();
        await sheet.WriteEndElementAsync();
    }

    /// <summary>XML に書けない制御文字を除き、セルの上限で切る（サロゲートの途中では切らない）。</summary>
    private static string CellText(string text)
    {
        var cleaned = text;
        if (!IsValidXml(text))
        {
            var builder = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    builder.Append(c).Append(text[++i]);
                }
                else if (XmlConvert.IsXmlChar(c))
                {
                    builder.Append(c);
                }
            }

            cleaned = builder.ToString();
        }

        if (cleaned.Length <= MaxCellText)
        {
            return cleaned;
        }

        var length = char.IsHighSurrogate(cleaned[MaxCellText - 1]) ? MaxCellText - 1 : MaxCellText;
        return cleaned[..length];
    }

    private static bool IsValidXml(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
            }
            else if (!XmlConvert.IsXmlChar(c))
            {
                return false;
            }
        }

        return true;
    }

    /// <returns>cellXfs の番号（0 は標準、1 は見出し）。</returns>
    private int StyleOf(string format)
    {
        if (format == "General")
        {
            return 0;
        }

        if (!_styles.TryGetValue(format, out var index))
        {
            index = _styles.Count + 2;
            _styles[format] = index;
        }

        return index;
    }

    private async Task WritePartAsync(string name, string content, CancellationToken ct)
    {
        await using var stream = _zip.CreateEntry(name, CompressionLevel.Fastest).Open();
        await stream.WriteAsync(Encoding.UTF8.GetBytes(content), ct);
    }

    private string Workbook()
        => $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <workbook xmlns="{Main}" xmlns:r="{Relationships}"><sheets><sheet name="{Escape(_sheetName)}" sheetId="1" r:id="rId1"/></sheets></workbook>
            """;

    private string Styles()
    {
        var formats = _styles.OrderBy(x => x.Value).ToList();
        var builder = new StringBuilder();
        builder.Append(CultureInfo.InvariantCulture, $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><styleSheet xmlns="{Main}">""");
        if (formats.Count > 0)
        {
            builder.Append(CultureInfo.InvariantCulture, $"""<numFmts count="{formats.Count}">""");
            foreach (var (format, index) in formats)
            {
                builder.Append(CultureInfo.InvariantCulture, $"""<numFmt numFmtId="{162 + index}" formatCode="{Escape(format)}"/>""");
            }

            builder.Append("</numFmts>");
        }

        builder.Append("""<fonts count="2"><font><sz val="11"/><name val="Yu Gothic"/><family val="2"/><charset val="128"/></font>""")
            .Append("""<font><b/><sz val="11"/><name val="Yu Gothic"/><family val="2"/><charset val="128"/></font></fonts>""")
            .Append("""<fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills>""")
            .Append("""<borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>""")
            .Append("""<cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>""")
            .Append(CultureInfo.InvariantCulture, $"""<cellXfs count="{formats.Count + 2}">""")
            .Append("""<xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>""")
            .Append("""<xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/>""");
        foreach (var (_, index) in formats)
        {
            builder.Append(CultureInfo.InvariantCulture, $"""<xf numFmtId="{162 + index}" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>""");
        }

        return builder.Append("""</cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>""").ToString();
    }

    private const string ContentTypes = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>
        """;

    private const string RootRelationships = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>
        """;

    private const string WorkbookRelationships = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>
        """;

    /// <summary>シート名にする（31 文字まで、使えない文字は「_」）。</summary>
    private static string SheetNameOf(string name)
    {
        var cleaned = new string([.. name.Select(c => "[]:*?/\\".Contains(c, StringComparison.Ordinal) || char.IsControl(c) ? '_' : c)]).Trim('\'');
        if (cleaned.Length > 31)
        {
            // サロゲートペアの途中で切らない
            cleaned = cleaned[..(char.IsHighSurrogate(cleaned[30]) ? 30 : 31)];
        }

        return string.IsNullOrWhiteSpace(cleaned) ? "Sheet1" : cleaned;
    }

    private static string Reference(int index, long row)
    {
        var letters = "";
        for (var n = index + 1; n > 0; n = (n - 1) / 26)
        {
            letters = (char)('A' + ((n - 1) % 26)) + letters;
        }

        return letters + Text(row);
    }

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Escape(string text) => System.Security.SecurityElement.Escape(text);
}
