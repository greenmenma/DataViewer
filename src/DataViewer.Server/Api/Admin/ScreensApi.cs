using System.Diagnostics;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Filtering;
using DataViewer.Core.Menus;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using DataViewer.Core.Settings;
using DataViewer.Server.Access;
using DataViewer.Server.Authentication;

namespace DataViewer.Server.Api.Admin;

/// <summary>検索画面の定義。</summary>
public static class ScreensApi
{
    private static readonly FilterGroup NoFilter = new(FilterOp.And, []);

    public static void Map(IEndpointRouteBuilder admin)
    {
        var group = admin.MapGroup("/screens");

        group.MapGet("/", async (IConfigStore store, CancellationToken ct) =>
            (await store.GetSnapshotAsync(ct)).All<ScreenConfig>(ConfigType.Screen)
                .OrderBy(x => x.Value.Value.Name, StringComparer.CurrentCulture)
                .Select(x => new VersionedItem<ScreenConfig>(x.Key, x.Value.Value, x.Value.Version)));

        // place を付けると、メニューのツリーの parentId の下（なければ最上位）に、開くためのボタンも作る
        group.MapPost("/", (NewItem<ScreenConfig> body, HttpContext context, CancellationToken ct, bool @unchecked = false,
            bool place = false, string? parentId = null)
            => SaveAsync(Guid.CreateVersion7().ToString(), body.Value, 0, @unchecked, context, ct, place, parentId));

        group.MapPut("/{id}", (string id, VersionedInput<ScreenConfig> body, HttpContext context, CancellationToken ct,
            bool @unchecked = false) => SaveAsync(id, body.Value, body.Version, @unchecked, context, ct));

        group.MapDelete("/{id}", async (string id, int version, IConfigStore store, ICurrentUser user, CancellationToken ct) =>
        {
            var snapshot = await store.GetSnapshotAsync(ct);
            var users = ConfigUsage.OfScreen(snapshot, id);
            if (users.Count > 0)
            {
                return ApiProblems.InUse(users);
            }

            await store.ApplyAsync([.. ResourceDeletion.Changes(snapshot, new(ResourceType.Screen, id), version)], user.UserId, ct);
            return Results.NoContent();
        });

        group.MapPost("/preview", PreviewAsync);
        group.MapPost("/update-plan", UpdatePlanAsync);
    }

    private static async Task<IResult> SaveAsync(
        string id, ScreenConfig input, int version, bool isUnchecked, HttpContext context, CancellationToken ct,
        bool isPlaced = false, string? parentId = null)
    {
        var services = context.RequestServices;
        var store = services.GetRequiredService<IConfigStore>();
        var snapshot = await store.GetSnapshotAsync(ct);
        // 更新方法の判定はサーバーで行い、画面から送られたものは使わない
        var config = input with { Name = input.Name.Trim(), Path = MenuPath.Normalize(input.Path), Edit = input.Edit with { Plan = null } };
        // 時間のかかる確認の前に、すぐ分かる誤りと競合を知らせる
        if ((snapshot.Find<ScreenConfig>(ConfigType.Screen, id)?.Version ?? 0) != version)
        {
            throw new SettingsConflictException(id);
        }

        ThrowIfAny(ScreenValidator.ValidateInput(config, snapshot));
        var chain = PermissionChain.For(snapshot);
        var before = snapshot.Find<ScreenConfig>(ConfigType.Screen, id)?.Value;
        if ((isPlaced || chain.PlaceOf(id) is not null) && config.Path != before?.Path
            && MenuRelocation.Validate(
                config.Path, MenuRelocation.PathOf(chain.Tree, isPlaced ? parentId : chain.PlaceOf(id)!.Value.ParentId)) is { } outside)
        {
            throw new ConfigValidationException([new("path", outside)]);
        }

        ThrowIfAny(new ScreenValidator().Validate(snapshot.With([new SaveConfig(ConfigType.Screen, id, config, version)])));
        if (!isUnchecked)
        {
            try
            {
                config = await CheckAsync(config, snapshot, context, ct);
            }
            catch (Exception ex) when (ex is ExternalDatabaseException or QueryTimeoutException)
            {
                return ApiProblems.Create(StatusCodes.Status409Conflict, ApiProblems.DefinitionUnchecked, ex.Message);
            }
        }

        var changes = new List<ConfigChange> { new SaveConfig(ConfigType.Screen, id, config, version) };
        string? menuId = null;
        if (isPlaced)
        {
            menuId = Guid.CreateVersion7().ToString();
            var system = snapshot.Find<SystemSettings>(ConfigType.AppSetting, SystemSettings.Key)?.Value ?? new();
            var order = chain.Tree.Children(parentId).Select(x => x.Value.SortOrder + 1).DefaultIfEmpty(0).Max();
            changes.Add(new SaveConfig(ConfigType.Menu, menuId, new MenuConfig(
                parentId, order, config.Name, "", system.BaseColor, "#ffffff", BuiltinIcons.Prefix + "table", MenuLinkType.Screen, id), 0));
        }
        else if (before is not null && before.Name != config.Name)
        {
            // ボタンに別の名前を付けていなければ、画面の名前に合わせる
            changes.AddRange(chain.Tree.All
                .Where(x => x.Value.LinkType == MenuLinkType.Screen && x.Value.Target == id && x.Value.Name == before.Name)
                .Select(x => new SaveConfig(ConfigType.Menu, x.Id, x.Value with { Name = config.Name }, x.Version)));
        }

        var after = await store.ApplyAsync(changes, services.GetRequiredService<ICurrentUser>().UserId, ct);
        var saved = after.Find<ScreenConfig>(ConfigType.Screen, id)!;
        return Results.Ok(new { Id = id, saved.Value, saved.Version, MenuId = menuId });
    }

