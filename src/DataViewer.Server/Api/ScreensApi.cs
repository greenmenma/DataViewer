using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using DataViewer.Core.Settings;
using DataViewer.Server.Access;

namespace DataViewer.Server.Api;

/// <param name="Offset">返す行の、全体での位置。</param>
/// <param name="After">前の応答の nextAfter。あれば、行番号で数えずに続きを取る。</param>
public sealed record RowsRequest(
    FilterNode? Filter, IReadOnlyList<SortKey>? Sort, IReadOnlyList<string>? Columns, int Offset, int Limit, string? After);

/// <param name="NextAfter">続きの位置。null なら Offset で続ける。</param>
public sealed record RowsResponse(IReadOnlyList<IReadOnlyList<string?>> Rows, int Offset, string? NextAfter, bool HasMore);

public sealed record CountRequest(FilterNode? Filter);

public sealed record TotalsRequest(FilterNode? Filter);

/// <param name="Options">固定の選択肢、別に取り寄せるなら "remote"、なければ null。</param>
public sealed record ScreenColumnResponse(
    string Name, string Label, ColumnType Type, string? Format, int Width, bool Visible, bool Pinned, bool Filterable,
    bool Sortable, Aggregate? Aggregate, object? Options);

public sealed record ScreenResponse(
    string Id, string Name, IReadOnlyList<ScreenColumnResponse> Columns, IReadOnlyList<SortKey> InitialSort,
    ScreenPaging Paging, bool ShowTotals, bool HasKey, IReadOnlyList<Right> Rights);

/// <summary>検索画面の内容と検索結果。管理者が書いた SQL と接続の情報は返さない。</summary>
public static partial class ScreensApi
{
    private const int MaxLimit = 1_000;
    private const int MaxOptions = 1_000;

    public static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/screens/{id}");
        group.AddEndpointFilter(TranslateErrorsAsync);

        group.MapGet("/", async (string id, HttpContext context, CancellationToken ct) =>
        {
            var screen = await OpenAsync(id, context, ct);
            var (config, view, access) = (screen.View.Config, screen.View, context.GetUserAccess());
            return new ScreenResponse(
                id,
                config.Name,
                [.. view.Columns.Select(x => new ScreenColumnResponse(
                    x.Name, x.Label, x.Type, x.Format, x.Width, x.Visible, x.Pinned, x.Filterable, x.Sortable, x.Aggregate,
                    x.Options switch { null => null, { Sql.Length: > 0 } => "remote", var o => o.Items }))],
                [.. config.InitialSort.Where(x => view.FindColumn(x.Column) is { Sortable: true })],
                config.Paging,
                config.ShowTotals,
                config.Source.KeyColumns.Count > 0,
                [.. Enum.GetValues<Right>().Where(x => access.Can(ResourceOf(id), x).IsAllowed)]);
        });

        group.MapPost("/rows", async (
            string id, RowsRequest body, HttpContext context, IScreenDatabase database, ScreenCursor cursor, CancellationToken ct) =>
        {
            var screen = await OpenAsync(id, context, ct);
            var (columns, sort) = (body.Columns.WithoutNulls(), body.Sort.WithoutNulls());
            var query = screen.Query(body.Filter);
            Check(body, columns, sort, screen.View);

            var userId = context.GetUserAccess().Profile.UserId;
            var hash = HashOf(body.Filter, sort, screen.Version);
            CursorPosition? position = null;
            if (body.After is not null)
            {
                position = cursor.Unprotect(userId, id, hash, body.After);
                if (position?.Values.Count != query.FullSort(sort).Count)
                {
                    throw new ScreenRequestException(
                        StatusCodes.Status400BadRequest, ApiProblems.CursorInvalid, "続きを読み込めません。もう一度検索してください。");
                }
            }

            // 1 行多く取り、続きがあるかを調べる
            var result = await screen.ExecuteAsync(
                database, query.Rows(columns, sort, position is null ? body.Offset : 0, body.Limit + 1, position), ct);
            var hasMore = result.Rows.Count > body.Limit;
            return new RowsResponse(
                [.. result.Rows.Take(body.Limit).Select(x => x.Take(columns.Count).ToArray())],
                body.Offset,
                hasMore && PositionOf(query, columns, sort, result, body.Limit - 1, screen.View) is { } next
                    ? cursor.Protect(userId, id, hash, next)
                    : null,
                hasMore);
        });

        group.MapPost("/count", async (
            string id, CountRequest body, HttpContext context, IScreenDatabase database, CancellationToken ct) =>
        {
            var screen = await OpenAsync(id, context, ct);
            var result = await screen.ExecuteAsync(database, screen.Query(body.Filter).Count(), ct);
            return new { count = long.Parse(result.Rows[0][0]!, System.Globalization.CultureInfo.InvariantCulture) };
        });

