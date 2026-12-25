using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Tests;

/// <summary>引き継ぎのなかった版の権限を移しても、見える範囲を広げない。</summary>
public sealed class PermissionMigrationTests
{
    private static readonly Subject[] Subjects =
        [new(SubjectType.User, "U1"), new(SubjectType.Group, "a"), new(SubjectType.Group, "b"), new(SubjectType.Group, "c")];

    private static readonly string[] Targets =
        ["Menu:*", "Screen:*", "Menu:top", "Menu:sub", "Menu:link", "Menu:side", "Screen:in", "Screen:out", "Screen:none"];

    private static SaveConfig Menu(string id, string? parent, MenuLinkType type, string target)
        => new(ConfigType.Menu, id, new MenuConfig(parent, 0, id, "", "", "", "", type, target), 0);

    private static SaveConfig Screen(string id)
        => new(ConfigType.Screen, id, new ScreenConfig(id, "/" + id, "c", new(SourceMode.Table), []), 0);

    private static ConfigSnapshot Snapshot(IEnumerable<(string Key, PermissionEntry[] Entries)> permissions)
        => ConfigSnapshot.Empty.With(
        [
            new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig([new(Subjects[0], Effect.Allow)]), 0),
            Menu("top", null, MenuLinkType.Page, "/top"), Menu("sub", "top", MenuLinkType.Page, "/top/sub"),
            Menu("link", "sub", MenuLinkType.Screen, "in"), Menu("side", null, MenuLinkType.Screen, "out"),
            Screen("in"), Screen("out"), Screen("none"),
            .. permissions.Select(x => new SaveConfig(ConfigType.Permissions, x.Key, new PermissionsConfig(x.Entries), 0)),
        ]);

    /// <summary>a に所属し、b は判定できず、c に所属しない人。</summary>
    private static UserAccess Access(ConfigSnapshot snapshot) => new(
        new UserProfile("U1", "", "", new Dictionary<string, string?>(), true),
        [new("a", Membership.Member, ""), new("b", Membership.Unknown, ""), new("c", Membership.NotMember, "")], snapshot, false);

    /// <summary>
    /// 移す前の版で見えていたか。判定できないグループ b は、所属していてもいなくても見えていた場合だけ、見えていたとする
    /// （どちらでも見えていたなら、移した後に見えても範囲は広がっていない）。
    /// </summary>
    private static bool Before(Dictionary<string, PermissionEntry[]> permissions, Right right, params string[] levels)
        => Before(permissions, right, levels, ["U1", "a"]) && Before(permissions, right, levels, ["U1", "a", "b"]);

    private static bool Before(Dictionary<string, PermissionEntry[]> permissions, Right right, string[] levels, string[] mine)
    {
        foreach (var level in levels)
        {
            var entries = permissions.GetValueOrDefault(level)?.Where(x => x.Right == right && mine.Contains(x.Subject.Id)).ToList() ?? [];
            foreach (var type in new[] { SubjectType.User, SubjectType.Group })
            {
                var same = entries.Where(x => x.Subject.Type == type).ToList();
                if (same.Count > 0)
                {
                    return same.All(x => x.Effect == Effect.Allow);
                }
            }
        }

        return false;
    }

    [Fact]
    public void どんな組み合わせでも見える範囲を広げない()
    {
        var random = new Random(20261224);
        for (var round = 0; round < 20_000; round++)
        {
            var permissions = new Dictionary<string, PermissionEntry[]>();
            foreach (var target in Targets.Where(_ => random.Next(3) == 0))
            {
                Right[] rights = target.StartsWith("Screen", StringComparison.Ordinal) ? [Right.View, Right.Edit] : [Right.View];
                permissions[target] = [.. rights.SelectMany(r => Subjects.Where(_ => random.Next(3) == 0)
                    .Select(s => new PermissionEntry(s, r, (Effect)random.Next(2))))];
            }

            var before = Snapshot(permissions.Select(x => (x.Key, x.Value)));
            var after = before.With(PermissionMigration.Changes(before));
            var access = Access(after);
            var message = string.Join(" / ", permissions.Select(x => $"{x.Key}: {string.Join(", ", x.Value.Select(e => $"{e.Subject.Id} {e.Right} {e.Effect}"))}"));

            foreach (var id in new[] { "in", "out", "none" })
            {
                var canView = Before(permissions, Right.View, $"Screen:{id}", "Screen:*");
                Check(canView, access.Can(new(ResourceType.Screen, id), Right.View), $"Screen:{id}");
                Check(canView && Before(permissions, Right.Edit, $"Screen:{id}", "Screen:*"),
                    access.Can(new(ResourceType.Screen, id), Right.Edit), $"Screen:{id} 編集");
            }

            Check(Before(permissions, Right.View, "Menu:top", "Menu:*"), access.Can(new(ResourceType.Menu, "top"), Right.View), "Menu:top");
            Check(Before(permissions, Right.View, "Menu:sub", "Menu:top", "Menu:*"), access.Can(new(ResourceType.Menu, "sub"), Right.View), "Menu:sub");

            // 移すのは 1 回だけ
            Assert.Empty(PermissionMigration.Changes(after));
            Assert.Empty(new PermissionValidator().Validate(after.With(Subjects.Skip(1)
                .Select(x => new SaveConfig(ConfigType.Group, x.Id, new GroupConfig(x.Id, "", []), 0)))));

            void Check(bool was, Decision now, string target)
                => Assert.False(!was && now.IsAllowed, $"{target} が見えるようになった（{now.Reason}）：{message}");
        }
    }

    [Fact]
    public void よくある設定では見える範囲も変わらない()
    {
        static PermissionEntry[] View(string group, Effect effect = Effect.Allow) => [new(new(SubjectType.Group, group), Right.View, effect)];

        // 全員にメニューを見せ、検索画面は 1 つだけ許可
        var one = Snapshot([("Menu:*", View("a")), ("Screen:in", View("a"))]);
        var after = Access(one.With(PermissionMigration.Changes(one)));
        Assert.True(after.Can(new(ResourceType.Menu, "sub"), Right.View).IsAllowed);
        Assert.True(after.Can(new(ResourceType.Screen, "in"), Right.View).IsAllowed);
        Assert.False(after.Can(new(ResourceType.Screen, "out"), Right.View).IsAllowed);

        // 全員にすべてを許可していたなら、引き継ぐ形のまま
        var all = Snapshot([("Menu:*", View("a")), ("Screen:*", View("a"))]);
        var changes = PermissionMigration.Changes(all);
        Assert.All(all.With(changes).All<PermissionsConfig>(ConfigType.Permissions).Values, x => Assert.True(x.Value.Inherits));
        Assert.True(Access(all.With(changes)).Can(new(ResourceType.Screen, "in"), Right.View).IsAllowed);
    }
}
