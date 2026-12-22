using DataViewer.Core.Configuration;

namespace DataViewer.Core.Settings;

/// <summary>「今日」と地域の決め方。サーバーの設定ではなく、画面で設定した地域に従う。</summary>
public static class ApplicationClock
{
    public static TimeZoneInfo GetTimeZone(this ConfigSnapshot snapshot)
        => (snapshot.Find<SystemSettings>(ConfigType.AppSetting, SystemSettings.Key)?.Value ?? new()).FindTimeZone();

    public static DateOnly GetToday(this ConfigSnapshot snapshot, TimeProvider time)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), snapshot.GetTimeZone()).DateTime);
}
