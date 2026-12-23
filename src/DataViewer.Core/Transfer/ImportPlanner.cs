using System.Text.Json;
using System.Text.Json.Nodes;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using DataViewer.Core.Settings;

namespace DataViewer.Core.Transfer;

/// <param name="BaseRevision">計画を作ったときの設定の番号。反映のときに変わっていたら断る。</param>
public sealed record ImportPlan(
    long BaseRevision,
    IReadOnlyList<ConfigChange> Changes,
    IReadOnlyList<ImportSummary> Summary,
    IReadOnlyList<ImportNote> Notes,
    IReadOnlyList<ConfigError> Errors)
{
    public bool CanApply => Errors.Count == 0;
}

public sealed record ImportSummary(ConfigType Type, int Added, int Changed, int Deleted, int Unchanged);

/// <summary>
/// 取り込むと今の設定がどう変わるかを計算する。取り込みは置き換えで、ファイルにない設定は削除する。
/// 認証の設定は対象にしない。確認（プレビュー）と反映で同じ計算を使う。
/// </summary>
public static class ImportPlanner
{
    public static ImportPlan Plan(ImportSource source, ConfigSnapshot current, IEnumerable<IConfigValidator> validators)
    {
        var changes = new List<ConfigChange>();
        var notes = new List<ImportNote>(source.Notes);
        var errors = new List<ConfigError>();
        var counts = Enum.GetValues<ConfigType>().ToDictionary(x => x, _ => new int[4]);
        var existing = current.Documents
            .Where(x => !SettingsPackageJson.IsExcluded(x.Type, x.Id))
            .ToDictionary(x => (x.Type, x.Id));

        foreach (var setting in source.Package.Settings)
        {
            existing.Remove((setting.Type, setting.Id), out var now);
            object value;
            try
            {
                value = ValueOf(setting, current, notes);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidDataException)
            {
                errors.Add(new ConfigError("", $"設定「{setting.Type}:{setting.Id}」の内容が読めません。"));
                continue;
            }

            var change = new SaveConfig(setting.Type, setting.Id, value, now?.Version ?? 0);
            if (now is null)
            {
                counts[setting.Type][0]++;
                changes.Add(change);
            }
            else if (SameContent(setting.Type, now.Json, change.ToDocument(0).Json))
            {
                counts[setting.Type][3]++;
            }
            else
            {
                counts[setting.Type][1]++;
                changes.Add(change);
            }
        }

        foreach (var removed in existing.Values.OrderBy(x => x.Type).ThenBy(x => x.Id, StringComparer.Ordinal))
        {
            counts[removed.Type][2]++;
            changes.Add(new DeleteConfig(removed.Type, removed.Id, removed.Version));
        }

        if (errors.Count == 0)
        {
            errors.AddRange(Validate(current.With(changes), validators));
        }

        return new ImportPlan(
            current.Revision,
            changes,
            [.. counts.Select(x => new ImportSummary(x.Key, x.Value[0], x.Value[1], x.Value[2], x.Value[3]))],
            notes,
            errors);
    }

    /// <summary>保存する値。種類ごとの形として読めるかも確かめる。</summary>
    private static object ValueOf(PackagedSetting setting, ConfigSnapshot current, List<ImportNote> notes)
    {
        // ファイルに暗号化したパスワードが書かれていても使わない
        var json = ConfigSecrets.Remove(setting.Type, setting.Value.GetRawText());
        if (setting.Type == ConfigType.Connection)
        {
            return WithPasswords(Deserialize<ConnectionConfig>(json), current.Find<ConnectionConfig>(ConfigType.Connection, setting.Id)?.Value, notes);
        }

        _ = setting.Type switch
        {
            ConfigType.AppSetting when setting.Id == SystemSettings.Key => Deserialize<SystemSettings>(json),
            ConfigType.Menu => Deserialize<MenuConfig>(json),
            ConfigType.UserSource => Deserialize<UserSourceConfig>(json),
            ConfigType.Group => Deserialize<GroupConfig>(json),
            ConfigType.AccessRules => Deserialize<AccessRulesConfig>(json),
            ConfigType.Permissions => Deserialize<PermissionsConfig>(json),
            ConfigType.Screen => Deserialize<ScreenConfig>(json),
            _ => (object)json,
        };
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    private static T Deserialize<T>(string json) where T : class
        => JsonSerializer.Deserialize<T>(json, ConfigJson.Options) ?? throw new InvalidDataException();

    /// <summary>接続先が今と同じときだけ、今のパスワードを引き継ぐ。</summary>
    private static ConnectionConfig WithPasswords(ConnectionConfig imported, ConnectionConfig? now, List<ImportNote> notes)
    {
        var sameTarget = now is not null && imported.HasSameTarget(now);
        var result = imported with { Read = Carry(imported.Read, now?.Read), Write = Carry(imported.Write, now?.Write) };
        if (!result.IntegratedSecurity && (result.Read is { ProtectedPassword: null } || result.Write is { ProtectedPassword: null }))
        {
            notes.Add(new ImportNote(ImportNoteLevel.Review, $"接続「{result.Name}」", $"接続「{result.Name}」：パスワードを入力し直してください。"));
        }

        return result;

        ConnectionAccount? Carry(ConnectionAccount? account, ConnectionAccount? current)
            => account is not null && sameTarget && current is not null && account.UserName == current.UserName
                ? account with { ProtectedPassword = current.ProtectedPassword }
                : account;
    }

    /// <summary>パスワードを除いて比べる。</summary>
    private static bool SameContent(ConfigType type, string currentJson, string importedJson)
        => JsonNode.DeepEquals(
            JsonNode.Parse(ConfigSecrets.Remove(type, currentJson)),
            JsonNode.Parse(ConfigSecrets.Remove(type, importedJson)));

    private static IEnumerable<ConfigError> Validate(ConfigSnapshot after, IEnumerable<IConfigValidator> validators)
    {
        var errors = new List<ConfigError>();
        foreach (var validator in validators)
        {
            try
            {
                errors.AddRange(validator.Validate(after));
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or NullReferenceException or ArgumentException)
            {
                // 必須の項目が欠けた設定は、検査の途中で読めないことがある
                errors.Add(new ConfigError("", "ファイルの設定に、欠けている項目があります。このシステムで書き出したファイルを、手を加えずに取り込んでください。"));
                break;
            }
        }

        return errors;
    }
}
