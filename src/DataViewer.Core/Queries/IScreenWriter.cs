namespace DataViewer.Core.Queries;

public enum ChangeOutcome
{
    Saved,

    /// <summary>ほかの人が先に変えた。</summary>
    Conflict,

    /// <summary>ほかの人が先に削除した。</summary>
    Deleted,

    /// <summary>見られる範囲の外にある、または外へ出る。</summary>
    OutOfRange,

    /// <summary>DB の制約違反など。</summary>
    Failed,
}

/// <summary>1 行分の更新と、その確認。</summary>
/// <param name="CheckBefore">実行の前に 1 以上を返すべき件数の SQL（行の制限の確認）。</param>
/// <param name="CheckAfter">実行の後に 1 以上を返すべき件数の SQL。</param>
/// <param name="ReadCurrent">影響した行がないとき、今の値を読む SQL。行がなければ削除済み。</param>
/// <param name="ReadAfter">保存した後の値を読む SQL。</param>
/// <param name="Lock">CheckBefore の前に行をロックする SQL（確かめてから実行するまでに、ほかの人が行を変えないように）。</param>
public sealed record WriteStep(
    string ClientId,
    SqlStatement Statement,
    SqlStatement? CheckBefore = null,
    SqlStatement? CheckAfter = null,
    SqlStatement? ReadCurrent = null,
    SqlStatement? ReadAfter = null,
    SqlStatement? Lock = null);

/// <param name="Current">ReadCurrent で読んだ今の値。</param>
/// <param name="Saved">ReadAfter で読んだ保存後の値。</param>
/// <param name="Detail">DB からの文言。ログだけに残し、画面には出さない。</param>
public sealed record StepResult(
    string ClientId,
    ChangeOutcome Outcome,
    string? Message = null,
    IReadOnlyList<string?>? Current = null,
    IReadOnlyList<string?>? Saved = null,
    string? Detail = null);

/// <param name="Committed">すべて保存できて確定した。偽なら全件を取り消した。</param>
public sealed record WriteResult(bool Committed, IReadOnlyList<StepResult> Steps);

/// <summary>確定の途中で接続が切れ、保存できたかが分からない。</summary>
public sealed class CommitUnknownException(string message) : Exception(message);

/// <summary>検索画面からの変更を、更新用のアカウントで外部 DB に書く。</summary>
public interface IScreenWriter
{
    /// <summary>1 トランザクションで順に実行する。1 件でも Saved 以外があれば全件を取り消す。</summary>
    /// <exception cref="ExternalDatabaseException">接続できない。</exception>
    /// <exception cref="QueryTimeoutException">時間切れ。取り消している。</exception>
    /// <exception cref="CommitUnknownException">確定の結果が分からない。</exception>
    Task<WriteResult> SaveAsync(string connectionId, IReadOnlyList<WriteStep> steps, int timeoutSeconds, CancellationToken ct);
}
