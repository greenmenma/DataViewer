using System.Text;

namespace DataViewer.Core.Exporting;

/// <summary>RFC 4180 の CSV を書く（区切りは「,」、改行は CRLF、見出しは表示名）。</summary>
public sealed class CsvExportWriter : IExportWriter
{
    private readonly StreamWriter _writer;
    private readonly IReadOnlyList<ExportColumn> _columns;
    private readonly bool _formulaGuard;
    private bool _hasHeader;

    static CsvExportWriter() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public CsvExportWriter(Stream output, IReadOnlyList<ExportColumn> columns, CsvEncoding encoding, bool formulaGuard)
    {
        // Shift_JIS で表せない文字は「?」にする（Windows の表計算ソフトが読む 932 を使う）
        var target = encoding == CsvEncoding.ShiftJis
            ? Encoding.GetEncoding(932, new QuestionFallback(), DecoderFallback.ReplacementFallback)
            : new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        _writer = new StreamWriter(output, target, bufferSize: 64 * 1024, leaveOpen: true) { NewLine = "\r\n" };
        _columns = columns;
        _formulaGuard = formulaGuard;
    }

    public long RowCount { get; private set; }

    public async ValueTask WriteRowAsync(IReadOnlyList<string?> values, CancellationToken ct)
    {
        await WriteHeaderAsync(ct);
        await WriteLineAsync(_columns.Select((x, i) => ExportValues.CsvTextOf(x, values[i], _formulaGuard)), ct);
        RowCount++;
    }

    public async ValueTask CompleteAsync(CancellationToken ct)
    {
        await WriteHeaderAsync(ct);
        await _writer.FlushAsync(ct);
    }

    public ValueTask DisposeAsync() => _writer.DisposeAsync();

    private async ValueTask WriteHeaderAsync(CancellationToken ct)
    {
        if (!_hasHeader)
        {
            _hasHeader = true;
            await WriteLineAsync(_columns.Select(x => x.Label), ct);
        }
    }

    private async ValueTask WriteLineAsync(IEnumerable<string> fields, CancellationToken ct)
    {
        await _writer.WriteAsync(string.Join(',', fields.Select(Quote)).AsMemory(), ct);
        await _writer.WriteAsync("\r\n".AsMemory(), ct);
    }

    private static string Quote(string field)
        => field.AsSpan().IndexOfAny("\",\r\n") >= 0 ? $"\"{field.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : field;

    /// <summary>表せない文字を「?」にする。絵文字などのサロゲートペアも 1 文字として「?」1 つにする。</summary>
    private sealed class QuestionFallback : EncoderFallback
    {
        public override int MaxCharCount => 1;

        public override EncoderFallbackBuffer CreateFallbackBuffer() => new Buffer();

        private sealed class Buffer : EncoderFallbackBuffer
        {
            private bool _hasPending;

            public override int Remaining => _hasPending ? 1 : 0;

            public override bool Fallback(char charUnknown, int index) => _hasPending = true;

            public override bool Fallback(char charUnknownHigh, char charUnknownLow, int index) => _hasPending = true;

            public override char GetNextChar()
            {
                if (!_hasPending)
                {
                    return '\0';
                }

                _hasPending = false;
                return '?';
            }

            public override bool MovePrevious() => false;

            public override void Reset() => _hasPending = false;
        }
    }
}
