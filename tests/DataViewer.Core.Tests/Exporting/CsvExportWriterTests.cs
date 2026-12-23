using System.Text;
using DataViewer.Core.Exporting;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Tests.Exporting;

public sealed class CsvExportWriterTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly ExportColumn[] Columns =
    [
        new("CODE", "コード", ColumnType.Text, null, null),
        new("PRICE", "価格", ColumnType.Number, "#,##0", null),
    ];

    private static async Task<byte[]> WriteAsync(CsvEncoding encoding, bool guard, params string?[][] rows)
    {
        using var output = new MemoryStream();
        await using (var writer = ExportWriters.Create(ExportFormat.Csv, output, Columns, encoding, guard, "画面"))
        {
            foreach (var row in rows)
            {
                await writer.WriteRowAsync(row, Ct);
            }

            await writer.CompleteAsync(Ct);
            Assert.Equal(rows.Length, writer.RowCount);
        }

        return output.ToArray();
    }

    [Fact]
    public async Task RFC4180のとおりに書く()
    {
        var bytes = await WriteAsync(CsvEncoding.Utf8Bom, false,
            ["a,b", "1000"], ["a\"b", null], ["改行\r\nあり", "-1.5"], ["", "0"], [" 空白 ", "2"]);

        var text = Encoding.UTF8.GetString(bytes.AsSpan(3));
        Assert.Equal(
            "コード,価格\r\n\"a,b\",1000\r\n\"a\"\"b\",\r\n\"改行\r\nあり\",-1.5\r\n,0\r\n 空白 ,2\r\n",
            text);
    }

    [Fact]
    public async Task UTF8はBOMを付ける()
    {
        var bytes = await WriteAsync(CsvEncoding.Utf8Bom, false, ["x", "1"]);

        Assert.Equal([0xEF, 0xBB, 0xBF], bytes.Take(3));
    }

    [Fact]
    public async Task ShiftJISで書き表せない文字は疑問符にする()
    {
        var bytes = await WriteAsync(CsvEncoding.ShiftJis, false, ["髙橋①😀", "1"]);

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var text = Encoding.GetEncoding(932).GetString(bytes);
        Assert.Equal("コード,価格\r\n髙橋①?,1\r\n", text);
        Assert.NotEqual(0xEF, bytes[0]);
    }

    [Fact]
    public async Task 数式対策を選ぶと文字の値に引用符を付ける()
    {
        var bytes = await WriteAsync(CsvEncoding.Utf8Bom, true, ["=1+1", "-5"]);

        Assert.EndsWith("'=1+1,-5\r\n", Encoding.UTF8.GetString(bytes));
    }
}
