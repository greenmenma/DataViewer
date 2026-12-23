namespace DataViewer.Core.Queries;

/// <param name="DbType">DB 上の型の名前。</param>
/// <param name="IsKey">元の表の主キー。withKeyInfo を指定したときだけ分かる。</param>
/// <param name="IsLong">長さに上限がない。withKeyInfo を指定したときだけ分かる。</param>
/// <param name="BaseSchema">元の表の所有者。分からなければ null。</param>
/// <param name="BaseTable">元の表。式の列や、ドライバーが返さないときは null。</param>
/// <param name="BaseColumn">元の表での列名。</param>
/// <param name="IsAutoIncrement">自動採番の列。</param>
/// <param name="IsReadOnly">計算列など、値を入れられない列。</param>
public sealed record ScreenResultColumn(
    string Name, string DbType, bool IsNullable, bool IsKey, bool IsLong = false,
    string? BaseSchema = null, string? BaseTable = null, string? BaseColumn = null, bool IsAutoIncrement = false, bool IsReadOnly = false);

/// <summary>値は、桁落ちを防ぐためすべて文字列にする。日時は「2026-12-01T10:30:00」、真偽は「true」の形。</summary>
public sealed record ScreenResult(IReadOnlyList<ScreenResultColumn> Columns, IReadOnlyList<IReadOnlyList<string?>> Rows);

/// <summary>制限時間までに終わらなかった。</summary>
public sealed class QueryTimeoutException(string connectionName)
    : Exception($"「{connectionName}」への問い合わせが、制限時間内に終わりませんでした。");

/// <summary>SQL を実行できなかった。文言は DB からのもので、管理者だけに見せる。</summary>
public sealed class QueryFailedException(string message) : Exception(message);

/// <summary>検索画面の問い合わせを実行する。</summary>
public interface IScreenDatabase
{
    /// <exception cref="ExternalDatabaseException">接続できない。</exception>
    /// <exception cref="QueryTimeoutException">時間切れ。</exception>
    /// <exception cref="QueryFailedException">SQL の誤り。</exception>
    Task<ScreenResult> ExecuteAsync(
        string connectionId, SqlStatement statement, int timeoutSeconds, bool withKeyInfo, CancellationToken ct);

    /// <summary>行を 1 行ずつ onRow に渡す（出力のため、行をまとめて持たない）。値の形は ExecuteAsync と同じ。</summary>
    /// <param name="limit">全件を読み終えるまでの制限時間。</param>
    /// <param name="onRow">行ごとに新しい配列を渡す。例外を投げたら読むのをやめ、問い合わせを止めて、その例外をそのまま投げる。</param>
    /// <returns>結果の列。</returns>
    /// <exception cref="ExternalDatabaseException">接続できない。</exception>
    /// <exception cref="QueryTimeoutException">時間切れ。</exception>
    /// <exception cref="QueryFailedException">SQL の誤り。</exception>
    Task<IReadOnlyList<ScreenResultColumn>> StreamAsync(
        string connectionId, SqlStatement statement, TimeSpan limit, Func<IReadOnlyList<string?>, CancellationToken, ValueTask> onRow,
        CancellationToken ct);

    /// <summary>SQL を実行せずに、結果の列と元の表の情報を読む（更新方法の判定に使う）。</summary>
    /// <exception cref="ExternalDatabaseException">接続できない。</exception>
    /// <exception cref="QueryTimeoutException">時間切れ。</exception>
    /// <exception cref="QueryFailedException">SQL の誤り。</exception>
    Task<IReadOnlyList<ScreenResultColumn>> DescribeAsync(string connectionId, SqlStatement statement, int timeoutSeconds, CancellationToken ct);
}
