using System.Diagnostics;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Exporting;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using DataViewer.Core.Settings;
using DataViewer.Server.Access;
using DataViewer.Server.Exporting;

namespace DataViewer.Server.Api;

/// <param name="Columns">出す列。この順に出す。</param>
public sealed record ExportRequest(
    FilterNode? Filter, IReadOnlyList<SortKey>? Sort, IReadOnlyList<string>? Columns, ExportFormat Format, CsvEncoding Encoding);

/// <param name="ExportId">GET /api/exports/{exportId} で受け取る番号。</param>
public sealed record ExportResponse(string ExportId, long Rows, string FileName);

/// <summary>
/// 出力は 2 段階にする。全件を一時ファイルに書き終えてから番号を返し、ファイルは別に受け取る。
/// 途中で失敗したときに壊れたファイルを渡さず、理由を画面に出せる。
/// </summary>
public static partial class ExportsApi
{
    /// <summary>全件を読み終えるまでの既定の制限時間（画面ごとの検索の制限時間では足りない）。</summary>
    public static readonly TimeSpan DefaultLimit = TimeSpan.FromMinutes(10);

    /// <summary>
    /// 制限時間。サーバーの設定 Export:LimitSeconds（30〜600 秒）で短くできる。
    /// App Service は応答のない要求を約 230 秒で切るため、そこでは 200 秒ほどにする。
    /// </summary>
    private static TimeSpan LimitOf(IConfiguration configuration)
        => configuration.GetValue<int?>("Export:LimitSeconds") is { } seconds
            ? TimeSpan.FromSeconds(Math.Clamp(seconds, 30, (int)DefaultLimit.TotalSeconds))
            : DefaultLimit;

    private static readonly char[] InvalidFileNameChars = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    public static void Map(RouteGroupBuilder screen)
        => screen.MapPost("/exports", async (
            string id, ExportRequest body, HttpContext context, IScreenDatabase database, IExternalDatabase options, ColumnDisplays displays,
            ISettingsStore settings, ExportStore store, TimeProvider time, IConfiguration configuration, CancellationToken ct) =>
        {
            var opened = await OpenedScreen.OpenAsync(id, context, ct);
            await OutputRequest.RequireAsync(opened, context, Right.Export);
            var (columns, sort) = (body.Columns.WithoutNulls(), body.Sort.WithoutNulls());
            OutputRequest.Check(columns, sort, opened.View);
            if (!Enum.IsDefined(body.Format) || !Enum.IsDefined(body.Encoding))
            {
                throw new ConfigValidationException([new("format", "出力の形式を選んでください。")]);
            }

            var query = opened.Query(body.Filter);
            var logger = Logger(context);
            var exportColumns = await OutputRequest.ExportColumnsAsync(opened, columns, options, displays, logger, ct);
            var system = (await settings.GetAsync<SystemSettings>(SystemSettings.Key, ct))?.Value ?? new SystemSettings();
            var userId = context.GetUserAccess().Profile.UserId;
            if (!store.TryBegin(userId))
            {
                throw new ScreenRequestException(StatusCodes.Status429TooManyRequests, ApiProblems.ExportBusy,
                    string.Create(System.Globalization.CultureInfo.InvariantCulture, $"出力は同時に {ExportStore.MaxRunningPerUser} 件までです。今の出力が終わってから、もう一度出力してください。"));
            }

            var watch = Stopwatch.StartNew();
            string? path = null;
            long rows;
            try
            {
                path = store.NewPath();
                rows = await WriteAsync(path, body, exportColumns, system, opened, query.All(columns, sort), database, LimitOf(configuration), ct);
            }
            catch
            {
                if (path is not null)
                {
                    ExportStore.Delete(path);
                }

                throw;
            }
            finally
            {
                store.End(userId);
            }

            var now = TimeZoneInfo.ConvertTime(time.GetUtcNow(), system.FindTimeZone());
            var fileName = FileNameOf(opened.View.Config.Name, now, body.Format);
            var contentType = body.Format == ExportFormat.Xlsx
                ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
                : "text/csv";
            LogExported(logger, userId, opened.View.Config.Name, body.Format, rows, watch.ElapsedMilliseconds);
            return new ExportResponse(store.Add(userId, path, fileName, contentType), rows, fileName);
        });

    public static void MapDownload(IEndpointRouteBuilder api)
        => api.MapGet("/exports/{exportId}", (string exportId, HttpContext context, ExportStore store) =>
        {
            if (store.Take(context.GetUserAccess().Profile.UserId, exportId) is not { } export)
            {
                return ApiProblems.Create(StatusCodes.Status404NotFound, ApiProblems.NotFoundCode,
                    "出力したファイルが見つかりません。受け取れるのは 1 回だけで、10 分を過ぎると消えます。もう一度出力してください。");
            }

            // 送り終えて閉じたらファイルを消す
            var stream = new FileStream(
                export.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 64 * 1024,
                FileOptions.Asynchronous | FileOptions.DeleteOnClose | FileOptions.SequentialScan);
            return Results.File(stream, export.ContentType, export.FileName);
        });

    private static async Task<long> WriteAsync(
        string path, ExportRequest body, IReadOnlyList<ExportColumn> columns, SystemSettings system, OpenedScreen screen,
        SqlStatement statement, IScreenDatabase database, TimeSpan limit, CancellationToken ct)
    {
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous);
        await using var writer = ExportWriters.Create(body.Format, file, columns, body.Encoding, system.CsvFormulaGuard, screen.View.Config.Name);
        try
        {
            await database.StreamAsync(screen.View.Config.ConnectionId, statement, limit, writer.WriteRowAsync, ct);
        }
        catch (QueryTimeoutException)
        {
            throw new ScreenRequestException(StatusCodes.Status504GatewayTimeout, ApiProblems.QueryTimeout,
                $"出力が {(limit.TotalSeconds % 60 == 0 ? $"{limit.TotalMinutes:0} 分" : $"{limit.TotalSeconds:0} 秒")}以内に終わりませんでした。条件を絞ってください。");
        }
        catch (ExternalDatabaseException)
        {
            throw new ScreenRequestException(StatusCodes.Status502BadGateway, ApiProblems.ExternalUnavailable,
                $"「{screen.ConnectionName}」に接続できません。しばらくしてから、もう一度お試しください。");
        }
        catch (ExportLimitException ex)
        {
            throw new ScreenRequestException(StatusCodes.Status400BadRequest, ApiProblems.ExportLimit, ex.Message);
        }

        await writer.CompleteAsync(ct);
        return writer.RowCount;
    }

    /// <summary>「{画面名}_{yyyyMMdd_HHmm}.xlsx」。ファイル名に使えない文字は「_」にする。</summary>
    private static string FileNameOf(string screenName, DateTimeOffset now, ExportFormat format)
    {
        var name = new string([.. screenName.Select(c => InvalidFileNameChars.Contains(c) || char.IsControl(c) ? '_' : c)]).Trim();
        var extension = format == ExportFormat.Xlsx ? "xlsx" : "csv";
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{(name.Length == 0 ? "export" : name)}_{now:yyyyMMdd_HHmm}.{extension}");
    }

    private static ILogger Logger(HttpContext context)
        => context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(ExportsApi));

    // 値は記録しない
    [LoggerMessage(LogLevel.Information, "出力 {UserId} {Screen} {Format} {Rows}行 {Elapsed}ms")]
    private static partial void LogExported(ILogger logger, string userId, string screen, ExportFormat format, long rows, long elapsed);
}
