namespace DataViewer.Core.Settings;

/// <summary>システム全体の表示に関する設定。</summary>
public sealed record SystemSettings(
    string SystemName = "データビュアー",
    bool ShowConfidential = true,
    string ConfidentialText = "Confidential")
{
    public const string Key = "system";
}
