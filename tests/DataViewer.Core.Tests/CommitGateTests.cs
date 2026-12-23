using DataViewer.Infrastructure.External;

namespace DataViewer.Core.Tests;

public sealed class CommitGateTests
{
    [Fact]
    public void 待つ側が打ち切った後は確定を始めない()
    {
        var gate = new CommitGate();

        Assert.True(gate.TryAbandon());
        // 裏の処理は確定せずに取り消す（「取り消しました」と返したのに確定しない）
        Assert.False(gate.TryStartCommit());
    }

    [Fact]
    public void 確定を始めた後は打ち切っても結果不明にする()
    {
        var gate = new CommitGate();

        Assert.True(gate.TryStartCommit());
        Assert.False(gate.TryAbandon());
    }

    [Fact]
    public void 同時に切り替えてもどちらか一方だけが勝つ()
    {
        for (var i = 0; i < 1_000; i++)
        {
            var gate = new CommitGate();
            var results = new bool[2];
            Parallel.Invoke(() => results[0] = gate.TryStartCommit(), () => results[1] = gate.TryAbandon());

            Assert.True(results[0] ^ results[1]);
        }
    }
}
