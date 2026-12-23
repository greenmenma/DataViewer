namespace DataViewer.Core.Transfer;

/// <summary>
/// 取り込むファイルを、設定パッケージに変換する部品。
/// 旧システムの XML など、ほかの形式はこの部品を足して取り込めるようにする。
/// </summary>
public interface ISettingsImporter
{
    /// <summary>画面で選ぶ形式の名前（json、xml）。</summary>
    string Format { get; }

    /// <exception cref="ImportFormatException">この形式として読めない。</exception>
    Task<ImportSource> ReadAsync(Stream file, CancellationToken ct);
}

/// <param name="Notes">変換で移せなかったもの、手直しが必要なもの。</param>
public sealed record ImportSource(SettingsPackage Package, IReadOnlyList<ImportNote> Notes);

public enum ImportNoteLevel
{
    /// <summary>取り込めるが、取り込んだ後に手直しが必要。</summary>
    Review,

    /// <summary>移行できない。</summary>
    Unsupported,
}

/// <param name="Target">対象の説明（「接続「受注DB」」など）。</param>
public sealed record ImportNote(ImportNoteLevel Level, string Target, string Message);

/// <summary>ファイルがその形式として読めない。文は画面にそのまま出す。</summary>
public sealed class ImportFormatException(string message) : Exception(message);

/// <summary>このシステムで書き出した JSON。</summary>
public sealed class JsonSettingsImporter : ISettingsImporter
{
    public string Format => "json";

    public Task<ImportSource> ReadAsync(Stream file, CancellationToken ct)
        => Task.FromResult(new ImportSource(SettingsPackageJson.Read(file), []));
}

/// <summary>旧システムの XML。実物を確かめてから変換を作る。今は差し込み口だけ。</summary>
public sealed class LegacyXmlSettingsImporter : ISettingsImporter
{
    public string Format => "xml";

    public Task<ImportSource> ReadAsync(Stream file, CancellationToken ct)
        => throw new ImportFormatException("旧システムの設定（XML）は、まだ取り込めません。このシステムで書き出した JSON ファイルを選んでください。");
}
