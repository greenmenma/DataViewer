using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Access;

/// <summary>削除する前に、その設定を使っている場所を調べる。</summary>
public static class ConfigUsage
{
    public static IReadOnlyList<string> OfConnection(ConfigSnapshot snapshot, string id)
    {
        List<string> users =
        [
            .. Groups(snapshot, x => x is SqlPerUserRule a && a.ConnectionId == id || x is SqlListRule b && b.ConnectionId == id),
            .. Screens(snapshot).Where(x => x.ConnectionId == id || x.Columns.Any(c => c.Display?.ConnectionId == id)).Select(x => $"検索画面「{x.Name}」"),
        ];
        var source = snapshot.Find<UserSourceConfig>(ConfigType.UserSource, UserSourceConfig.Id)?.Value;
        return source?.Items.Any(x => x.ConnectionId == id) == true ? [.. users, "ユーザー情報"] : users;
    }

    public static IReadOnlyList<string> OfGroup(ConfigSnapshot snapshot, string id)
    {
        bool IsTarget(Subject x) => x.Type == SubjectType.Group && x.Id == id;

        var users = new List<string>(Groups(snapshot, x => x is NestedGroupRule nested && nested.GroupIds.Contains(id)));
        if (snapshot.Find<AccessRulesConfig>(ConfigType.AccessRules, AccessRulesConfig.Id)?.Value.Rules.Any(x => IsTarget(x.Subject)) == true)
        {
            users.Add("利用許可");
        }

        users.AddRange(Screens(snapshot).Where(x => x.Restrictions.Any(r => r.GroupId == id))
            .Select(x => $"検索画面「{x.Name}」の列と行の制限"));
        users.AddRange(snapshot.All<PermissionsConfig>(ConfigType.Permissions)
            .Where(x => x.Value.Value.Entries.Any(e => IsTarget(e.Subject)))
            .Select(x => $"{LabelOf(snapshot, Resource.Parse(x.Key))}の権限"));
        return users;
    }

    public static IReadOnlyList<string> OfScreen(ConfigSnapshot snapshot, string id)
        => [.. snapshot.All<MenuConfig>(ConfigType.Menu).Values.Select(x => x.Value)
            .Where(x => x.LinkType == MenuLinkType.Screen && x.Target == id).Select(x => $"メニュー「{x.Name}」")];

    /// <summary>権限の対象の、画面に出す名前。</summary>
    public static string LabelOf(ConfigSnapshot snapshot, Resource? resource) => resource switch
    {
        { Type: ResourceType.Menu, Id: Resource.All } => "「すべてのメニュー」",
        { Type: ResourceType.Menu } => $"メニュー「{snapshot.Find<MenuConfig>(ConfigType.Menu, resource.Id)?.Value.Name ?? resource.Id}」",
        { Type: ResourceType.Screen, Id: Resource.All } => "「全体」",
        { Type: ResourceType.Admin } => "「設定画面の利用」",
        _ => $"検索画面「{snapshot.Find<ScreenConfig>(ConfigType.Screen, resource?.Id ?? "")?.Value.Name ?? resource?.Id}」",
    };

    private static IEnumerable<ScreenConfig> Screens(ConfigSnapshot snapshot)
        => snapshot.All<ScreenConfig>(ConfigType.Screen).Values.Select(x => x.Value);

    private static List<string> Groups(ConfigSnapshot snapshot, Func<GroupRule, bool> uses)
        => [.. snapshot.All<GroupConfig>(ConfigType.Group).Values
            .Where(x => x.Value.Rules.Any(uses)).Select(x => $"グループ「{x.Value.Name}」")];
}
