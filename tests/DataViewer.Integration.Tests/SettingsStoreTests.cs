using DataViewer.Core.Configuration;
using DataViewer.Core.Settings;
using DataViewer.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace DataViewer.Integration.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly SettingsStore _store;

    public SettingsStoreTests()
    {
        AppDatabase.Migrate(_temp.Path);
        _store = new SettingsStore(new EfConfigStore(() => AppDatabase.Open(_temp.Path), TimeProvider.System, []));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task 保存していない設定はnullになる()
        => Assert.Null(await _store.GetAsync<SystemSettings>(SystemSettings.Key, Ct));

    [Fact]
    public async Task 保存した値と版番号を読める()
    {
        var version = await _store.SaveAsync(SystemSettings.Key, new SystemSettings("受注ビューアー"), 0, "U1", Ct);

        var stored = await _store.GetAsync<SystemSettings>(SystemSettings.Key, Ct);
        Assert.Equal(1, version);
        Assert.Equal(new StoredSetting<SystemSettings>(new SystemSettings("受注ビューアー"), 1), stored);
    }

    [Fact]
    public async Task 古い版番号では保存できない()
    {
        await _store.SaveAsync(SystemSettings.Key, new SystemSettings("最初"), 0, "U1", Ct);
        await _store.SaveAsync(SystemSettings.Key, new SystemSettings("先に保存"), 1, "U1", Ct);

        await Assert.ThrowsAsync<SettingsConflictException>(
            () => _store.SaveAsync(SystemSettings.Key, new SystemSettings("後から保存"), 1, "U2", Ct));

        var stored = await _store.GetAsync<SystemSettings>(SystemSettings.Key, Ct);
        Assert.Equal(new StoredSetting<SystemSettings>(new SystemSettings("先に保存"), 2), stored);
    }

    [Fact]
    public async Task 同時の新規保存は片方だけ成功する()
    {
        var results = await Task.WhenAll(Enumerable.Range(1, 2).Select(i => Task.Run(async () =>
        {
            try
            {
                await _store.SaveAsync(SystemSettings.Key, new SystemSettings($"案{i}"), 0, $"U{i}", Ct);
                return "成功";
            }
            catch (SettingsConflictException)
            {
                return "競合";
            }
        })));

        Assert.Equal(["成功", "競合"], results.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task 保存すると履歴が残る()
    {
        await _store.SaveAsync(SystemSettings.Key, new SystemSettings("一"), 0, "U1", Ct);
        await _store.SaveAsync(SystemSettings.Key, new SystemSettings("二"), 1, "U2", Ct);

        await using var db = AppDatabase.Open(_temp.Path);
        var history = await db.ConfigHistories.OrderBy(x => x.Version).ToListAsync(Ct);
        Assert.Equal([("AppSetting", "system", 1, "U1"), ("AppSetting", "system", 2, "U2")],
            history.Select(x => (x.EntityType, x.EntityId, x.Version, x.ChangedBy)));
        Assert.Contains("一", history[0].Json);
    }
}
