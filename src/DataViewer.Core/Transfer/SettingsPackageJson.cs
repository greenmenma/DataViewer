using System.Text.Json;
using DataViewer.Core.Configuration;
using DataViewer.Core.Identity;

namespace DataViewer.Core.Transfer;

/// <summary>設定パッケージを JSON に書き、読み、形を確かめる。</summary>
public static class SettingsPackageJson
{
    private static readonly JsonSerializerOptions WriteOptions = new(ConfigJson.Options) { WriteIndented = true };

    /// <summary>書き出しから除く設定か。認証は環境ごとに違うため移さない。</summary>
    public static bool IsExcluded(ConfigType type, string id)
        => type == ConfigType.AppSetting && string.Equals(id, AuthenticationSettings.Key, StringComparison.OrdinalIgnoreCase);

    /// <summary>設定の ID の長さの上限（保存先の DB の列の長さ）。</summary>
    public const int MaxIdLength = 100;

    /// <summary>今の設定から、書き出す内容を作る。パスワードは含めない。</summary>
    public static SettingsPackage Create(
        ConfigSnapshot snapshot,
        IReadOnlyList<PackagedIcon> icons,
        IReadOnlyList<PackagedUserView>? userViews,
        string exportedBy,
        DateTimeOffset exportedAt)
        => new(
            SettingsPackage.FormatName,
            SettingsPackage.CurrentVersion,
            exportedAt,
            exportedBy,
            [.. snapshot.Documents
                .Where(x => !IsExcluded(x.Type, x.Id))
                .OrderBy(x => x.Type)
                .ThenBy(x => x.Id, StringComparer.Ordinal)
                .Select(x => new PackagedSetting(
                    x.Type, x.Id, JsonDocument.Parse(ConfigSecrets.Remove(x.Type, x.Json)).RootElement.Clone()))],
            icons,
            userViews);

    public static void Write(SettingsPackage package, Stream stream)
        => JsonSerializer.Serialize(stream, package, WriteOptions);

    /// <exception cref="ImportFormatException">このシステムの設定ファイルとして読めない。</exception>
    public static SettingsPackage Read(Stream stream)
    {
        RawPackage raw;
        try
        {
            raw = JsonSerializer.Deserialize<RawPackage>(stream, ConfigJson.Options)
                ?? throw new JsonException();
        }
        catch (JsonException)
        {
            throw new ImportFormatException("設定ファイルとして読めませんでした。このシステムで書き出した JSON ファイルを選んでください。");
        }

        if (raw.Format != SettingsPackage.FormatName)
        {
            throw new ImportFormatException("このシステムの設定ファイルではありません。「書き出す」で作った .json ファイルを選んでください。");
        }

        if (raw.FormatVersion is not { } version || version < 1)
        {
            throw new ImportFormatException("このシステムの設定ファイルではありません。「書き出す」で作った .json ファイルを選んでください。");
        }

        if (version > SettingsPackage.CurrentVersion)
        {
            throw new ImportFormatException("新しい版のアプリで書き出したファイルです。アプリを更新してから取り込んでください。");
        }

        return new SettingsPackage(
            raw.Format,
            version,
            raw.ExportedAt ?? default,
            raw.ExportedBy ?? "",
            ReadSettings(raw.Settings),
            ReadIcons(raw.Icons),
            raw.UserViews is null ? null : ReadUserViews(raw.UserViews));
    }

    private static List<PackagedSetting> ReadSettings(List<RawSetting?>? settings)
    {
        // 一覧がないファイルを受け付けると、今の設定をすべて消す計画になる
        if (settings is null)
        {
            throw new ImportFormatException("設定の一覧がありません。ファイルが途中で切れていないか確かめてください。");
        }

        var result = new List<PackagedSetting>();
        // SQL Server の保存先は大文字と小文字を区別しないため、同じものとみなす
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in settings)
        {
            var typeName = item?.Type ?? "";
            // 数字の種類（Enum の番号）は受け付けない
            if (typeName.Length == 0 || !char.IsAsciiLetter(typeName[0])
                || !Enum.TryParse<ConfigType>(typeName, ignoreCase: true, out var type))
            {
                throw new ImportFormatException($"分からない設定の種類があります：{typeName}");
            }

            if (string.IsNullOrWhiteSpace(item!.Id))
            {
                throw new ImportFormatException("ID のない設定があります。");
            }

            if (item.Id.Length > MaxIdLength)
            {
                throw new ImportFormatException($"ID が長すぎる設定があります（{MaxIdLength} 文字まで）。");
            }

            if (item.Value.ValueKind != JsonValueKind.Object)
            {
                throw new ImportFormatException($"設定「{type}:{item.Id}」の内容が読めません。");
            }

            if (IsExcluded(type, item.Id))
            {
                throw new ImportFormatException("認証の設定は取り込めません。認証は環境ごとに設定してください。");
            }

            if (!seen.Add($"{type}:{item.Id}"))
            {
                throw new ImportFormatException($"同じ設定が 2 回含まれています：{type}:{item.Id}");
            }

            result.Add(new PackagedSetting(type, item.Id, item.Value.Clone()));
        }

        return result;
    }

    private static List<PackagedIcon> ReadIcons(List<PackagedIcon?>? icons)
    {
        List<PackagedIcon> result = [.. (icons ?? []).Select(x => x is { Name: not null, ContentType: not null, Data: not null } && x.Id != Guid.Empty
            ? x
            : throw new ImportFormatException("アイコンの内容が読めません。"))];
        // 反映の途中で同じキーの保存に失敗しないよう、ここで断る
        return result.GroupBy(x => x.Id).Any(x => x.Count() > 1)
            ? throw new ImportFormatException("同じ ID のアイコンが 2 つ以上あります。書き出したファイルをそのまま使ってください。")
            : result;
    }

    private static List<PackagedUserView> ReadUserViews(List<PackagedUserView?> views)
        => [.. views.Select(x => x is { UserId: not null, ScreenId: not null, Kind: not null, Name: not null, Json: not null }
            ? x
            : throw new ImportFormatException("利用者が保存した条件の内容が読めません。"))];

    private sealed record RawPackage(
        string? Format,
        int? FormatVersion,
        DateTimeOffset? ExportedAt,
        string? ExportedBy,
        List<RawSetting?>? Settings,
        List<PackagedIcon?>? Icons,
        List<PackagedUserView?>? UserViews);

    private sealed record RawSetting(string? Type, string? Id, JsonElement Value);
}
