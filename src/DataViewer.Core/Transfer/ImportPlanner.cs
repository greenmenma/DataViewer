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
    /// <param name="normalizeUserId">
    /// この環境のユーザー ID の変換規則。本人を指定した許可・拒否を、ログイン後の ID と合わせる
    /// （合わないと、本人への拒否が効かなくなる）。省略したら変えない。
    /// </param>
    public static ImportPlan Plan(
        ImportSource source, ConfigSnapshot current, IEnumerable<IConfigValidator> validators,
        Func<string, string>? normalizeUserId = null)
    {
        var renamed = new List<(string From, string To)>();
        string Normalize(string id)
        {
            if (normalizeUserId is null)
            {
                return id;
            }

            var to = normalizeUserId(id);
            if (to != id && !renamed.Any(x => x.From == id))
            {
                renamed.Add((id, to));
            }

            return to;
        }

        var changes = new List<ConfigChange>();
        var notes = new List<ImportNote>(source.Notes);
        var errors = new List<ConfigError>();
        var counts = Enum.GetValues<ConfigType>().ToDictionary(x => x, _ => new int[4]);
        var typed = new List<(PackagedSetting Setting, object Value)>();
        var existing = current.Documents
            .Where(x => !SettingsPackageJson.IsExcluded(x.Type, x.Id))
            .ToDictionary(x => (x.Type, x.Id));

        foreach (var setting in Upgrade(source.Package.Settings))
        {
            existing.Remove((setting.Type, setting.Id), out var now);
            object value;
            try
            {
                value = ValueOf(setting, current, notes);
                typed.Add((setting, value));
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidDataException)
            {
                errors.Add(new ConfigError("", $"設定「{setting.Type}:{setting.Id}」の内容が読めません。"));
                continue;
            }

            try
            {
                value = WithUserIds(value, Normalize);
            }
            catch (ArgumentException)
            {
                errors.Add(new ConfigError("", $"設定「{setting.Type}:{setting.Id}」に、ユーザー ID の部分がない本人の指定があります。"));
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

        if (renamed.Count > 0)
        {
            var more = renamed.Count > 1 ? $" ほか {renamed.Count - 1} 件" : "";
            notes.Add(new ImportNote(
                ImportNoteLevel.Review, "ユーザー ID",
                $"本人を指定したユーザー ID を、この環境の変換規則に合わせて変えました（{renamed[0].From} → {renamed[0].To}{more}）。"
                + "ログイン後のユーザー ID と合っているか、「権限の確認」で確かめてください。"));
        }

        if (errors.Count == 0)
        {
            var after = current.With(changes);
            // 画面から保存するときと同じ、項目ごとの入力の検査
            foreach (var (setting, value) in typed)
            {
                errors.AddRange(InputErrors(setting, value, after)
                    .Select(x => new ConfigError("", $"{Label(setting, value)}：{x.Message}")));
            }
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

    /// <summary>引き継ぎのなかった版で書き出した権限を、今の決まりに移す。</summary>
    private static IReadOnlyList<PackagedSetting> Upgrade(IReadOnlyList<PackagedSetting> settings)
    {
        try
        {
            var before = new ConfigSnapshot(0, settings.Select(x => new ConfigDocument(x.Type, x.Id, x.Value.GetRawText(), 0)));
            var changes = PermissionMigration.Changes(before);
            return changes.Count == 0
                ? settings
                : [.. before.With(changes).Documents.Select(x => new PackagedSetting(x.Type, x.Id, JsonDocument.Parse(x.Json).RootElement.Clone()))];
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidDataException or NullReferenceException or ArgumentException)
        {
            // 読めない設定は、この後の 1 件ずつの検査で知らせる
            return settings;
        }
    }

    /// <summary>保存する値。種類ごとの形として読めるかも確かめる。</summary>
    private static object ValueOf(PackagedSetting setting, ConfigSnapshot current, List<ImportNote> notes)
    {
        var json = setting.Value.GetRawText();
        switch (setting.Type)
        {
            case ConfigType.Connection:
                // ファイルに暗号化したパスワードが書かれていても使わない（項目名の大文字小文字に関係なく、読んだ後に消す）
                var connection = Deserialize<ConnectionConfig>(json);
                connection = connection with
                {
                    Read = connection.Read is null ? null : connection.Read with { ProtectedPassword = null },
                    Write = connection.Write is null ? null : connection.Write with { ProtectedPassword = null },
                };
                return WithPasswords(connection, current.Find<ConnectionConfig>(ConfigType.Connection, setting.Id)?.Value, notes);
            case ConfigType.Screen:
                // 更新方法は取り込み先の DB で決め直す。ファイルの判定結果は使わない
                var screen = Deserialize<ScreenConfig>(json);
                if (screen.Edit.Enabled)
                {
                    notes.Add(new ImportNote(
                        ImportNoteLevel.Review, $"検索画面「{screen.Name}」",
                        $"検索画面「{screen.Name}」：編集を使うには、接続のパスワードを入力した後、「メニュー」でその検索画面を開いて保存し直してください。"));
                }

                return screen with { Edit = screen.Edit with { Plan = null } };
            case ConfigType.AppSetting when setting.Id == SystemSettings.Key:
                return Deserialize<SystemSettings>(json);
            case ConfigType.AppSetting:
                return JsonDocument.Parse(json).RootElement.Clone();
            case ConfigType.Menu:
                return Deserialize<MenuConfig>(json);
            case ConfigType.UserSource:
                return Deserialize<UserSourceConfig>(json);
            case ConfigType.Group:
                return Deserialize<GroupConfig>(json);
            case ConfigType.AccessRules:
                return Deserialize<AccessRulesConfig>(json);
            case ConfigType.Permissions:
                return Deserialize<PermissionsConfig>(json);
            default:
                throw new NotSupportedException();
        }
    }

    /// <summary>本人を指定したユーザー ID を変換する。</summary>
    private static object WithUserIds(object value, Func<string, string> normalize)
    {
        Subject Of(Subject subject) => subject.Type == SubjectType.User ? subject with { Id = normalize(subject.Id) } : subject;
        return value switch
        {
            AccessRulesConfig x => new AccessRulesConfig([.. x.Rules.Select(r => r with { Subject = Of(r.Subject) })]),
            PermissionsConfig x => new PermissionsConfig([.. x.Entries.Select(e => e with { Subject = Of(e.Subject) })], x.Inherits),
            GroupConfig x => new GroupConfig(x.Name, x.Description, [.. x.Rules.Select(r => r is UserListRule users
                ? new UserListRule([.. users.UserIds.Select(normalize).Distinct(StringComparer.OrdinalIgnoreCase)])
                : r)]),
            _ => value,
        };
    }

    private static IEnumerable<ConfigError> InputErrors(PackagedSetting setting, object value, ConfigSnapshot after)
        => value switch
        {
            SystemSettings system => system.ValidateInput() is { } error ? [error] : [],
            JsonElement => [new ConfigError("", "このシステムでは使わない設定です。")],
            ConnectionConfig connection => ConnectionValidator.ValidateInput(connection),
            MenuConfig menu => MenuValidator.ValidateInput(menu),
            ScreenConfig screen => ScreenValidator.ValidateInput(screen, after),
            UserSourceConfig source => UserSourceValidator.ValidateInput(source, after),
            GroupConfig group => GroupValidator.ValidateInput(
                group,
                UserAttributes.NamesOf(after.Find<UserSourceConfig>(ConfigType.UserSource, UserSourceConfig.Id)?.Value ?? UserSourceConfig.Empty),
                after),
            _ => [],
        };

    private static string Label(PackagedSetting setting, object value)
    {
        var name = value switch
        {
            ConnectionConfig x => x.Name,
            MenuConfig x => x.Name,
            ScreenConfig x => x.Name,
            GroupConfig x => x.Name,
            _ => "",
        };
        var kind = setting.Type switch
        {
            ConfigType.AppSetting => "アプリの設定",
            ConfigType.Connection => "接続",
            ConfigType.Menu => "メニュー",
            ConfigType.UserSource => "ユーザー情報の取得",
            ConfigType.Group => "グループ",
            ConfigType.AccessRules => "利用許可",
            ConfigType.Permissions => "権限",
            ConfigType.Screen => "検索画面",
            _ => setting.Type.ToString(),
        };
        return $"{kind}「{(string.IsNullOrWhiteSpace(name) ? setting.Id : name)}」";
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
