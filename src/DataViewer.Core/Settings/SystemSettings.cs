namespace DataViewer.Core.Settings;

/// <summary>システム全体の表示に関する設定。</summary>
public sealed record SystemSettings(
    string SystemName = "データビュアー",
    bool ShowConfidential = true,
    string ConfidentialText = "Confidential",
    string TimeZone = SystemSettings.DefaultTimeZone)
{
    public const string Key = "system";

    public const string DefaultTimeZone = "Asia/Tokyo";

    /// <summary>「今日」や時差のある日時を決める地域。</summary>
    public TimeZoneInfo FindTimeZone()
        => TimeZoneInfo.TryFindSystemTimeZoneById(string.IsNullOrEmpty(TimeZone) ? DefaultTimeZone : TimeZone, out var zone)
            ? zone
            : TimeZoneInfo.Local;
}
