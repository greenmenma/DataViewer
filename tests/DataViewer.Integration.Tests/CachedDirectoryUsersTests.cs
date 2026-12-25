using DataViewer.Server.Access;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace DataViewer.Integration.Tests;

/// <summary>調べる先の不調で判定を止めない。</summary>
public sealed class CachedDirectoryUsersTests
{
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-24T09:00:00+09:00", null));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DirectoryResult Named(string name) => new(DirectoryState.Found, new DirectoryUser("U1", name, null));

    private CachedDirectoryUsers Create(Func<string, CancellationToken, Task<DirectoryResult>> find)
        => new(new Directory(find), _time, NullLogger<CachedDirectoryUsers>.Instance);

    [Fact]
    public async Task 調べる先が例外を出しても例外を出さずに見つからないとする()
    {
        var names = Create((_, _) => throw new PlatformNotSupportedException());

        Assert.Equal(DirectoryState.Failed, (await names.FindAsync("U1", Ct)).State);
    }

    [Fact]
    public async Task 取り消された後に呼ばれても例外を出さない()
    {
        var names = Create((_, ct) => Task.FromCanceled<DirectoryResult>(ct));

        Assert.Equal(DirectoryState.Failed, (await names.FindAsync("U1", new CancellationToken(canceled: true))).State);
    }

    [Fact]
    public async Task 時間内に答えがなければ諦める()
    {
        var never = new TaskCompletionSource<DirectoryResult>();
        var names = Create((_, _) => never.Task);

        var finding = names.FindAsync("U1", Ct);
        _time.Advance(TimeSpan.FromSeconds(6));

        Assert.Equal(DirectoryState.Failed, (await finding.WaitAsync(TimeSpan.FromSeconds(5), Ct)).State);
    }

    [Fact]
    public async Task 見つかった名前は覚えておき_一時間たつと調べ直す()
    {
        var count = 0;
        var names = Create((_, _) => Task.FromResult(Named($"青木 花子{++count}")));

        Assert.Equal("青木 花子1", (await names.FindAsync("U1", Ct)).User?.DisplayName);
        Assert.Equal("青木 花子1", (await names.FindAsync("u1", Ct)).User?.DisplayName);
        _time.Advance(TimeSpan.FromMinutes(61));
        Assert.Equal("青木 花子2", (await names.FindAsync("U1", Ct)).User?.DisplayName);
    }

    [Fact]
    public async Task 見つからなかったことも数分は覚えておく()
    {
        var count = 0;
        var names = Create((_, _) =>
        {
            count++;
            return Task.FromResult(new DirectoryResult(DirectoryState.Missing));
        });

        await names.FindAsync("U1", Ct);
        await names.FindAsync("U1", Ct);
        Assert.Equal(1, count);
        _time.Advance(TimeSpan.FromMinutes(6));
        await names.FindAsync("U1", Ct);
        Assert.Equal(2, count);
    }

    [Fact]
    public async Task 同時に調べるのは二件まで()
    {
        var running = 0;
        var peak = 0;
        var gate = new TaskCompletionSource();
        var names = Create(async (_, _) =>
        {
            peak = Math.Max(peak, Interlocked.Increment(ref running));
            await gate.Task;
            Interlocked.Decrement(ref running);
            return Named("名前");
        });

        var all = Enumerable.Range(1, 5).Select(x => names.FindAsync($"U{x}", Ct)).ToList();
        await Task.Delay(100, Ct);
        gate.SetResult();
        await Task.WhenAll(all);

        Assert.Equal(2, peak);
    }

    private sealed class Directory(Func<string, CancellationToken, Task<DirectoryResult>> find) : IDirectoryUsers
    {
        public Task<DirectoryResult> FindAsync(string userId, CancellationToken ct) => find(userId, ct);

        public Task<IReadOnlyList<DirectoryUser>> ListAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<DirectoryUser>>([]);
    }
}
