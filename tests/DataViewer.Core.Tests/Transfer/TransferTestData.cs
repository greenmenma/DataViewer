using DataViewer.Core.Configuration;
using DataViewer.Core.Identity;
using DataViewer.Core.Menus;
using DataViewer.Core.Queries;
using DataViewer.Core.Settings;
using DataViewer.Core.Transfer;

namespace DataViewer.Core.Tests.Transfer;

internal static class TransferTestData
{
    public static readonly DateTimeOffset At = new(2026, 12, 23, 1, 2, 3, TimeSpan.Zero);

    public static MenuConfig Menu(string name)
        => new(null, 1, name, "", "#ffffff", "#000000", "builtin:folder", MenuLinkType.Page, "/" + name);

    public static ConnectionConfig Connection(string host, string? password = "secret-1")
        => new("受注DB", DatabaseProvider.SqlServer, host, null, "orders", false, true,
            new ConnectionAccount("reader", password), null);

    public static ConfigSnapshot Snapshot(params (ConfigType Type, string Id, object Value, int Version)[] items)
        => new(7, items.Select(x => new SaveConfig(x.Type, x.Id, x.Value, x.Version - 1).ToDocument(x.Version)));

    public static ConfigSnapshot WithAuthentication(this ConfigSnapshot snapshot)
        => snapshot.With([new SaveConfig(ConfigType.AppSetting, AuthenticationSettings.Key,
            new AuthenticationSettings(AuthenticationMode.EntraId, new UserIdRule(), new EntraIdSettings("t", "c")), 0)]);

    /// <summary>今の設定をそのまま書き出して読み直したもの。</summary>
    public static ImportSource SourceOf(ConfigSnapshot snapshot)
    {
        using var stream = new MemoryStream();
        SettingsPackageJson.Write(SettingsPackageJson.Create(snapshot, [], null, "U1", At), stream);
        stream.Position = 0;
        return new ImportSource(SettingsPackageJson.Read(stream), []);
    }

    public static SystemSettings SystemOf(string name) => new(name);
}
