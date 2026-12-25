using DataViewer.Server.Hosting;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Editing;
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
/// <param name="RowKeys">行と同じ順の行の印。編集も削除もできなければ null。</param>
/// <param name="Labels">値の代わりに見せる文字。列名ごとに、この応答の行にある値の分だけ。</param>
/// <param name="RowIds">行と同じ順の行の番号。読み直しても変わらない。RowKeys と同じときだけある。</param>
public sealed record RowsResponse(
    IReadOnlyList<IReadOnlyList<string?>> Rows, int Offset, string? NextAfter, bool HasMore, IReadOnlyList<string>? RowKeys = null,
    IReadOnlyList<string>? RowIds = null, IReadOnlyDictionary<string, Dictionary<string, string>>? Labels = null);

public sealed record CountRequest(FilterNode? Filter);

public sealed record TotalsRequest(FilterNode? Filter);

/// <param name="Options">固定の選択肢、別に取り寄せるなら "remote"、なければ null。</param>
public sealed record ScreenColumnResponse(
    string Name, string Label, ColumnType Type, string? Format, int Width, bool Visible, bool Pinned, bool Filterable,
    bool Sortable, Aggregate? Aggregate, object? Options, ColumnLink? Link);

/// <param name="Today">「設定」の地域の今日。ガントの今日の線に使う。</param>
public sealed record ScreenResponse(
    string Id, string Name, IReadOnlyList<ScreenColumnResponse> Columns, IReadOnlyList<SortKey> InitialSort,
    ScreenPaging Paging, bool ShowTotals, bool HasKey, IReadOnlyList<Right> Rights, EditInfo? Edit, GanttInfo? Gantt, string Today,
    bool SearchOnOpen);

/// <summary>本人に見える列だけを使うガントの設定。</summary>
public sealed record GanttInfo(GanttUnit Unit, IReadOnlyList<GanttBar> Bars, IReadOnlyList<GanttMilestone> Milestones)
{
    /// <summary>見せない列を使う線とマイルストーンは除き、ラベルと色の決まりも外す（値を推測させないため）。</summary>
    /// <returns>ガントがないか、見えるものがなければ null。</returns>
    public static GanttInfo? For(ScreenView view)
    {
        var gantt = view.Config.Gantt;
        bool Visible(string? name) => name is not null && view.FindColumn(name) is not null;
        IReadOnlyList<GanttColorRule> Rules(IReadOnlyList<GanttColorRule> rules) => [.. rules.Where(x => Visible(x.Column))];
        var bars = gantt.Bars.Where(x => Visible(x.Start) && Visible(x.End))
            .Select(x => x with { Label = Visible(x.Label) ? x.Label : null, ColorRules = Rules(x.ColorRules) })
            .ToList();
        var milestones = gantt.Milestones.Where(x => Visible(x.Date)).Select(x => x with { ColorRules = Rules(x.ColorRules) }).ToList();
        return gantt.Enabled && bars.Count + milestones.Count > 0 ? new(gantt.Unit, bars, milestones) : null;
    }

    /// <summary>表示期間の最小を取る列と、最大を取る列。</summary>
    public (IReadOnlyList<string> Starts, IReadOnlyList<string> Ends) RangeColumns()
        => ([.. Bars.Select(x => x.Start).Concat(Milestones.Select(x => x.Date)).Distinct()],
            [.. Bars.Select(x => x.End).Concat(Milestones.Select(x => x.Date)).Distinct()]);
}

/// <summary>検索画面の内容と検索結果。管理者が書いた SQL と接続の情報は返さない。</summary>
public static partial class ScreensApi
{
    private const int MaxLimit = 1_000;
    internal const int MaxOptions = 1_000;

    public static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/screens/{id}");
        group.AddEndpointFilter(TranslateErrorsAsync);
        UserViewsApi.Map(group);
        ChangesApi.Map(group);
        ExportsApi.Map(group);
        PrintJobsApi.Map(group);

        group.MapGet("/", async (string id, HttpContext context, CancellationToken ct) =>
        {
            var screen = await OpenedScreen.OpenAsync(id, context, ct);
            var (config, view, access) = (screen.View.Config, screen.View, context.GetUserAccess());
            return new ScreenResponse(
                id,
                config.Name,
                [.. view.Columns.Select(x => new ScreenColumnResponse(
                    x.Name, x.Label, x.Type, x.Format, x.Width, x.Visible, x.Pinned, x.Filterable, x.Sortable, x.Aggregate,
                    x.Options switch { null => null, { Sql.Length: > 0 } => "remote", var o => o.Items },
                    // 見せない列の値が要るリンクは出さない
                    x.Link is { } link && LinkTemplate.ColumnsOf(link.Url).All(c => view.FindColumn(c) is not null) ? link : null))],
                [.. config.InitialSort.Where(x => view.FindColumn(x.Column) is { Sortable: true })],
                config.Paging,
                config.ShowTotals,
                config.Source.KeyColumns.Count > 0,
                [.. Enum.GetValues<Right>().Where(x => access.Can(new Resource(ResourceType.Screen, id), x).IsAllowed)],
                EditAccess.For(view, access)?.Info,
                GanttInfo.For(view),
                screen.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                config.SearchOnOpen);
        });