    /// <summary>利用者が使う SQL をひととおり実行して確かめる。</summary>
    /// <returns>DB から返った型を反映した定義。</returns>
    /// <exception cref="ConfigValidationException">実行できない SQL がある。</exception>
    /// <exception cref="ExternalDatabaseException">接続できない。</exception>
    /// <exception cref="QueryTimeoutException">時間切れ。</exception>
    private static async Task<ScreenConfig> CheckAsync(
        ScreenConfig config, ConfigSnapshot snapshot, HttpContext context, CancellationToken ct)
    {
        var database = context.RequestServices.GetRequiredService<IScreenDatabase>();
        var view = ViewOf(config, snapshot, context);
        string[] names = [.. config.Columns.Select(x => x.Name)];

        Task<ScreenResult> RunAsync(string field, ScreenView target, FilterNode filter) => ExecuteAsync(
            field, () => database.ExecuteAsync(
                config.ConnectionId, new ScreenQuery(target, filter, Today(snapshot, context)).Rows(names, config.InitialSort, 0, 1, null),
                config.Source.TimeoutSeconds, false, ct));

        var result = await RunAsync(SourceField(config), view, NoFilter);
        for (var i = 0; i < config.Restrictions.Count; i++)
        {
            if (config.Restrictions[i].RowFilterSql is { } sql && !string.IsNullOrWhiteSpace(sql))
            {
                await RunAsync($"restrictions[{i}].rowFilterSql", view with { RowFilters = [sql] }, NoFilter);
            }
        }

        for (var i = 0; i < config.Columns.Count; i++)
        {
            var column = config.Columns[i];
            if (column.Filterable && !string.IsNullOrWhiteSpace(column.FilterExpression))
            {
                await RunAsync($"columns[{i}].filterExpression", view, new FilterCondition(column.Name, FilterOperator.IsNull, []));
            }

            if (column.Options?.Sql is { } sql && !string.IsNullOrWhiteSpace(sql))
            {
                await CheckOptionsAsync($"columns[{i}].options", config.ConnectionId, sql, view, context, ct);
            }

            if (column.Display is { Source: DisplaySource.Sql, Sql: { } display })
            {
                await CheckOptionsAsync(
                    $"columns[{i}].display", column.Display.ConnectionId ?? config.ConnectionId, display, view, context, ct, "表示の置き換え");
            }
        }

        var types = result.Columns.DistinctBy(x => x.Name).ToDictionary(x => x.Name, x => x.DbType);
        config = config with { Columns = [.. config.Columns.Select(x => x with { DbType = types.GetValueOrDefault(x.Name, x.DbType!) })] };
        if (!config.Edit.Enabled)
        {
            return config;
        }

        var services = context.RequestServices;
        var plan = await UpdatePlanning.PlanAsync(
            view with { Config = config, Columns = config.Columns }, Today(snapshot, context), database,
            services.GetRequiredService<IExternalDatabase>(), ct);
        return plan.CanEdit
            ? config with { Edit = config.Edit with { Plan = plan } }
            : throw new ConfigValidationException([new("edit.mode", $"編集を許可できません。{string.Join(" ", plan.Reasons)}")]);
    }

