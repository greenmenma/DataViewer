using DataViewer.Core.Configuration;

namespace DataViewer.Core.Menus;

public sealed record MenuNode(string Id, MenuConfig Value, int Version);

/// <summary>メニューの親子関係をたどる。</summary>
public sealed class MenuTree
{
    private readonly Dictionary<string, MenuNode> _nodes;
    private readonly ILookup<string, MenuNode> _children;

    public MenuTree(ConfigSnapshot snapshot)
    {
        _nodes = snapshot.All<MenuConfig>(ConfigType.Menu)
            .ToDictionary(x => x.Key, x => new MenuNode(x.Key, x.Value.Value, x.Value.Version));
        _children = _nodes.Values
            .OrderBy(x => x.Value.SortOrder).ThenBy(x => x.Id, StringComparer.Ordinal)
            .ToLookup(x => x.Value.ParentId ?? "");
    }

    public IEnumerable<MenuNode> All => _nodes.Values;

    public MenuNode? Find(string id) => _nodes.GetValueOrDefault(id);

    /// <summary>URL に対応するページ。大文字と小文字は区別しない。</summary>
    public MenuNode? FindPage(string path)
        => _nodes.Values.FirstOrDefault(x => x.Value.LinkType == MenuLinkType.Page
            && x.Value.Target.Equals(path, StringComparison.OrdinalIgnoreCase));

    /// <param name="parentId">最上位なら null。</param>
    public IEnumerable<MenuNode> Children(string? parentId) => _children[parentId ?? ""];

    /// <summary>自身と、その下にあるすべて。</summary>
    public IEnumerable<MenuNode> Subtree(MenuNode node)
        => Children(node.Id).SelectMany(Subtree).Prepend(node);

    /// <summary>
    /// 検索画面ごとの、置いてある場所。何か所からもつないでいるときは、並び順で最初のものにする。
    /// URL の親と、権限を引き継ぐフォルダーは、この場所で決まる。
    /// </summary>
    public Dictionary<string, MenuNode> Places()
    {
        var places = new Dictionary<string, MenuNode>();
        // 親をたどれないメニューがあっても止まらないよう、最上位から順に見る
        foreach (var node in Children(null).SelectMany(Subtree).Where(x => x.Value.LinkType == MenuLinkType.Screen))
        {
            places.TryAdd(node.Value.Target, node);
        }

        return places;
    }

    /// <summary>最上位から自身までの道筋。</summary>
    public IReadOnlyList<MenuNode> PathTo(MenuNode node)
    {
        var path = new List<MenuNode>();
        for (var current = node; current is not null && !path.Contains(current); current = Find(current.Value.ParentId ?? ""))
        {
            path.Insert(0, current);
        }

        return path;
    }

    /// <summary>親をたどると自分に戻る。</summary>
    public bool IsInCycle(MenuNode node)
        => PathTo(node)[0].Value.ParentId is { } top && Find(top) is not null;
}
