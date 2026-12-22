using System.Collections.Concurrent;
using System.Text.Json;
using DataViewer.Core.Settings;

namespace DataViewer.Core.Configuration;

/// <summary>設定の種類。名前は DB に保存するため変えない。</summary>
public enum ConfigType
{
    AppSetting,
    Connection,
    Menu,
    UserSource,
    Group,
    AccessRules,
    Permissions,
    Screen,
}

/// <summary>保存されている形のままの設定 1 件。</summary>
public sealed record ConfigDocument(ConfigType Type, string Id, string Json, int Version);

/// <summary>ある時点の全設定の写し。変わらないので、どこからでも安全に読める。</summary>
public sealed class ConfigSnapshot
{
    private readonly Dictionary<(ConfigType Type, string Id), ConfigDocument> _documents;
    private readonly ConcurrentDictionary<(ConfigType, string, Type), object> _values = new();

    public ConfigSnapshot(long revision, IEnumerable<ConfigDocument> documents)
    {
        Revision = revision;
        _documents = documents.ToDictionary(x => (x.Type, x.Id));
    }

    public static ConfigSnapshot Empty { get; } = new(0, []);

    /// <summary>設定を保存するたびに変わる番号。</summary>
    public long Revision { get; }

    public IReadOnlyCollection<ConfigDocument> Documents => _documents.Values;

    public StoredSetting<T>? Find<T>(ConfigType type, string id) where T : class
        => _documents.TryGetValue((type, id), out var document)
            ? (StoredSetting<T>)_values.GetOrAdd((type, id, typeof(T)), _ => Read<T>(document))
            : null;

    public IReadOnlyDictionary<string, StoredSetting<T>> All<T>(ConfigType type) where T : class
        => _documents.Keys
            .Where(x => x.Type == type)
            .ToDictionary(x => x.Id, x => Find<T>(type, x.Id)!, StringComparer.Ordinal);

    /// <summary>変更を保存した後の写しを作る。保存はしない。</summary>
    public ConfigSnapshot With(IEnumerable<ConfigChange> changes)
    {
        var after = new Dictionary<(ConfigType, string), ConfigDocument>(_documents);
        foreach (var change in changes)
        {
            switch (change)
            {
                case SaveConfig save:
                    after[(save.Type, save.Id)] = save.ToDocument(save.ExpectedVersion + 1);
                    break;
                case DeleteConfig:
                    after.Remove((change.Type, change.Id));
                    break;
            }
        }

        return new ConfigSnapshot(Revision, after.Values);
    }

    private static StoredSetting<T> Read<T>(ConfigDocument document) where T : class
        => new(
            JsonSerializer.Deserialize<T>(document.Json, ConfigJson.Options)
                ?? throw new InvalidDataException($"設定「{document.Type}:{document.Id}」の内容が空です。"),
            document.Version);
}
