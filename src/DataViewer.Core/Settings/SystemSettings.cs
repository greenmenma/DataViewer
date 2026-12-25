using System.Globalization;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Settings;

/// <summary>システム全体の表示と出力に関する設定。</summary>
/// <param name="PrintLimit">印刷できる行数の上限。</param>
/// <param name="CsvFormulaGuard">CSV で、= などで始まる文字の値の先頭に ' を付けるか。</param>
/// <param name="DefaultPagingMode">新しい検索画面の、続きの表示の既定。</param>
/// <param name="DefaultPageSize">新しい検索画面の、1 ページの行数の既定。</param>
/// <param name="DefaultTimeoutSeconds">新しい検索画面の、検索の制限時間（秒）の既定。</param>
/// <param name="IconId">ヘッダとブラウザーのタブに出すアイコン。空なら、ヘッダには出さず、タブは既定のもの。</param>
/// <param name="BaseColor">画面の色のもとになる色。ほかの色は画面側でこの色から作る。</param>
public sealed record SystemSettings(
    string SystemName = "データビュアー",
    bool ShowConfidential = true,
    string ConfidentialText = "Confidential",
    string TimeZone = SystemSettings.DefaultTimeZone,
    int PrintLimit = SystemSettings.DefaultPrintLimit,
    bool CsvFormulaGuard = false,
    PagingMode DefaultPagingMode = PagingMode.Infinite,
    int DefaultPageSize = ScreenValidator.DefaultPageSize,
    int DefaultTimeoutSeconds = ScreenValidator.DefaultTimeoutSeconds,
    string IconId = "",
    string BaseColor = SystemSettings.DefaultBaseColor)
{
    public const string DefaultBaseColor = "#2f7d5b";

    public const string Key = "system";

    public const int DefaultPrintLimit = 5_000;

    public const int MinPrintLimit = 100;

    public const int MaxPrintLimit = 20_000;

    public const string DefaultTimeZone = "Asia/Tokyo";

    public const int SystemNameMaxLength = 100;

    public const int ConfidentialTextMaxLength = 50;

    /// <summary>入力の誤り。画面からの保存と取り込みで同じ検査を使う。</summary>
    public ConfigError? ValidateInput()
        => this switch
        {
            { SystemName: null } or { SystemName.Length: 0 or > SystemNameMaxLength }
                => new("systemName", $"システム名は 1〜{SystemNameMaxLength} 文字で入力してください。"),
            { ConfidentialText: null } or { ConfidentialText.Length: > ConfidentialTextMaxLength }
                => new("confidentialText", $"機密表示の文字は {ConfidentialTextMaxLength} 文字以内で入力してください。"),
            { ShowConfidential: true, ConfidentialText.Length: 0 } => new("confidentialText", "機密表示の文字を入力してください。"),
            _ when TimeZone is null || !TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var _) => new("timeZone", "地域を一覧から選んでください。"),
            { PrintLimit: < MinPrintLimit or > MaxPrintLimit }
                => new("printLimit", string.Create(
                    CultureInfo.InvariantCulture, $"印刷の上限は {MinPrintLimit:N0}〜{MaxPrintLimit:N0} 行で入力してください。")),
            _ when !Enum.IsDefined(DefaultPagingMode) => new("defaultPagingMode", "続きの表示を選んでください。"),
            { DefaultPageSize: < ScreenValidator.MinPageSize or > ScreenValidator.MaxPageSize }
                => new("defaultPageSize", $"1 ページの行数は {ScreenValidator.MinPageSize}〜{ScreenValidator.MaxPageSize} 行で入力してください。"),
            { DefaultTimeoutSeconds: < ScreenValidator.MinTimeoutSeconds or > ScreenValidator.MaxTimeoutSeconds }
                => new("defaultTimeoutSeconds", $"制限時間は {ScreenValidator.MinTimeoutSeconds}〜{ScreenValidator.MaxTimeoutSeconds} 秒で入力してください。"),
            _ when string.IsNullOrEmpty(BaseColor) || !BuiltinIcons.IsColor(BaseColor)
                => new("baseColor", "ベースの色は「#2F7D5B」の形で入力してください。"),
            _ when IconId is null || (IconId.Length > 0 && !BuiltinIcons.IsIconId(IconId)) => new("iconId", "アイコンを選んでください。"),
            _ => null,
        };

    /// <summary>「今日」や時差のある日時を決める地域。</summary>
    public TimeZoneInfo FindTimeZone()
        => TimeZoneInfo.TryFindSystemTimeZoneById(string.IsNullOrEmpty(TimeZone) ? DefaultTimeZone : TimeZone, out var zone)
            ? zone
            : TimeZoneInfo.Local;
}
