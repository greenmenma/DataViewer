using System.Runtime.CompilerServices;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;

namespace DataViewer.Core.Access;

/// <summary>
/// 権限を引き継ぐ順。検索画面は「画面 → 置いてあるフォルダー → 上のフォルダー → 全体」の順に調べ、
/// 最初に当てはまった設定で決める。
/// </summary>
public sealed class PermissionChain
{
    private static readonly ConditionalWeakTable<ConfigSnapshot, PermissionChain> Cache = [];

    private readonly ConfigSnapshot _snapshot;
    private readonly Dictionary<string, MenuNode> _places;

    private PermissionChain(ConfigSnapshot snapshot)
    {
        _snapshot = snapshot;
        Tree = new MenuTree(snapshot);
        _places = Tree.Places();
    }

    public MenuTree Tree { get; }

    /// <summary>設定の写しは変わらないため、1 つの写しにつき 1 回だけ作る。</summary>
    public static PermissionChain For(ConfigSnapshot snapshot) => Cache.GetValue(snapshot, x => new PermissionChain(x));

    /// <summary>検索画面を置いてあるメニュー。どこにもなければ null。</summary>
    public MenuNode? PlaceOf(string screenId) => _places.GetValueOrDefault(screenId);

    /// <summary>自身から順に、設定を調べる対象。</summary>
    public IEnumerable<Resource> Of(Resource resource)
        => Stops(resource) ? [resource] : Above(resource).Prepend(resource);

    /// <summary>引き継ぐ元を、近い順に返す。自身が引き継ぐかどうかは見ない。</summary>
    public IEnumerable<Resource> Above(Resource resource)
    {
        if (resource.Type == ResourceType.Admin || resource == Resource.Overall)
        {
            yield break;
        }

        var start = resource.Type == ResourceType.Menu ? Tree.Find(resource.Id) : PlaceOf(resource.Id);
        foreach (var folder in start is null ? [] : Tree.PathTo(start).SkipLast(1).Reverse())
        {
            var level = new Resource(ResourceType.Menu, folder.Id);
            yield return level;
            if (Stops(level))
            {
                yield break;
            }
        }

        yield return Resource.Overall;
    }

    private bool Stops(Resource resource)
        => _snapshot.Find<PermissionsConfig>(ConfigType.Permissions, resource.Key)?.Value.Inherits == false;
}
