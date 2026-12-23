using System.Text.Json;
using DataViewer.Core.Configuration;
using DataViewer.Core.Filtering;
using DataViewer.Core.Screens;
using DataViewer.Infrastructure.Storage;
using DataViewer.Server.Access;

namespace DataViewer.Server.Api;

/// <param name="Columns">並びが表示順。</param>
/// <param name="Gantt">ガントの幅と表示単位と表示。ガントのない画面では null。</param>
public sealed record GridLayoutData(IReadOnlyList<LayoutColumn> Columns, IReadOnlyList<SortKey> Sort, GanttLayout? Gantt = null)
{
    public IReadOnlyList<LayoutColumn> Columns { get; init; } = Columns.WithoutNulls();

    public IReadOnlyList<SortKey> Sort { get; init; } = Sort.WithoutNulls();
}

public sealed record LayoutColumn(string Name, bool Visible, int Width);

/// <param name="Width">ガントの幅（px）。</param>
public sealed record GanttLayout(int Width, GanttUnit Unit, bool Visible);

public sealed record FilterInput(string? Name, FilterNode? Filter);

public sealed record LayoutInput(string? Name, GridLayoutData? Layout);

/// <summary>利用者が自分用に保存する、検索条件と一覧の表示設定。</summary>
public static class UserViewsApi
{
    private const int MaxNameLength = 100;
    private const int MaxItems = 100;
    private const int MinWidth = 40;
    private const int MaxWidth = 1_000;
    private const int MinGanttWidth = 240;
    private const int MaxGanttWidth = 4_000;

    /// <param name="screens">検索画面 1 つの API のまとまり。</param>
    public static void Map(IEndpointRouteBuilder screens)
    {
        var filters = screens.MapGroup("/filters");
        MapNamed<FilterInput>(filters, UserViewKind.Filter, (body, screen) =>
        {
            if (body.Filter is null)
            {
                throw Invalid("filter", "保存する条件がありません。");
            }

            screen.Query(body.Filter);
            return (body.Name, JsonSerializer.Serialize(body.Filter, ConfigJson.Options));
        });
        filters.MapGet("/", async (string id, HttpContext context, UserViewStore store, CancellationToken ct) =>
        {
            var (scope, _) = await OpenAsync(id, UserViewKind.Filter, context, ct);
            return (await store.ListAsync(scope, ct)).Select(x => new { x.Id, x.Name, Filter = Read(x) });
        });

        var layouts = screens.MapGroup("/layouts");
        MapNamed<LayoutInput>(layouts, UserViewKind.Layout, (body, screen) =>
            (body.Name, Serialize(body.Layout ?? throw Invalid("layout", "保存する表示設定がありません。"), screen)));
        layouts.MapGet("/", async (string id, HttpContext context, UserViewStore store, CancellationToken ct) =>
        {
            var (scope, _) = await OpenAsync(id, UserViewKind.Layout, context, ct);
            var current = await store.ListAsync(scope with { Kind = UserViewKind.CurrentLayout }, ct);
            return new
            {
                Current = current.Select(x => (JsonElement?)Read(x)).FirstOrDefault(),
                Saved = (await store.ListAsync(scope, ct)).Select(x => new { x.Id, x.Name, Layout = Read(x) }),
            };
        });
        layouts.MapPut("/current", async (
            string id, GridLayoutData body, HttpContext context, UserViewStore store, CancellationToken ct) =>
        {
            var (scope, screen) = await OpenAsync(id, UserViewKind.CurrentLayout, context, ct);
            await store.SetAsync(scope, Serialize(body, screen), ct);
            return Results.NoContent();
        });
        layouts.MapDelete("/current", async (string id, HttpContext context, UserViewStore store, CancellationToken ct) =>
        {
            var (scope, _) = await OpenAsync(id, UserViewKind.CurrentLayout, context, ct);
            await store.DeleteAsync(scope, null, ct);
            return Results.NoContent();
        });
    }

