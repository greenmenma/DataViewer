namespace DataViewer.Core.Settings;

public sealed record StoredSetting<T>(T Value, int Version);

/// <summary>画面を開いた後に、ほかの管理者が同じ設定を変更していた。</summary>
public sealed class SettingsConflictException(string key)
    : Exception($"設定「{key}」は、ほかの管理者が先に変更しています。");

public interface ISettingsStore
{
    Task<StoredSetting<T>?> GetAsync<T>(string key, CancellationToken ct) where T : class;

    /// <param name="expectedVersion">読み込んだときの版番号。新規なら 0。</param>
    /// <returns>新しい版番号。</returns>
    /// <exception cref="SettingsConflictException">版番号が現在の値と違う。</exception>
    Task<int> SaveAsync<T>(string key, T value, int expectedVersion, string changedBy, CancellationToken ct)
        where T : class;
}
