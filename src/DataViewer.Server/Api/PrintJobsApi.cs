using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using DataViewer.Core.Settings;
using DataViewer.Server.Access;
using DataViewer.Server.Exporting;

namespace DataViewer.Server.Api;

public enum PaperSize
{
    A4,
    A3,
}

public enum PaperOrientation
{
    Landscape,
    Portrait,
}

/// <param name="Condition">画面で作った条件の文（列と選択肢の表示名は画面が持っているため）。</param>
public sealed record PrintRequest(
    FilterNode? Filter, IReadOnlyList<SortKey>? Sort, IReadOnlyList<string>? Columns, string? Condition,
    PaperSize Paper, PaperOrientation Orientation, bool FitToPaper, bool WithGantt);

public sealed record PrintJobResponse(string JobId);

/// <summary>印刷する列。選択肢は、DB から取るものも中身を渡す（印刷画面で表示名を引くため）。</summary>
public sealed record PrintColumn(
    string Name, string Label, ColumnType Type, string? Format, int Width, bool Pinned, IReadOnlyList<OptionItem>? Options);

/// <param name="ConfidentialText">機密表示。表示しない設定なら null。</param>
/// <param name="PrintedAt">「設定」の地域の yyyy/MM/dd HH:mm。</param>
/// <param name="GanttColumns">ガントだけが使う列。Rows では Columns の後ろに続く。</param>
public sealed record PrintJob(
    string ScreenName, string SystemName, string? ConfidentialText, string Condition, string PrintedAt, string PrintedBy,
    IReadOnlyList<PrintColumn> Columns, IReadOnlyList<PrintColumn> GanttColumns, IReadOnlyList<IReadOnlyList<string?>> Rows,
    PaperSize Paper, PaperOrientation Orientation, bool FitToPaper, GanttInfo? Gantt);

/// <summary>印刷の内容を作って預かり、印刷専用画面に渡す。</summary>
public static partial class PrintJobsApi
{
    public const int MaxConditionLength = 2_000;

    private static readonly System.Globalization.CultureInfo Invariant = System.Globalization.CultureInfo.InvariantCulture;

    public static void Map(RouteGroupBuilder screen)
        => screen.MapPost("/print-jobs", async (
            string id, PrintRequest body, HttpContext context, IScreenDatabase database, IExternalDatabase options,
            ISettingsStore settings, PrintJobStore store, TimeProvider time, CancellationToken ct) =>
        {
            var opened = await OpenedScreen.OpenAsync(id, context, ct);
            await OutputRequest.RequireAsync(opened, context, Right.Print);
            var (columns, sort) = (body.Columns.WithoutNulls(), body.Sort.WithoutNulls());
            OutputRequest.Check(columns, sort, opened.View);
            if (body.Condition?.Length > MaxConditionLength)
            {
                throw new ConfigValidationException([new("condition", $"条件の文は {MaxConditionLength:#,##0} 文字以内にしてください。")]);
            }

            if (!Enum.IsDefined(body.Paper) || !Enum.IsDefined(body.Orientation))
            {
                throw new ConfigValidationException([new("paper", "用紙を選んでください。")]);
            }

            var system = (await settings.GetAsync<SystemSettings>(SystemSettings.Key, ct))?.Value ?? new SystemSettings();
            var gantt = body.WithGantt ? GanttInfo.For(opened.View) : null;
            IReadOnlyList<string> ganttColumns = gantt is null ? [] : [.. ColumnsOf(gantt).Distinct().Except(columns)];
            var query = opened.Query(body.Filter);
            IReadOnlyList<string> all = [.. columns, .. ganttColumns];

            // 上限より 1 行多く取り、超えるかを調べる
            var result = await opened.ExecuteAsync(database, query.Rows(all, sort, 0, system.PrintLimit + 1, null), ct);
            if (result.Rows.Count > system.PrintLimit)
            {
                var count = long.Parse((await opened.ExecuteAsync(database, query.Count(), ct)).Rows[0][0]!, Invariant);
                throw new ScreenRequestException(StatusCodes.Status400BadRequest, ApiProblems.PrintLimit,
                    string.Create(Invariant, $"印刷できるのは {system.PrintLimit:N0} 行までです（{count:N0} 行あります）。条件を絞ってください。"));
            }

            var labels = await OutputRequest.ExportColumnsAsync(opened, all, options, Logger(context), ct);
            PrintColumn ColumnOf(string name, int index)
            {
                var definition = opened.View.FindColumn(name)!;
                // 選択肢は印刷する行にある値の分だけを渡す。全部渡すと、行の制限で見えない値の表示名が漏れる
                var options = labels[index].Options;
                var present = options is null ? null : result.Rows.Select(x => x[index]).OfType<string>().ToHashSet((options as Dictionary<string, string>)?.Comparer ?? StringComparer.Ordinal);
                var items = options?.Where(x => present!.Contains(x.Key)).Select(x => new OptionItem(x.Key, x.Value)).ToList();
                return new(definition.Name, definition.Label, definition.Type, definition.Format, definition.Width, definition.Pinned, items);
            }

            var profile = context.GetUserAccess().Profile;
            var now = TimeZoneInfo.ConvertTime(time.GetUtcNow(), system.FindTimeZone());
            var job = new PrintJob(
                opened.View.Config.Name,
                system.SystemName,
                system.ShowConfidential ? system.ConfidentialText : null,
                string.IsNullOrWhiteSpace(body.Condition) ? "条件なし" : body.Condition,
                now.ToString("yyyy/MM/dd HH:mm", Invariant),
                string.IsNullOrWhiteSpace(profile.DisplayName) ? profile.UserId : profile.DisplayName,
                [.. columns.Select(ColumnOf)],
                [.. ganttColumns.Select((x, i) => ColumnOf(x, columns.Count + i))],
                [.. result.Rows.Select(x => x.Take(all.Count).ToArray())],
                body.Paper,
                body.Orientation,
                body.FitToPaper,
                gantt);
            LogPrinted(Logger(context), profile.UserId, job.ScreenName, job.Rows.Count);
            return new PrintJobResponse(store.Add(profile.UserId, job));
        });

    public static void MapFind(IEndpointRouteBuilder api)
        => api.MapGet("/print-jobs/{jobId}", (string jobId, HttpContext context, PrintJobStore store)
            => store.Find(context.GetUserAccess().Profile.UserId, jobId) is { } job
                ? Results.Ok(job)
                : ApiProblems.Create(StatusCodes.Status404NotFound, ApiProblems.NotFoundCode,
                    "印刷の内容が見つかりません。検索画面からもう一度印刷してください。"));

    /// <summary>ガントが使う列（線の開始・終了・ラベル、マイルストーン、色の決まり）。</summary>
    private static IEnumerable<string> ColumnsOf(GanttInfo gantt)
        => gantt.Bars.SelectMany(x => new[] { x.Start, x.End, x.Label }.Concat(x.ColorRules.Select(r => r.Column)))
            .Concat(gantt.Milestones.SelectMany(x => new[] { x.Date }.Concat(x.ColorRules.Select(r => r.Column))))
            .OfType<string>();

    private static ILogger Logger(HttpContext context)
        => context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(PrintJobsApi));

    // 値は記録しない
    [LoggerMessage(LogLevel.Information, "印刷 {UserId} {Screen} {Rows}行")]
    private static partial void LogPrinted(ILogger logger, string userId, string screen, int rows);
}
