using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using Microsoft.Extensions.DependencyInjection;

namespace DataViewer.Integration.Tests;

/// <summary>利用者 U1 としてログインし、設定を直接保存して確かめるテストの土台。</summary>
public abstract class MenuTestBase : IDisposable
{
    protected static readonly Subject U1 = new(SubjectType.User, "U1");

    protected MenuTestBase(string userId)
    {
        App = TestApp.SignedInAs(userId, "admin");
        Client = App.CreateClient();
    }

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected TestApp App { get; }

    protected HttpClient Client { get; }

    public void Dispose()
    {
        App.Dispose();
        GC.SuppressFinalize(this);
    }

    protected Task<ConfigSnapshot> SaveAsync(params ConfigChange[] changes)
        => App.Services.GetRequiredService<IConfigStore>().ApplyAsync(changes, "admin", Ct);

    protected ValueTask<ConfigSnapshot> SnapshotAsync()
        => App.Services.GetRequiredService<IConfigStore>().GetSnapshotAsync(Ct);

    protected static SaveConfig Menu(
        string id, string? parent, string name, string target, int order = 0, MenuLinkType type = MenuLinkType.Page)
        => new(ConfigType.Menu, id, new MenuConfig(parent, order, name, $"{name}の説明", "#2F7D5B", "#FFFFFF", "builtin:folder", type, target), 0);

    protected static SaveConfig AllowAccess(Subject subject)
        => new(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig([new(subject, Effect.Allow)]), 0);

    protected static SaveConfig View(string menuId, Effect effect, Subject? subject = null)
        => new(ConfigType.Permissions, new Resource(ResourceType.Menu, menuId).Key,
            new PermissionsConfig([new(subject ?? U1, Right.View, effect)]), 0);
}
