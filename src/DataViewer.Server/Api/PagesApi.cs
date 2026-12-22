using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Screens;
using DataViewer.Core.Settings;
using DataViewer.Server.Access;

namespace DataViewer.Server.Api;

public sealed record Crumb(string Name, string Path);

public sealed record PageResponse(string Type, string Id, string Name, IReadOnlyList<Crumb> Crumbs);

public sealed record MenuItemResponse(
    string Id, string Name, string Description, string BackColor, string ForeColor, string IconId,
    MenuLinkType LinkType, string Target);

public sealed record MenuResponse(IReadOnlyList<MenuItemResponse> Items);

/// <summary>利用者が見る画面の内容。見られない項目は、名前も返さない。</summary>
public static class PagesApi
{
    /// <summary>最上位のメニューを表す ID。</summary>
    private const string RootId = "root";

    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/routes/resolve", async (
            string path, HttpContext context, IConfigStore store, AccessLogger logger, TimeProvider time, CancellationToken ct,
            string? menu = null) =>
        {
            var normalized = MenuPath.Normalize(path);
            if (normalized == MenuPath.Root)
            {
                return Results.Ok(new PageResponse("menu", RootId, "メニュー", []));
            }

            var snapshot = await store.GetSnapshotAsync(ct);
            var tree = new MenuTree(snapshot);
            var access = context.GetUserAccess();
            if (tree.FindPage(normalized) is not { } page)
            {
                var screen = snapshot.All<ScreenConfig>(ConfigType.Screen)
                    .FirstOrDefault(x => x.Value.Value.Path.Equals(normalized, StringComparison.OrdinalIgnoreCase));
                if (screen.Key is null)
                {
                    return ApiProblems.Create(StatusCodes.Status404NotFound, ApiProblems.PageNotFound);
                }

                if (ScreenViewBuilder.Find(screen.Key, snapshot, access, snapshot.GetToday(time)) is null)
                {
                    return await DenyAsync(access, normalized, logger);
                }

                var (name, target) = (screen.Value.Value.Name, screen.Value.Value.Path);
                return Results.Ok(new PageResponse("screen", screen.Key, name,
                    [.. ParentsOf(screen.Key, menu, tree, access), new Crumb(name, target)]));
            }

            if (!CanView(access, page))
            {
                return await DenyAsync(access, normalized, logger);
            }

            return Results.Ok(new PageResponse("menu", page.Id, page.Value.Name,
                [.. tree.PathTo(page).Where(x => CanView(access, x)).Select(x => new Crumb(x.Value.Name, x.Value.Target))]));
        });

        api.MapGet("/menus/{id}", async (
            string id, HttpContext context, IConfigStore store, AccessLogger logger, TimeProvider time, CancellationToken ct) =>
        {
            var snapshot = await store.GetSnapshotAsync(ct);
            var tree = new MenuTree(snapshot);
            var access = context.GetUserAccess();
            var parent = id == RootId ? null : tree.Find(id);
            if (id != RootId && parent is not { Value.LinkType: MenuLinkType.Page })
            {
                return ApiProblems.Create(StatusCodes.Status404NotFound, ApiProblems.PageNotFound);
            }

            if (parent is not null && !CanView(access, parent))
            {
                return await DenyAsync(access, parent.Value.Target, logger);
            }

            var today = snapshot.GetToday(time);
            return Results.Ok(new MenuResponse([.. tree.Children(parent?.Id).Where(x => CanView(access, x)).Select(x =>
                TargetOf(x.Value) is { } target
                    ? new MenuItemResponse(x.Id, x.Value.Name, x.Value.Description, x.Value.BackColor, x.Value.ForeColor,
                        x.Value.IconId, x.Value.LinkType, target)
                    : null).OfType<MenuItemResponse>()]));

            // 検索画面は、リンク先も見られるときだけ URL を返す
            string? TargetOf(MenuConfig menu) => menu.LinkType == MenuLinkType.Screen
                ? ScreenViewBuilder.Find(menu.Target, snapshot, access, today)?.Config.Path
                : menu.Target;
        });
    }

    /// <summary>検索画面に至るメニュー。たどってきたものが分からなければ、並び順で最初のものにする。</summary>
    private static IEnumerable<Crumb> ParentsOf(string screenId, string? menuId, MenuTree tree, UserAccess access)
    {
        var links = tree.Children(null).SelectMany(tree.Subtree)
            .Where(x => x.Value.LinkType == MenuLinkType.Screen && x.Value.Target == screenId && CanView(access, x))
            .ToList();
        return (links.FirstOrDefault(x => x.Id == menuId) ?? links.FirstOrDefault()) is { } link
            ? tree.PathTo(link).Where(x => x != link && CanView(access, x)).Select(x => new Crumb(x.Value.Name, x.Value.Target))
            : [];
    }

    private static bool CanView(UserAccess access, MenuNode menu)
        => access.Can(new Resource(ResourceType.Menu, menu.Id), Right.View).IsAllowed;

    private static async Task<IResult> DenyAsync(UserAccess access, string path, AccessLogger logger)
    {
        await logger.DeniedAsync(access.Profile.UserId, path, ApiProblems.PermissionDenied);
        return ApiProblems.Create(StatusCodes.Status403Forbidden, ApiProblems.PermissionDenied);
    }
}
