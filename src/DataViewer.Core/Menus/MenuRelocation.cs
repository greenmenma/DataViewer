using DataViewer.Core.Configuration;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Menus;

/// <summary>
/// 下にあるページと検索画面の URL を、親の URL にそろえる。
/// 下の URL は「親の URL + その先」の形にし、親の部分は親だけで変えられる。
/// </summary>
public static class MenuRelocation
{
    /// <param name="parentPath">最上位なら空。</param>
    public static bool IsUnder(string path, string parentPath)
        => path.Length > parentPath.Length + 1 && path.StartsWith(parentPath + "/", StringComparison.OrdinalIgnoreCase);

    /// <summary>親の URL。最上位なら空。</summary>
    public static string PathOf(MenuTree tree, string? parentId)
        => parentId is not null && tree.Find(parentId) is { } parent ? parent.Value.Target : "";

    /// <summary>親が変わった後の URL。親の URL から始まっていなかったものは、最後の部分だけを残す。</summary>
    public static string Rebase(string path, string oldParent, string newParent)
        => newParent + (IsUnder(path, oldParent) ? path[oldParent.Length..] : path[Math.Max(path.LastIndexOf('/'), 0)..]);

    /// <returns>親の URL から始まっていないときの、誤りの説明。</returns>
    public static string? Validate(string path, string parentPath)
        => IsUnder(path, parentPath) ? null : $"URL は、親の URL「{parentPath}/」から始めてください。";

    /// <summary>親に合わせて決まった URL が、使える URL かを確かめる。</summary>
    /// <returns>使えないときの、誤りの説明。</returns>
    public static string? Validate(SaveConfig change)
    {
        var (name, path) = change.Value switch
        {
            MenuConfig { LinkType: MenuLinkType.Page } menu => (menu.Name, menu.Target),
            ScreenConfig screen => (screen.Name, screen.Path),
            _ => ("", null),
        };
        return path is not null && MenuPath.Validate(path) is { } message
            ? $"「{name}」の URL が「{path}」になるため、変更できません。{message}"
            : null;
    }

    /// <summary>下にあるものの URL の変更。親の URL から始まっていないものは変えない。</summary>
    /// <param name="node">URL を変えるページ。</param>
    public static IEnumerable<SaveConfig> ChangesBelow(ConfigSnapshot snapshot, MenuTree tree, MenuNode node, string newPath)
    {
        var oldPath = node.Value.Target;
        if (node.Value.LinkType != MenuLinkType.Page || oldPath == newPath)
        {
            yield break;
        }

        foreach (var child in tree.Children(node.Id))
        {
            foreach (var change in Move(snapshot, tree, child, oldPath, newPath, onlyUnder: true))
            {
                yield return change;
            }
        }
    }

    /// <summary>1 つの項目を、別の親の下へ移すときの URL の変更。項目自身がページなら、それも含む。</summary>
    public static IEnumerable<SaveConfig> Move(
        ConfigSnapshot snapshot, MenuTree tree, MenuNode node, string oldParent, string newParent, bool onlyUnder = false)
    {
        switch (node.Value.LinkType)
        {
            case MenuLinkType.Page when !onlyUnder || IsUnder(node.Value.Target, oldParent):
                var path = Rebase(node.Value.Target, oldParent, newParent);
                if (path != node.Value.Target)
                {
                    yield return new SaveConfig(ConfigType.Menu, node.Id, node.Value with { Target = path }, node.Version);
                }

                foreach (var change in ChangesBelow(snapshot, tree, node, path))
                {
                    yield return change;
                }

                break;
            // 何か所からもつないでいる画面の URL は、置いてある場所だけで決める
            case MenuLinkType.Screen when tree.Places().GetValueOrDefault(node.Value.Target)?.Id == node.Id
                && snapshot.Find<ScreenConfig>(ConfigType.Screen, node.Value.Target) is { } screen
                && (!onlyUnder || IsUnder(screen.Value.Path, oldParent)):
                var moved = Rebase(screen.Value.Path, oldParent, newParent);
                if (moved != screen.Value.Path)
                {
                    yield return new SaveConfig(ConfigType.Screen, node.Value.Target, screen.Value with { Path = moved }, screen.Version);
                }

                break;
        }
    }
}
