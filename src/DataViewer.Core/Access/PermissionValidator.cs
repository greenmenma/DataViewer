using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Access;

/// <summary>利用許可と権限の、対象と相手を確かめる。</summary>
public sealed class PermissionValidator : IConfigValidator
{
    public IEnumerable<ConfigError> Validate(ConfigSnapshot after)
    {
        var rules = after.Find<AccessRulesConfig>(ConfigType.AccessRules, AccessRulesConfig.Id)?.Value.Rules ?? [];
        if (CheckSubjects(rules.Select(x => x.Subject), rules.Select(x => (x.Subject, default(Right))), after) is { } error)
        {
            yield return new("rules", error);
        }

        foreach (var (key, stored) in after.All<PermissionsConfig>(ConfigType.Permissions))
        {
            var entries = stored.Value.Entries;
            if (Resource.Parse(key) is not { } resource || !Exists(resource, after))
            {
                yield return new("resource", "権限を設定する対象が見つかりません。");
                continue;
            }

            if (resource.Type == ResourceType.Admin && entries.Any(x => x.Right != Right.View))
            {
                yield return new("entries", "設定画面に設定できるのは、利用するかどうかだけです。");
            }

            if (CheckSubjects(entries.Select(x => x.Subject), entries.Select(x => (x.Subject, x.Right)), after) is { } message)
            {
                yield return new("entries", message);
            }
        }
    }

    private static bool Exists(Resource resource, ConfigSnapshot after)
        // 「すべてのメニュー」は全体にまとめたため、もう使わない
        => (resource.Id == Resource.All && resource.Type != ResourceType.Menu)
            || (resource.Type == ResourceType.Menu && after.Find<MenuConfig>(ConfigType.Menu, resource.Id) is not null)
            || (resource.Type == ResourceType.Screen && after.Find<ScreenConfig>(ConfigType.Screen, resource.Id) is not null);

    private static string? CheckSubjects(
        IEnumerable<Subject> subjects, IEnumerable<(Subject Subject, Right Right)> keys, ConfigSnapshot after)
    {
        foreach (var subject in subjects)
        {
            if (string.IsNullOrWhiteSpace(subject?.Id))
            {
                return "相手のユーザー ID かグループを指定してください。";
            }

            if (subject.Type == SubjectType.Group && after.Find<GroupConfig>(ConfigType.Group, subject.Id) is null)
            {
                return "存在しないグループが含まれています。";
            }
        }

        return keys.GroupBy(x => (x.Subject.Type, x.Subject.Id.ToUpperInvariant(), x.Right)).Any(x => x.Count() > 1)
            ? "同じ相手が重複しています。"
            : null;
    }
}