        group.MapPost("/totals", async (
            string id, TotalsRequest body, HttpContext context, IScreenDatabase database, CancellationToken ct) =>
        {
            var screen = await OpenAsync(id, context, ct);
            var query = screen.Query(body.Filter);
            string[] names = screen.View.Config.ShowTotals
                ? [.. screen.View.Columns.Where(x => x.Aggregate is not null).Select(x => x.Name)]
                : [];
            var row = names.Length == 0 ? [] : (await screen.ExecuteAsync(database, query.Totals(names), ct)).Rows[0];
            return new { totals = names.Index().ToDictionary(x => x.Item, x => row[x.Index]) };
        });

        group.MapGet("/options/{column}", async (
            string id, string column, HttpContext context, IExternalDatabase database, CancellationToken ct) =>
        {
            var screen = await OpenAsync(id, context, ct);
            if (screen.View.FindColumn(column)?.Options?.Sql is not { Length: > 0 } sql)
            {
                return ApiProblems.NotFound();
            }

            try
            {
                var result = await database.QueryAsync(
                    screen.View.Config.ConnectionId, sql, screen.View.UserParameters, MaxOptions, ct);
                return Results.Ok(result.Rows
                    .Select(x => (Value: UserProfileLoader.ToText(x[0]), Label: UserProfileLoader.ToText(x[^1])))
                    .Where(x => !string.IsNullOrEmpty(x.Value))
                    .Select(x => new OptionItem(x.Value!, string.IsNullOrEmpty(x.Label) ? x.Value! : x.Label)));
            }
            catch (Exception ex) when (ex is ExternalDatabaseException or SqlTemplateException)
            {
                LogOptionsFailed(Logger(context), screen.View.Config.Name, column, ex.Message);
                return ApiProblems.Create(
                    StatusCodes.Status502BadGateway, ApiProblems.ExternalUnavailable, "選択肢を取得できませんでした。");
            }
        });
    }

    private static Resource ResourceOf(string id) => new(ResourceType.Screen, id);

    /// <summary>画面があり、閲覧できることを確かめてから、本人の見える範囲を返す。</summary>
    private static async Task<OpenedScreen> OpenAsync(string id, HttpContext context, CancellationToken ct)
    {
        var services = context.RequestServices;
        var snapshot = await services.GetRequiredService<IConfigStore>().GetSnapshotAsync(ct);
        if (snapshot.Find<ScreenConfig>(ConfigType.Screen, id) is not { } stored)
        {
            throw new ScreenRequestException(StatusCodes.Status404NotFound, ApiProblems.PageNotFound);
        }

        var access = context.GetUserAccess();
        if (!access.Can(ResourceOf(id), Right.View).IsAllowed)
        {
            await services.GetRequiredService<AccessLogger>()
                .DeniedAsync(access.Profile.UserId, stored.Value.Path, ApiProblems.PermissionDenied);
            throw new ScreenRequestException(StatusCodes.Status403Forbidden, ApiProblems.PermissionDenied);
        }

        var today = snapshot.GetToday(services.GetRequiredService<TimeProvider>());
        var connectionId = stored.Value.ConnectionId;
        return new OpenedScreen(
            ScreenViewBuilder.Build(id, stored.Value, snapshot.ProviderOf(connectionId), access, today),
            stored.Version,
            today,
            snapshot.Find<ConnectionConfig>(ConfigType.Connection, connectionId)?.Value.Name ?? "");
    }

    private static void Check(RowsRequest body, IReadOnlyList<string> columns, IReadOnlyList<SortKey> sort, ScreenView view)
    {
        if (columns.Any(x => view.FindColumn(x) is null) || sort.Any(x => view.FindColumn(x.Column) is not { Sortable: true }))
        {
            throw Changed();
        }

        var error = body switch
        {
            { Limit: < 1 or > MaxLimit } => new ConfigError("limit", $"行数は 1〜{MaxLimit:#,##0} で指定してください。"),
            { Offset: < 0 } => new("offset", "行の位置が正しくありません。"),
            _ when columns.Count == 0 => new("columns", "表示する列を 1 つ以上選んでください。"),
            _ when columns.Distinct().Count() < columns.Count => new("columns", "同じ列が重なっています。"),
            _ when sort.DistinctBy(x => x.Column).Count() < sort.Count => new("sort", "並べ替えに同じ列が重なっています。"),
            _ => null,
        };
        if (error is not null)
        {
            throw new ConfigValidationException([error]);
        }
    }

    // 列名は、見られない列を探る手がかりになるため返さない
    private static ScreenRequestException Changed() => new(
        StatusCodes.Status409Conflict, ApiProblems.ScreenChanged, "この画面の内容が変わりました。画面を読み込み直してください。");

    /// <returns>位置で続けられなければ null。</returns>
    private static CursorPosition? PositionOf(
        ScreenQuery query, IReadOnlyList<string> columns, IReadOnlyList<SortKey> sort, ScreenResult result, int rowIndex, ScreenView view)
    {
        if (!query.CanContinue(columns, sort, [.. result.Columns.Select(x => x.DbType)]))
        {
            return null;
        }

        var selected = query.SelectedColumns(columns, sort).ToList();
        var row = result.Rows[rowIndex];
        // キーが空の行は 1 つに決まらず、続きの行が抜けることがある
        return view.Config.Source.KeyColumns.Any(x => row[selected.IndexOf(x)] is null)
            ? null
            : new CursorPosition([.. query.FullSort(sort).Select(x => selected.IndexOf(x.Column))
                .Select(i => new CursorValue(row[i], result.Columns[i].DbType))]);
    }

    private static string HashOf(FilterNode? filter, IReadOnlyList<SortKey> sort, int version)
        => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { filter, sort, version }, ConfigJson.Options)));

    private static async ValueTask<object?> TranslateErrorsAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        try
        {
            return await next(context);
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            // 相手はもう待っていない
            return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
        }
        catch (ScreenRequestException ex)
        {
            return ApiProblems.Create(ex.Status, ex.Code, ex.Detail);
        }
        catch (ConfigValidationException ex)
        {
            return ApiProblems.Validation(ex.Errors);
        }
        catch (Exception ex) when (ex is QueryFailedException or SqlTemplateException)
        {
            var number = Activity.Current?.TraceId.ToHexString()[..8] ?? http.TraceIdentifier;
            LogQueryFailed(Logger(http), number, ex.Message);
            return ApiProblems.Create(StatusCodes.Status500InternalServerError, ApiProblems.QueryFailed,
                $"検索できませんでした。管理者に問い合わせ番号 {number} を伝えてください。");
        }
    }

    private static ILogger Logger(HttpContext context)
        => context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(ScreensApi));

    [LoggerMessage(LogLevel.Error, "問い合わせ番号 {Number}：{Reason}")]
    private static partial void LogQueryFailed(ILogger logger, string number, string reason);

    [LoggerMessage(LogLevel.Warning, "選択肢を取得できません。画面「{Screen}」の列「{Column}」：{Reason}")]
    private static partial void LogOptionsFailed(ILogger logger, string screen, string column, string reason);

    private sealed record OpenedScreen(ScreenView View, int Version, DateOnly Today, string ConnectionName)
    {
        /// <summary>条件を確かめてから、問い合わせを組み立てる準備をする。</summary>
        public ScreenQuery Query(FilterNode? filter)
        {
            var node = filter ?? new FilterGroup(FilterOp.And, []);
            if (FilterValidator.ColumnsOf(node).Any(x => View.FindColumn(x) is not { Filterable: true }))
            {
                throw Changed();
            }

            var errors = FilterValidator.Validate(node, View.Columns);
            return errors.Count == 0
                ? new ScreenQuery(View, node, Today)
                : throw new ConfigValidationException([.. errors.Select(x => new ConfigError("filter", x))]);
        }

        public async Task<ScreenResult> ExecuteAsync(IScreenDatabase database, SqlStatement statement, CancellationToken ct)
        {
            var source = View.Config.Source;
            try
            {
                return await database.ExecuteAsync(View.Config.ConnectionId, statement, source.TimeoutSeconds, false, ct);
            }
            catch (QueryTimeoutException)
            {
                throw new ScreenRequestException(StatusCodes.Status504GatewayTimeout, ApiProblems.QueryTimeout,
                    $"「{ConnectionName}」の検索が {source.TimeoutSeconds} 秒以内に終わりませんでした。条件を絞ってください。");
            }
            catch (ExternalDatabaseException)
            {
                // 詳しい理由は、サーバー名などを含むことがあるためログだけに残す
                throw new ScreenRequestException(StatusCodes.Status502BadGateway, ApiProblems.ExternalUnavailable,
                    $"「{ConnectionName}」に接続できません。しばらくしてから、もう一度お試しください。");
            }
        }
    }

    private sealed class ScreenRequestException(int status, string code, string? detail = null) : Exception(code)
    {
        public int Status { get; } = status;

        public string Code { get; } = code;

        public string? Detail { get; } = detail;
    }
}