        group.MapPost("/rows", async (
            string id, RowsRequest body, HttpContext context, IScreenDatabase database, ScreenCursor cursor, RowKeyProtector rowKeys,
            ColumnDisplays displays, CancellationToken ct) =>
        {
            var screen = await OpenedScreen.OpenAsync(id, context, ct);
            var (requested, sort) = (body.Columns.WithoutNulls(), body.Sort.WithoutNulls());
            var query = screen.Query(body.Filter);
            Check(body, requested, sort, screen.View);
            // 行の印を作るため、版の列は見せない列でも取り出す（キーは並べ替えのために必ず取り出す）
            var edit = EditAccess.For(screen.View, context.GetUserAccess());
            var version = edit?.NeedsRowKeys == true ? screen.View.Config.Edit.VersionColumn : null;
            IReadOnlyList<string> columns = version is null || requested.Contains(version) ? requested : [.. requested, version];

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
            var watch = Stopwatch.StartNew();
            var result = await screen.ExecuteAsync(
                database, query.Rows(columns, sort, position is null ? body.Offset : 0, body.Limit + 1, position), ct);
            // 画面側の処理時間を、DB の時間と分けて測れるようにする（性能の確認用。値は本人の問い合わせの時間だけ）
            context.Response.Headers["Server-Timing"] = $"db;dur={watch.ElapsedMilliseconds}";
            var hasMore = result.Rows.Count > body.Limit;
            var rows = result.Rows.Take(body.Limit).ToList();
            var keys = edit?.NeedsRowKeys == true
                ? rows.Select(x => RowKeyOf(query.SelectedColumns(columns, sort), x, result, screen.View, version)).ToList()
                : null;
            return new RowsResponse(
                [.. rows.Select(x => x.Take(requested.Count).ToArray())],
                body.Offset,
                hasMore && PositionOf(query, columns, sort, result, body.Limit - 1, screen.View) is { } next
                    ? cursor.Protect(userId, id, hash, next)
                    : null,
                hasMore,
                keys is null ? null : [.. keys.Select(x => rowKeys.Protect(userId, id, screen.Version, x))],
                keys is null ? null : [.. keys.Select(x => rowKeys.Id(userId, id, screen.Version, x))],
                await displays.LabelsAsync(screen.View, requested, rows, ct));
        });

        group.MapPost("/count", async (
            string id, CountRequest body, HttpContext context, IScreenDatabase database, CancellationToken ct) =>
        {
            var screen = await OpenedScreen.OpenAsync(id, context, ct);
            var result = await screen.ExecuteAsync(database, screen.Query(body.Filter).Count(), ct);
            return new { count = long.Parse(result.Rows[0][0]!, System.Globalization.CultureInfo.InvariantCulture) };
        });

        group.MapPost("/totals", async (
            string id, TotalsRequest body, HttpContext context, IScreenDatabase database, CancellationToken ct) =>
        {
            var screen = await OpenedScreen.OpenAsync(id, context, ct);
            var query = screen.Query(body.Filter);
            string[] names = screen.View.Config.ShowTotals
                ? [.. screen.View.Columns.Where(x => x.Aggregate is not null).Select(x => x.Name)]
                : [];
            // ガントの表示期間も同じ問い合わせで取る（見える列だけ）
            var (starts, ends) = GanttInfo.For(screen.View)?.RangeColumns() ?? ([], []);
            var row = names.Length + starts.Count + ends.Count == 0
                ? []
                : (await screen.ExecuteAsync(database, query.Totals(names, starts, ends), ct)).Rows[0];
            var range = starts.Count + ends.Count == 0
                ? null
                : GanttRange.From(row.Skip(names.Length).Take(starts.Count), row.Skip(names.Length + starts.Count));
            return new { totals = names.Index().ToDictionary(x => x.Item, x => row[x.Index]), ganttRange = range };
        });