    /// <summary>名前を付けて保存するものの、追加、上書き、削除。</summary>
    /// <param name="read">中身を確かめて、名前と保存する文字を返す。</param>
    private static void MapNamed<T>(
        RouteGroupBuilder group, UserViewKind kind, Func<T, OpenedScreen, (string? Name, string Json)> read) where T : class
    {
        group.MapPost("/", async (string id, T body, HttpContext context, UserViewStore store, CancellationToken ct) =>
        {
            var (scope, screen) = await OpenAsync(id, kind, context, ct);
            var (name, json) = read(body, screen);
            name = CheckName(name);
            if ((await store.ListAsync(scope, ct)).Count >= MaxItems)
            {
                throw Invalid("name", $"保存できるのは {MaxItems} 件までです。使わないものを削除してください。");
            }

            return await store.CreateAsync(scope, name, json, ct) is { } created ? Results.Ok(new { id = created }) : NameExists(name);
        });
        group.MapPut("/{viewId:guid}", async (
            string id, Guid viewId, T body, HttpContext context, UserViewStore store, CancellationToken ct) =>
        {
            var (scope, screen) = await OpenAsync(id, kind, context, ct);
            var (name, json) = read(body, screen);
            name = CheckName(name);
            return await store.UpdateAsync(scope, viewId, name, json, ct) switch
            {
                UserViewResult.Saved => Results.NoContent(),
                UserViewResult.NameExists => NameExists(name),
                _ => ApiProblems.Create(StatusCodes.Status404NotFound, ApiProblems.NotFoundCode, "見つかりません。すでに削除されています。"),
            };
        });
        group.MapDelete("/{viewId:guid}", async (
            string id, Guid viewId, HttpContext context, UserViewStore store, CancellationToken ct) =>
        {
            var (scope, _) = await OpenAsync(id, kind, context, ct);
            return await store.DeleteAsync(scope, viewId, ct)
                ? Results.NoContent()
                : ApiProblems.Create(StatusCodes.Status404NotFound, ApiProblems.NotFoundCode, "見つかりません。すでに削除されています。");
        });
    }

    private static async Task<(UserViewScope Scope, OpenedScreen Screen)> OpenAsync(
        string id, UserViewKind kind, HttpContext context, CancellationToken ct)
        => (new(context.GetUserAccess().Profile.UserId, id, kind), await OpenedScreen.OpenAsync(id, context, ct));

    private static JsonElement Read(UserView view) => JsonSerializer.Deserialize<JsonElement>(view.Json);

    /// <summary>今の画面にある列だけを、決まった範囲の幅で残す。</summary>
    private static string Serialize(GridLayoutData layout, OpenedScreen screen)
        => JsonSerializer.Serialize(new GridLayoutData(
            [.. layout.Columns.Where(x => screen.View.FindColumn(x.Name) is not null).DistinctBy(x => x.Name)
                .Select(x => x with { Width = Math.Clamp(x.Width, MinWidth, MaxWidth) })],
            [.. layout.Sort.Where(x => screen.View.FindColumn(x.Column) is { Sortable: true }).DistinctBy(x => x.Column)
                .Take(ScreenValidator.MaxSortKeys)],
            layout.Gantt is { } gantt ? gantt with { Width = Math.Clamp(gantt.Width, MinGanttWidth, MaxGanttWidth) } : null), ConfigJson.Options);

    private static string CheckName(string? name)
        => name?.Trim() is { Length: > 0 and <= MaxNameLength } trimmed
            ? trimmed
            : throw Invalid("name", $"名前は 1〜{MaxNameLength} 文字で入力してください。");

    private static IResult NameExists(string name)
        => ApiProblems.Create(StatusCodes.Status409Conflict, ApiProblems.NameExists, $"「{name}」はすでにあります。");

    private static ConfigValidationException Invalid(string field, string message) => new([new ConfigError(field, message)]);
}