    /// <summary>編集を許可したときの更新方法と、生成する SQL を調べる。</summary>
    private static async Task<IResult> UpdatePlanAsync(
        ScreenConfig config, IConfigStore store, IScreenDatabase database, IExternalDatabase external, HttpContext context,
        CancellationToken ct)
    {
        var snapshot = await store.GetSnapshotAsync(ct);
        if (snapshot.Find<ConnectionConfig>(ConfigType.Connection, config.ConnectionId) is null)
        {
            throw new ConfigValidationException([new("connectionId", "接続を選んでください。")]);
        }

        var view = ViewOf(config, snapshot, context);
        try
        {
            var plan = await UpdatePlanning.PlanAsync(view, Today(snapshot, context), database, external, ct);
            return Results.Ok(new { plan, sql = UpdatePlanning.Sql(view, plan, Today(snapshot, context)) });
        }
        catch (ExternalDatabaseException ex)
        {
            return ApiProblems.Create(StatusCodes.Status502BadGateway, ApiProblems.ExternalUnavailable, ex.Message);
        }
        catch (QueryTimeoutException ex)
        {
            return ApiProblems.Create(StatusCodes.Status504GatewayTimeout, ApiProblems.QueryTimeout, ex.Message);
        }
    }

    private static async Task CheckOptionsAsync(
        string field, string connectionId, string sql, ScreenView view, HttpContext context, CancellationToken ct,
        string label = "選択肢")
    {
        try
        {
            await context.RequestServices.GetRequiredService<IExternalDatabase>()
                .QueryAsync(connectionId, sql, view.UserParameters, 1, ct);
        }
        catch (MissingParameterException ex) when (view.IsUnavailable(ex.Name))
        {
            throw new UserAttributeUnavailableException(ex.Name);
        }
        catch (ExternalDatabaseException ex)
        {
            throw new ConfigValidationException([new(field, $"{label}の SQL を実行できません。{ex.Message}")]);
        }
    }

    /// <summary>保存する前の定義を、先頭の数行だけ実行する。</summary>
    private static async Task<IResult> PreviewAsync(
        ScreenConfig config, IConfigStore store, IScreenDatabase database, IExternalDatabase external, HttpContext context,
        CancellationToken ct)
    {
        var snapshot = await store.GetSnapshotAsync(ct);
        if (snapshot.Find<ConnectionConfig>(ConfigType.Connection, config.ConnectionId) is null)
        {
            throw new ConfigValidationException([new("connectionId", "接続を選んでください。")]);
        }

        // 列などは、試した後に決める
        ThrowIfAny(ScreenValidator.ValidateInput(config, snapshot)
            .Where(x => x.Field.StartsWith("source.", StringComparison.Ordinal) && x.Field != "source.keyColumns"));

        try
        {
            var statement = new ScreenQuery(ViewOf(config, snapshot, context), NoFilter, Today(snapshot, context)).Preview(ScreenPreview.MaxRows);
            var watch = Stopwatch.StartNew();
            var result = await ExecuteAsync(SourceField(config), () => database.ExecuteAsync(
                config.ConnectionId, statement, config.Source.TimeoutSeconds, withKeyInfo: true, ct));
            var elapsed = watch.Elapsed;
            var provider = snapshot.ProviderOf(config.ConnectionId);
            result = await TableCatalog.AddPrimaryKeyAsync(external, config.ConnectionId, provider, config.Source, result, ct);
            var comments = await TableCatalog.FindCommentsAsync(external, config.ConnectionId, provider, config.Source, result, ct);
            return Results.Ok(ScreenPreview.Create(config, provider, result, statement.Text, elapsed, comments));
        }
        catch (ExternalDatabaseException ex)
        {
            return ApiProblems.Create(StatusCodes.Status502BadGateway, ApiProblems.ExternalUnavailable, ex.Message);
        }
        catch (QueryTimeoutException ex)
        {
            return ApiProblems.Create(StatusCodes.Status504GatewayTimeout, ApiProblems.QueryTimeout, ex.Message);
        }
    }

    /// <summary>SQL の誤りを、欄の誤りに直す。</summary>
    private static async Task<ScreenResult> ExecuteAsync(string field, Func<Task<ScreenResult>> execute)
    {
        try
        {
            return await execute();
        }
        catch (QueryFailedException ex)
        {
            throw new ConfigValidationException([new(field, $"実行できません。{ex.Message}")]);
        }
    }

    private static string SourceField(ScreenConfig config) => config.Source.Mode == SourceMode.Sql ? "source.sql" : "source.table";

    private static ScreenView ViewOf(ScreenConfig config, ConfigSnapshot snapshot, HttpContext context)
        => ScreenViewBuilder.Unrestricted(
            config, snapshot.ProviderOf(config.ConnectionId), context.GetUserAccess().Profile, Today(snapshot, context));

    private static DateOnly Today(ConfigSnapshot snapshot, HttpContext context)
        => snapshot.GetToday(context.RequestServices.GetRequiredService<TimeProvider>());

    private static void ThrowIfAny(IEnumerable<ConfigError> errors)
    {
        if (errors.ToList() is { Count: > 0 } list)
        {
            throw new ConfigValidationException(list);
        }
    }
}