        group.MapGet("/options/{column}", async (
            string id, string column, HttpContext context, IExternalDatabase database, IScreenDatabase screens, CancellationToken ct) =>
        {
            var screen = await OpenedScreen.OpenAsync(id, context, ct);
            if (screen.View.FindColumn(column) is not { Options.Sql: { Length: > 0 } sql } definition)
            {
                return ApiProblems.NotFound();
            }

            List<OptionItem> items;
            try
            {
                items = await OutputRequest.QueryOptionsAsync(screen, sql, database, MaxOptions, ct);
            }
            catch (Exception ex) when (ex is ExternalDatabaseException or SqlTemplateException)
            {
                LogOptionsFailed(Logger(context), screen.View.Config.Name, column, ex.Message);
                return ApiProblems.Create(
                    StatusCodes.Status502BadGateway, ApiProblems.ExternalUnavailable, "選択肢を取得できませんでした。");
            }

            // 選択肢の SQL には行の制限が効かないため、見られる行にある値だけに絞る（ほかの部署の値などを見せない）
            if (screen.View.RowFilters.Count > 0 && items.Count > 0)
            {
                var values = items.Select(x => x.Value).Distinct().ToList();
                var filter = new FilterGroup(FilterOp.Or, [.. values.Chunk(FilterValidator.MaxValues)
                    .Select(x => new FilterCondition(definition.Name, FilterOperator.In, x))]);
                var found = await screen.ExecuteAsync(screens, screen.InternalQuery(filter).Values(definition.Name), ct);
                var visible = found.Rows.Select(x => OptionKey(x[0], definition.Type)).ToHashSet();
                items = [.. items.Where(x => visible.Contains(OptionKey(x.Value, definition.Type)))];
            }

            return Results.Ok(items);
        });
    }

    private static readonly System.Globalization.CultureInfo Invariant = System.Globalization.CultureInfo.InvariantCulture;

    /// <summary>選択肢の値と一覧の値を比べる形。数値は「1」と「1.00」を同じとみなす。</summary>
    private static string? OptionKey(string? value, ColumnType type)
        => type == ColumnType.Number && decimal.TryParse(value, System.Globalization.NumberStyles.Float, Invariant, out var number)
            ? number.ToString("G29", Invariant)
            : value;

    private static void Check(RowsRequest body, IReadOnlyList<string> columns, IReadOnlyList<SortKey> sort, ScreenView view)
    {
        OutputRequest.CheckVisible(columns, sort, view);
        var error = body switch
        {
            { Limit: < 1 or > MaxLimit } => new ConfigError("limit", $"行数は 1〜{MaxLimit:#,##0} で指定してください。"),
            { Offset: < 0 } => new("offset", "行の位置が正しくありません。"),
            _ => OutputRequest.Validate(columns, sort),
        };
        if (error is not null)
        {
            throw new ConfigValidationException([error]);
        }
    }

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

    private static RowKey RowKeyOf(
        IReadOnlyList<string> selected, IReadOnlyList<string?> row, ScreenResult result, ScreenView view, string? version)
    {
        CursorValue ValueOf(string name)
        {
            var i = selected.ToList().IndexOf(name);
            return new(row[i], result.Columns[i].DbType);
        }

        return new([.. view.Config.Source.KeyColumns.Select(ValueOf)], version is null ? null : ValueOf(version));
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
        catch (UserAttributeUnavailableException ex)
        {
            return ApiProblems.Create(StatusCodes.Status502BadGateway, ApiProblems.ExternalUnavailable, ex.Message);
        }
        catch (Exception ex) when (ex is QueryFailedException or SqlTemplateException)
        {
            var number = InquiryNumber.Of(http);
            LogQueryFailed(Logger(http), number, ex.Message);
            // 出力と印刷も同じ扱いにまとめているため、文言だけ操作に合わせる
            var action = http.Request.Path.Value switch
            {
                { } path when path.EndsWith("/exports", StringComparison.Ordinal) => "出力",
                { } path when path.EndsWith("/print-jobs", StringComparison.Ordinal) => "印刷の準備",
                _ => "検索",
            };
            return ApiProblems.Create(StatusCodes.Status500InternalServerError, ApiProblems.QueryFailed,
                $"{action}できませんでした。管理者に問い合わせ番号 {number} を伝えてください。");
        }
    }

    private static ILogger Logger(HttpContext context)
        => context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(ScreensApi));

    [LoggerMessage(LogLevel.Error, "問い合わせ番号 {Number}：{Reason}")]
    private static partial void LogQueryFailed(ILogger logger, string number, string reason);

    [LoggerMessage(LogLevel.Warning, "選択肢を取得できません。画面「{Screen}」の列「{Column}」：{Reason}")]
    private static partial void LogOptionsFailed(ILogger logger, string screen, string column, string reason);
}
