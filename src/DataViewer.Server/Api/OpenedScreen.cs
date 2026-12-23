using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using DataViewer.Core.Settings;
using DataViewer.Server.Access;

namespace DataViewer.Server.Api;

/// <summary>閲覧できると確かめた検索画面。</summary>
internal sealed record OpenedScreen(ScreenView View, int Version, DateOnly Today, string ConnectionName)
{
    /// <summary>画面があり、閲覧できることを確かめてから、本人の見える範囲を返す。</summary>
    public static async Task<OpenedScreen> OpenAsync(string id, HttpContext context, CancellationToken ct)
    {
        var services = context.RequestServices;
        var snapshot = await services.GetRequiredService<IConfigStore>().GetSnapshotAsync(ct);
        if (snapshot.Find<ScreenConfig>(ConfigType.Screen, id) is not { } stored)
        {
            throw new ScreenRequestException(StatusCodes.Status404NotFound, ApiProblems.PageNotFound);
        }

        var access = context.GetUserAccess();
        var today = snapshot.GetToday(services.GetRequiredService<TimeProvider>());
        if (ScreenViewBuilder.Find(id, snapshot, access, today) is not { } view)
        {
            await services.GetRequiredService<AccessLogger>()
                .DeniedAsync(access.Profile.UserId, stored.Value.Path, ApiProblems.PermissionDenied);
            throw new ScreenRequestException(StatusCodes.Status403Forbidden, ApiProblems.PermissionDenied);
        }

        return new OpenedScreen(
            view,
            stored.Version,
            today,
            snapshot.Find<ConnectionConfig>(ConfigType.Connection, stored.Value.ConnectionId)?.Value.Name ?? "");
    }

    /// <summary>条件を確かめてから、問い合わせを組み立てる準備をする。</summary>
    public ScreenQuery Query(FilterNode? filter)
    {
        var node = filter ?? new FilterGroup(FilterOp.And, []);
        if (FilterValidator.ColumnsOf(node).Any(x => View.FindColumn(x) is not { Filterable: true }))
        {
            throw ScreenRequestException.Changed();
        }

        return QueryOf(node, View.Columns);
    }

    /// <summary>サーバーが自分で作る条件（選択肢を見られる行の値に絞るなど）。利用者が絞り込めない列も使える。</summary>
    public ScreenQuery InternalQuery(FilterNode filter)
        => QueryOf(filter, [.. View.Columns.Select(x => x with { Filterable = true })]);

    private ScreenQuery QueryOf(FilterNode node, IReadOnlyList<ScreenColumn> columns)
    {
        var errors = FilterValidator.Validate(node, columns);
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

/// <summary>画面に理由を返して終える。</summary>
internal sealed class ScreenRequestException(int status, string code, string? detail = null) : Exception(code)
{
    public int Status { get; } = status;

    public string Code { get; } = code;

    public string? Detail { get; } = detail;

    // 列名は、見られない列を探る手がかりになるため返さない
    public static ScreenRequestException Changed() => new(
        StatusCodes.Status409Conflict, ApiProblems.ScreenChanged, "この画面の内容が変わりました。画面を読み込み直してください。");
}
