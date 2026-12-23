using System.Text.Json;
using DataViewer.Core.Configuration;

namespace DataViewer.Core.Transfer;

/// <summary>
/// 設定の書き出しと取り込みに使う、版番号付きの形式。
/// 設定は保存されている形（<see cref="ConfigDocument"/>）のまま並べ、パスワードと認証の設定は含めない。
/// </summary>
/// <param name="UserViews">利用者が保存した条件と表示設定。含めないで書き出したときは null。</param>
public sealed record SettingsPackage(
    string Format,
    int FormatVersion,
    DateTimeOffset ExportedAt,
    string ExportedBy,
    IReadOnlyList<PackagedSetting> Settings,
    IReadOnlyList<PackagedIcon> Icons,
    IReadOnlyList<PackagedUserView>? UserViews)
{
    public const string FormatName = "dataviewer-settings";

    /// <summary>形を変えたら上げる。古い版のファイルも読めるようにする。</summary>
    public const int CurrentVersion = 1;
}

public sealed record PackagedSetting(ConfigType Type, string Id, JsonElement Value);

/// <param name="Data">JSON では base64。</param>
public sealed record PackagedIcon(Guid Id, string Name, string ContentType, byte[] Data);

/// <param name="Kind">保存したものの種類の名前（Filter、Layout、CurrentLayout）。</param>
public sealed record PackagedUserView(string UserId, string ScreenId, string Kind, string Name, string Json);
