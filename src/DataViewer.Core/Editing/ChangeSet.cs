using DataViewer.Core.Configuration;

namespace DataViewer.Core.Editing;

/// <summary>1 行分の変更。値は文字で受け取り、空文字は NULL として扱う。</summary>
/// <param name="ClientId">画面が付けた行の番号。結果とエラーをこれで返す。</param>
/// <param name="RowKey">検索結果で渡した行の印。追加では null。</param>
/// <param name="Values">変えた列の新しい値。追加では入力したすべての値。</param>
/// <param name="Original">変えた列の、読み込んだときの値。競合の確認に使う。追加と削除では空。</param>
public sealed record RowChange(
    string ClientId,
    string? RowKey,
    IReadOnlyDictionary<string, string?> Values,
    IReadOnlyDictionary<string, string?> Original)
{
    public string ClientId { get; init; } = ClientId ?? "";

    public IReadOnlyDictionary<string, string?> Values { get; init; } = Values ?? new Dictionary<string, string?>();

    public IReadOnlyDictionary<string, string?> Original { get; init; } = Original ?? new Dictionary<string, string?>();
}

/// <summary>1 回の保存で送る変更。削除、変更、追加の順に実行する。</summary>
public sealed record ChangeSet(IReadOnlyList<RowChange> Inserts, IReadOnlyList<RowChange> Updates, IReadOnlyList<RowChange> Deletes)
{
    // 一覧の中の null は無視する（手で作った要求でも 500 にしない）
    public IReadOnlyList<RowChange> Inserts { get; init; } = Inserts.WithoutNulls();

    public IReadOnlyList<RowChange> Updates { get; init; } = Updates.WithoutNulls();

    public IReadOnlyList<RowChange> Deletes { get; init; } = Deletes.WithoutNulls();

    public int Count => Inserts.Count + Updates.Count + Deletes.Count;
}

/// <param name="ClientId">問題のある行。保存全体の問題なら空。</param>
/// <param name="Column">問題のある列。行全体の問題なら null。</param>
public sealed record ChangeError(string ClientId, string? Column, string Message);
