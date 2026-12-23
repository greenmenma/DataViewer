using DataViewer.Core.Screens;

namespace DataViewer.Core.Exporting;

/// <summary>出力する列。</summary>
/// <param name="Label">見出しに書く表示名。</param>
/// <param name="Format">画面の書式（yyyy/MM/dd、#,##0 など）。</param>
/// <param name="Options">選択肢の値から表示名。なければ null。</param>
/// <param name="Width">画面の列の幅（px）。Excel の列の幅に使う。</param>
public sealed record ExportColumn(
    string Name, string Label, ColumnType Type, string? Format, IReadOnlyDictionary<string, string>? Options, int Width = 100);

public enum ExportFormat
{
    Xlsx,
    Csv,
}

public enum CsvEncoding
{
    /// <summary>UTF-8（BOM 付き）。</summary>
    Utf8Bom,

    /// <summary>Shift_JIS（Windows の日本語、コードページ 932）。</summary>
    ShiftJis,
}

/// <summary>出力の形式の上限を超えた。文言は利用者にそのまま見せる。</summary>
public sealed class ExportLimitException(string message) : Exception(message);

/// <summary>出力するファイルを 1 行ずつ書く。</summary>
public interface IExportWriter : IAsyncDisposable
{
    /// <param name="values">列と同じ順の値（DB から読んだままの文字）。</param>
    /// <exception cref="ExportLimitException">Excel の 1 シートの上限（1,048,575 行）を超えた。</exception>
    ValueTask WriteRowAsync(IReadOnlyList<string?> values, CancellationToken ct);

    /// <summary>書き終える。呼ばずに破棄したら、書きかけのまま閉じる（呼ぶ側がファイルを消す）。</summary>
    ValueTask CompleteAsync(CancellationToken ct);

    /// <summary>書いた行数（見出しを除く）。</summary>
    long RowCount { get; }
}

public static class ExportWriters
{
    /// <param name="sheetName">Excel のシート名にする画面名。</param>
    public static IExportWriter Create(
        ExportFormat format, Stream output, IReadOnlyList<ExportColumn> columns, CsvEncoding encoding, bool csvFormulaGuard, string sheetName)
        => format switch
        {
            ExportFormat.Xlsx => new XlsxExportWriter(output, columns, sheetName),
            _ => new CsvExportWriter(output, columns, encoding, csvFormulaGuard),
        };
}
