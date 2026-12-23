namespace DataViewer.Infrastructure.External;

/// <summary>
/// 裏で動く保存の「確定を始める」と、待つ側の「打ち切る」を、どちらか一方だけが勝つように切り替える。
/// 打ち切った後に確定してしまうと、「取り消しました」と返したのに保存されている状態になるため。
/// </summary>
public sealed class CommitGate
{
    private const int Running = 0;
    private const int Committing = 1;
    private const int Abandoned = 2;

    private int _state = Running;

    /// <summary>確定を始める。待つ側が打ち切った後なら false（確定せずに取り消す）。</summary>
    public bool TryStartCommit()
        => Interlocked.CompareExchange(ref _state, Committing, Running) is Running or Committing;

    /// <summary>待つのをやめる。確定を始めた後なら false（結果不明として扱う）。</summary>
    public bool TryAbandon()
        => Interlocked.CompareExchange(ref _state, Abandoned, Running) is Running or Abandoned;
}
