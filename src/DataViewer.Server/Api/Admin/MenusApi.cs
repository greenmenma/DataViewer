using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Settings;
using DataViewer.Infrastructure.Storage;
using DataViewer.Server.Authentication;

namespace DataViewer.Server.Api.Admin;

/// <param name="ParentId">追加するときだけ使う。移動は /position で行う。</param>
public sealed record MenuInput(
    string? ParentId, string? Name, string? Description, string? BackColor, string? ForeColor, string? IconId,
    MenuLinkType LinkType, string? Target);

public sealed record MenuPositionInput(string? ParentId, int Index, int Version);

public static class MenusApi
{
    public static void Map(IEndpointRouteBuilder admin)
    {
        var group = admin.MapGroup("/menus");

        group.MapGet("/", async (IConfigStore store, CancellationToken ct) =>
            new MenuTree(await store.GetSnapshotAsync(ct)).All
                .OrderBy(x => x.Value.SortOrder)
                .Select(x => new VersionedItem<MenuConfig>(x.Id, x.Value, x.Version)));

        group.MapPost("/", async (NewItem<MenuInput> body, IConfigStore store, Func<AppDbContext> open,
            ICurrentUser user, CancellationToken ct) =>
        {
            var tree = new MenuTree(await store.GetSnapshotAsync(ct));
            var order = tree.Children(body.Value.ParentId).Select(x => x.Value.SortOrder + 1).DefaultIfEmpty(0).Max();
            var menu = await ToConfigAsync(body.Value, body.Value.ParentId, order, open, ct);
            return await SaveAsync(Guid.CreateVersion7().ToString(), menu, 0, store, user, ct);
        });

        group.MapPut("/{id}", async (string id, VersionedInput<MenuInput> body, IConfigStore store,
            Func<AppDbContext> open, ICurrentUser user, CancellationToken ct) =>
        {
            var current = new MenuTree(await store.GetSnapshotAsync(ct)).Find(id) ?? throw new SettingsConflictException(id);
            var menu = await ToConfigAsync(body.Value, current.Value.ParentId, current.Value.SortOrder, open, ct);
            return await SaveAsync(id, menu, body.Version, store, user, ct);
        });

        group.MapPut("/{id}/position", async (
            string id, MenuPositionInput body, IConfigStore store, ICurrentUser user, CancellationToken ct) =>
        {
            var tree = new MenuTree(await store.GetSnapshotAsync(ct));
            var moved = tree.Find(id);
            if (moved is null || moved.Version != body.Version)
            {
                throw new SettingsConflictException(id);
            }

            var siblings = tree.Children(body.ParentId).Where(x => x.Id != id).ToList();
            siblings.Insert(Math.Clamp(body.Index, 0, siblings.Count), moved);
            // 並び順の番号が変わるものだけを保存する
            var changes = siblings
                .Select((x, i) => (Node: x, Value: x.Value with { ParentId = body.ParentId, SortOrder = i }))
                .Where(x => x.Value != x.Node.Value)
                .Select(x => new SaveConfig(ConfigType.Menu, x.Node.Id, x.Value, x.Node.Version))
                .ToList();
            if (changes.Count > 0)
            {
                await store.ApplyAsync(changes, user.UserId, ct);
            }

            return Results.Ok();
        });

        group.MapDelete("/{id}", async (
            string id, int version, IConfigStore store, ICurrentUser user, CancellationToken ct) =>
        {
            var snapshot = await store.GetSnapshotAsync(ct);
            var tree = new MenuTree(snapshot);
            var target = tree.Find(id);
            if (target is null || target.Version != version)
            {
                throw new SettingsConflictException(id);
            }

            var changes = new List<ConfigChange>();
            foreach (var node in tree.Subtree(target))
            {
                changes.Add(new DeleteConfig(ConfigType.Menu, node.Id, node.Version));
                var key = new Resource(ResourceType.Menu, node.Id).Key;
                if (snapshot.Find<PermissionsConfig>(ConfigType.Permissions, key) is { } permissions)
                {
                    changes.Add(new DeleteConfig(ConfigType.Permissions, key, permissions.Version));
                }
            }

            await store.ApplyAsync(changes, user.UserId, ct);
            return Results.NoContent();
        });
    }

    private static async Task<MenuConfig> ToConfigAsync(
        MenuInput input, string? parentId, int order, Func<AppDbContext> open, CancellationToken ct)
    {
        var target = input.Target ?? "";
        var menu = new MenuConfig(
            parentId, order, input.Name?.Trim() ?? "", input.Description?.Trim() ?? "", input.BackColor ?? "",
            input.ForeColor ?? "", input.IconId ?? "", input.LinkType,
            input.LinkType == MenuLinkType.Page ? MenuPath.Normalize(target) : target.Trim());
        var errors = MenuValidator.ValidateInput(menu).ToList();
        if (errors.Count == 0 && !await IconsApi.ExistsAsync(menu.IconId, open, ct))
        {
            errors.Add(new("iconId", "選んだ画像は削除されています。アイコンを選び直してください。"));
        }

        return errors.Count == 0 ? menu : throw new ConfigValidationException(errors);
    }

    private static async Task<IResult> SaveAsync(
        string id, MenuConfig menu, int version, IConfigStore store, ICurrentUser user, CancellationToken ct)
    {
        var after = await store.ApplyAsync([new SaveConfig(ConfigType.Menu, id, menu, version)], user.UserId, ct);
        var saved = after.Find<MenuConfig>(ConfigType.Menu, id)!;
        return Results.Ok(new VersionedItem<MenuConfig>(id, saved.Value, saved.Version));
    }
}
