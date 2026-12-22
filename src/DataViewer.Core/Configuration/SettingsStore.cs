using DataViewer.Core.Settings;

namespace DataViewer.Core.Configuration;

/// <summary>1 件だけの設定（システム、認証）を、共通の保存先に読み書きする。</summary>
public sealed class SettingsStore(IConfigStore store) : ISettingsStore
{
    public async Task<StoredSetting<T>?> GetAsync<T>(string key, CancellationToken ct) where T : class
        => (await store.GetSnapshotAsync(ct)).Find<T>(ConfigType.AppSetting, key);

    public async Task<int> SaveAsync<T>(
        string key, T value, int expectedVersion, string changedBy, CancellationToken ct)
        where T : class
    {
        var after = await store.ApplyAsync(
            [new SaveConfig(ConfigType.AppSetting, key, value, expectedVersion)], changedBy, ct);
        return after.Find<T>(ConfigType.AppSetting, key)!.Version;
    }
}
