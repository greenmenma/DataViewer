using DataViewer.Core.Configuration;

namespace DataViewer.Core.Access;

/// <summary>メニューや検索画面と、それに設定した権限を一緒に消す。</summary>
public static class ResourceDeletion
{
    public static IEnumerable<ConfigChange> Changes(ConfigSnapshot snapshot, Resource resource, int version)
    {
        yield return new DeleteConfig(TypeOf(resource.Type), resource.Id, version);
        if (snapshot.Find<PermissionsConfig>(ConfigType.Permissions, resource.Key) is { } permissions)
        {
            yield return new DeleteConfig(ConfigType.Permissions, resource.Key, permissions.Version);
        }
    }

    /// <summary>その設定に権限を付けられるなら、権限の対象。</summary>
    public static Resource? ResourceOf(ConfigType type, string id) => type switch
    {
        ConfigType.Menu => new(ResourceType.Menu, id),
        ConfigType.Screen => new(ResourceType.Screen, id),
        _ => null,
    };

    private static ConfigType TypeOf(ResourceType type) => type switch
    {
        ResourceType.Menu => ConfigType.Menu,
        ResourceType.Screen => ConfigType.Screen,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };
}
