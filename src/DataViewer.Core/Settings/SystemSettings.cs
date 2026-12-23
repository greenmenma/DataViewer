namespace DataViewer.Core.Settings;

/// <summary>システム全体の表示と出力に関する設定。</summary>
/// <param name="PrintLimit">印刷できる行数の上限。</param>
/// <param name="CsvFormulaGuard">CSV で、= などで始まる文字の値の先頭に ' を付けるか。</param>
public sealed record SystemSettings(
    string SystemName = "データビュアー",
    bool ShowConfidential = true,
    string ConfidentialText = "Confidential",
    string TimeZone = SystemSettings.DefaultTimeZone,
    int PrintLimit = SystemSettings.DefaultPrintLimit,
    bool CsvFormulaGuard = false)
{
    public const string Key = "system";

    public const int DefaultPrintLimit = 5_000;

    public const int MinPrintLimit = 100;

    public const int MaxPrintLimit = 20_000;

    public const string DefaultTimeZone = "Asia/Tokyo";

    /// <summary>「今日」や時差のある日時を決める地域。</summary>
    public TimeZoneInfo FindTimeZone()
        => TimeZoneInfo.TryFindSystemTimeZoneById(string.IsNullOrEmpty(TimeZone) ? DefaultTimeZone : TimeZone, out var zone)
            ? zone
            : TimeZoneInfo.Local;
}
