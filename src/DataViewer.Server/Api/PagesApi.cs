using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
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
            string path, HttpContext context, IConfigStore store, AccessLogger logger, CancellationToken ct) =>
        {
            var normalized = MenuPath.Normalize(path);
            if (normalized == MenuPath.Root)
            {
                return Results.Ok(new PageResponse("menu", RootId, "メニュー", []));
            }

            var tree = new MenuTree(await store.GetSnapshotAsync(ct));
            if (tree.FindPage(normalized) is not { } page)
            {
                return ApiProblems.Create(StatusCodes.Status404NotFound, ApiProblems.PageNotFound);
            }

            var access = context.GetUserAccess();
            if (!CanView(access, page))
            {
                return await DenyAsync(access, normalized, logger);
            }

            return Results.Ok(new PageResponse("menu", page.Id, page.Value.Name,
                [.. tree.PathTo(page).Where(x => CanView(access, x)).Select(x => new Crumb(x.Value.Name, x.Value.Target))]));
        });

        api.MapGet("/menus/{id}", async (
            string id, HttpContext context, IConfigStore store, AccessLogger logger, CancellationToken ct) =>
        {
            var tree = new MenuTree(await store.GetSnapshotAsync(ct));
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

            return Results.Ok(new MenuResponse([.. tree.Children(parent?.Id).Where(x => CanView(access, x)).Select(x =>
                new MenuItemResponse(x.Id, x.Value.Name, x.Value.Description, x.Value.BackColor, x.Value.ForeColor,
                    x.Value.IconId, x.Value.LinkType, x.Value.Target))]));
        });
    }

    private static bool CanView(UserAccess access, MenuNode menu)
        => access.Can(new Resource(ResourceType.Menu, menu.Id), Right.View).IsAllowed;

    private static async Task<IResult> DenyAsync(UserAccess access, string path, AccessLogger logger)
    {
        await logger.DeniedAsync(access.Profile.UserId, path, ApiProblems.PermissionDenied);
        return ApiProblems.Create(StatusCodes.Status403Forbidden, ApiProblems.PermissionDenied);
    }
}
