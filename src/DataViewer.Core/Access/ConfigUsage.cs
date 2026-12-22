using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;

namespace DataViewer.Core.Access;

/// <summary>削除する前に、その設定を使っている場所を調べる。</summary>
public static class ConfigUsage
{
    public static IReadOnlyList<string> OfConnection(ConfigSnapshot snapshot, string id)
    {
        var users = Groups(snapshot, x => x is SqlPerUserRule a && a.ConnectionId == id || x is SqlListRule b && b.ConnectionId == id);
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

        users.AddRange(snapshot.All<PermissionsConfig>(ConfigType.Permissions)
            .Where(x => x.Value.Value.Entries.Any(e => IsTarget(e.Subject)))
            .Select(x => $"{LabelOf(snapshot, Resource.Parse(x.Key))}の権限"));
        return users;
    }

    /// <summary>権限の対象の、画面に出す名前。</summary>
    public static string LabelOf(ConfigSnapshot snapshot, Resource? resource) => resource switch
    {
        { Type: ResourceType.Menu, Id: Resource.All } => "「すべてのメニュー」",
        { Type: ResourceType.Menu } => $"メニュー「{snapshot.Find<MenuConfig>(ConfigType.Menu, resource.Id)?.Value.Name ?? resource.Id}」",
        { Type: ResourceType.Screen, Id: Resource.All } => "「すべての検索画面」",
        { Type: ResourceType.Admin } => "「設定画面の利用」",
        _ => "この検索画面",
    };

    private static List<string> Groups(ConfigSnapshot snapshot, Func<GroupRule, bool> uses)
        => [.. snapshot.All<GroupConfig>(ConfigType.Group).Values
            .Where(x => x.Value.Rules.Any(uses)).Select(x => $"グループ「{x.Value.Name}」")];
}
