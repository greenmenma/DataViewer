using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Screens;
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
            var snapshot = await store.GetSnapshotAsync(ct);
            var tree = new MenuTree(snapshot);
            var order = tree.Children(body.Value.ParentId).Select(x => x.Value.SortOrder + 1).DefaultIfEmpty(0).Max();
            var menu = await ToConfigAsync(body.Value, body.Value.ParentId, order, open, ct);
            var parentPath = MenuRelocation.PathOf(tree, menu.ParentId);
            if (menu.LinkType == MenuLinkType.Page)
            {
                CheckPath(menu.Target, parentPath);
            }

            // まだどこにも置いていない検索画面なら、置いた場所の URL にそろえる
            var related = new List<SaveConfig>();
            if (menu.LinkType == MenuLinkType.Screen && !tree.Places().ContainsKey(menu.Target)
                && snapshot.Find<ScreenConfig>(ConfigType.Screen, menu.Target) is { } screen
                && !MenuRelocation.IsUnder(screen.Value.Path, parentPath))
            {
                related.Add(new SaveConfig(ConfigType.Screen, menu.Target,
                    screen.Value with { Path = MenuRelocation.Rebase(screen.Value.Path, "", parentPath) }, screen.Version));
            }

            CheckMoved(related);
            return await SaveAsync(Guid.CreateVersion7().ToString(), menu, 0, related, store, user, ct);
        });

        group.MapPut("/{id}", async (string id, VersionedInput<MenuInput> body, IConfigStore store,
            Func<AppDbContext> open, ICurrentUser user, CancellationToken ct) =>
        {
            var snapshot = await store.GetSnapshotAsync(ct);
            var tree = new MenuTree(snapshot);
            var current = tree.Find(id) ?? throw new SettingsConflictException(id);
            var menu = await ToConfigAsync(body.Value, current.Value.ParentId, current.Value.SortOrder, open, ct);
            if (menu.LinkType == MenuLinkType.Page && menu.Target != current.Value.Target)
            {
                CheckPath(menu.Target, MenuRelocation.PathOf(tree, menu.ParentId));
            }

            var related = menu.LinkType == MenuLinkType.Page
                ? MenuRelocation.ChangesBelow(snapshot, tree, current, menu.Target).ToList()
                : [];
            CheckMoved(related);
            return await SaveAsync(id, menu, body.Version, related, store, user, ct);
        });

        group.MapPut("/{id}/position", async (
            string id, MenuPositionInput body, IConfigStore store, ICurrentUser user, CancellationToken ct) =>
        {
            var snapshot = await store.GetSnapshotAsync(ct);
            var tree = new MenuTree(snapshot);
            var moved = tree.Find(id);
            if (moved is null || moved.Version != body.Version)
            {
                throw new SettingsConflictException(id);
            }

            var siblings = tree.Children(body.ParentId).Where(x => x.Id != id).ToList();
            siblings.Insert(Math.Clamp(body.Index, 0, siblings.Count), moved);
            // 並び順の番号が変わるものと、親が変わって URL が変わるものだけを保存する
            var changes = siblings
                .Select((x, i) => (Node: x, Value: x.Value with { ParentId = body.ParentId, SortOrder = i }))
                .Where(x => x.Value != x.Node.Value)
                .ToDictionary(x => (ConfigType.Menu, x.Node.Id), x => new SaveConfig(ConfigType.Menu, x.Node.Id, x.Value, x.Node.Version));
            // 自分の下へは移動できない（検査で断る）。たどると終わらないため、URL は計算しない
            if (moved.Value.ParentId != body.ParentId && tree.Subtree(moved).All(x => x.Id != body.ParentId))
            {
                var relocated = MenuRelocation.Move(snapshot, tree, moved,
                    MenuRelocation.PathOf(tree, moved.Value.ParentId), MenuRelocation.PathOf(tree, body.ParentId)).ToList();
                CheckMoved(relocated);
                foreach (var change in relocated)
                {
                    var key = (change.Type, change.Id);
                    changes[key] = changes.TryGetValue(key, out var order) && order.Value is MenuConfig placed
                        ? order with { Value = placed with { Target = ((MenuConfig)change.Value).Target } }
                        : change;
                }
            }

            if (changes.Count > 0)
            {
                await store.ApplyAsync([.. changes.Values], user.UserId, ct);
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

            var removed = tree.Subtree(target).ToList();
            var changes = removed
                .SelectMany(x => ResourceDeletion.Changes(snapshot, new(ResourceType.Menu, x.Id), x.Version)).ToList();
            // ツリーから消した検索画面は、ほかの場所からつないでいなければ、定義も消す
            var ids = removed.Select(x => x.Id).ToHashSet();
            foreach (var screenId in removed.Where(x => x.Value.LinkType == MenuLinkType.Screen).Select(x => x.Value.Target).Distinct())
            {
                if (snapshot.Find<ScreenConfig>(ConfigType.Screen, screenId) is { } screen
                    && !tree.All.Any(x => x.Value.LinkType == MenuLinkType.Screen && x.Value.Target == screenId && !ids.Contains(x.Id)))
                {
                    changes.AddRange(ResourceDeletion.Changes(snapshot, new(ResourceType.Screen, screenId), screen.Version));
                }
            }

            await store.ApplyAsync(changes, user.UserId, ct);
            return Results.NoContent();
        });
    }

    private static void CheckPath(string path, string parentPath)
    {
        if (MenuRelocation.Validate(path, parentPath) is { } message)
        {
            throw new ConfigValidationException([new("target", message)]);
        }
    }

    /// <summary>親に合わせて変わる URL も、入力した URL と同じ決まりで確かめる（「/admin」などになると開けなくなる）。</summary>
    private static void CheckMoved(IEnumerable<SaveConfig> changes)
    {
        if (changes.Select(MenuRelocation.Validate).OfType<string>().FirstOrDefault() is { } message)
        {
            throw new ConfigValidationException([new("target", message)]);
        }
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
        string id, MenuConfig menu, int version, IEnumerable<ConfigChange> related, IConfigStore store, ICurrentUser user, CancellationToken ct)
    {
        var after = await store.ApplyAsync([new SaveConfig(ConfigType.Menu, id, menu, version), .. related], user.UserId, ct);
        var saved = after.Find<MenuConfig>(ConfigType.Menu, id)!;
        return Results.Ok(new VersionedItem<MenuConfig>(id, saved.Value, saved.Version));
    }
}
