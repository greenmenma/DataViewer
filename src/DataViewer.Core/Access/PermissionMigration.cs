using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Access;

/// <summary>
/// フォルダーから検索画面へ引き継がなかった版の権限を、引き継ぐ決まりに移す。
/// 引き継ぐと見える範囲が変わるものは「引き継がない」にして、それまで効いていた設定をその対象に書き写す。
/// 書き写しで順番の違いを表せないときは、必ず見えない側に倒す。
/// </summary>
public static class PermissionMigration
{
    /// <summary>履歴に残す「変更した人」。</summary>
    public const string ChangedBy = "システム（権限の移行）";

    private static readonly string AllMenus = new Resource(ResourceType.Menu, Resource.All).Key;

    /// <returns>移すものがなければ空。</returns>
    public static IReadOnlyList<ConfigChange> Changes(ConfigSnapshot snapshot)
    {
        var stored = snapshot.All<PermissionsConfig>(ConfigType.Permissions);
        if (stored.Values.All(x => x.Value.Inherits is not null))
        {
            return [];
        }

        IReadOnlyList<PermissionEntry> EntriesOf(string key) => stored.GetValueOrDefault(key)?.Value.Entries ?? [];

        var tree = new MenuTree(snapshot);
        var after = stored.Where(x => x.Key != AllMenus)
            .ToDictionary(x => x.Key, x => new PermissionsConfig(x.Value.Value.Entries, x.Value.Value.Inherits ?? true));

        // これまでの「すべてのメニュー」が全体と違うなら、最上位のメニューに書き写して、そこで止める
        var (menus, overall) = (EntriesOf(AllMenus), EntriesOf(Resource.Overall.Key));
        if (!IsSameView(menus, overall))
        {
            foreach (var top in tree.Children(null))
            {
                var key = new Resource(ResourceType.Menu, top.Id).Key;
                after[key] = new PermissionsConfig(Merge(EntriesOf(key), menus), Inherits: false);
            }
        }

        // これまでの検索画面は、フォルダーの設定に関わらなかった。フォルダーに設定があるなら、引き継がないようにする
        var places = tree.Places();
        foreach (var id in snapshot.All<ScreenConfig>(ConfigType.Screen).Keys)
        {
            var folders = places.TryGetValue(id, out var place) ? tree.PathTo(place).SkipLast(1) : [];
            if (folders.Any(x => after.TryGetValue(new Resource(ResourceType.Menu, x.Id).Key, out var folder)
                && (folder.Entries.Count > 0 || folder.Inherits == false)))
            {
                var key = new Resource(ResourceType.Screen, id).Key;
                after[key] = new PermissionsConfig(Merge(EntriesOf(key), overall), Inherits: false);
            }
        }

        var changes = after
            .Where(x => stored.GetValueOrDefault(x.Key)?.Value is not { } before
                || before.Inherits != x.Value.Inherits || !before.Entries.SequenceEqual(x.Value.Entries))
            .Select(ConfigChange (x) => new SaveConfig(
                ConfigType.Permissions, x.Key, x.Value, stored.GetValueOrDefault(x.Key)?.Version ?? 0));
        return stored.TryGetValue(AllMenus, out var removed)
            ? [.. changes, new DeleteConfig(ConfigType.Permissions, AllMenus, removed.Version)]
            : [.. changes];
    }

    /// <summary>「先に upper、決まらなければ lower」の 2 段階を、見える範囲を広げずに 1 段階にまとめる。</summary>
    private static IReadOnlyList<PermissionEntry> Merge(IReadOnlyList<PermissionEntry> upper, IReadOnlyList<PermissionEntry> lower)
    {
        bool IsKept(PermissionEntry entry)
        {
            var same = upper.Where(x => x.Right == entry.Right).ToList();
            if (same.Any(x => IsSame(x.Subject, entry.Subject)))
            {
                return false;
            }

            // 本人への許可はグループへの拒否より優先されるため、写すと上の段階の拒否が効かなくなる
            return entry is not { Effect: Effect.Allow, Subject.Type: SubjectType.User }
                || !same.Any(x => x is { Effect: Effect.Deny, Subject.Type: SubjectType.Group });
        }

        return [.. upper, .. lower.Where(IsKept)];
    }

    private static bool IsSameView(IReadOnlyList<PermissionEntry> a, IReadOnlyList<PermissionEntry> b)
    {
        static HashSet<(SubjectType, string, Effect)> Keys(IReadOnlyList<PermissionEntry> entries)
            => [.. entries.Where(x => x.Right == Right.View).Select(x => (x.Subject.Type, x.Subject.Id.ToUpperInvariant(), x.Effect))];

        return Keys(a).SetEquals(Keys(b));
    }

    private static bool IsSame(Subject a, Subject b)
        => a.Type == b.Type && a.Id.Equals(b.Id, StringComparison.OrdinalIgnoreCase);
}
