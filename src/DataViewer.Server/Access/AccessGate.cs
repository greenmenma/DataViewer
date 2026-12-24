using DataViewer.Server.Api;
using DataViewer.Server.Authentication;

namespace DataViewer.Server.Access;

/// <summary>システムや設定画面の利用を許可されていない人からの API 呼び出しを、処理の手前で断る。</summary>
public sealed partial class AccessGate(RequestDelegate next, AccessLogger logger)
{
    public async Task InvokeAsync(HttpContext context, ICurrentUser user, IUserAccessService service, ILogger<AccessGate> log)
    {
        try
        {
            await CheckAsync(context, user, service, log);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // ブラウザーが途中で打ち切った（画面の移動、一覧のスクロール、読み直しなど）。返す相手がいないので静かに終える。
            // 外へ出すと、VS のデバッグでは TaskCanceledException で毎回止まってしまう
            LogAborted(log, context.Request.Path);
        }
    }

    private async Task CheckAsync(HttpContext context, ICurrentUser user, IUserAccessService service, ILogger<AccessGate> log)
    {
        // 未ログインは後段の認可が 401 にする。画面のファイルには利用者の情報を含めないため対象外
        if (context.User.Identity?.IsAuthenticated != true
            || !context.Request.Path.StartsWithSegments("/api")
            || context.Request.Path.StartsWithSegments("/api/health"))
        {
            await next(context);
            return;
        }

        string userId;
        try
        {
            userId = user.UserId;
        }
        catch (ArgumentException)
        {
            // 500 にせず、管理者が認証の設定（ID に使う項目、変換の決まり）を見直せるよう理由を返す
            LogUserIdMissing(log, context.User.Identity?.Name ?? "", context.Request.Path);
            await ApiProblems.Create(StatusCodes.Status403Forbidden, ApiProblems.UserIdMissing,
                "ログインの情報からユーザー ID を取り出せません。システム管理者に、認証の設定（ID に使う項目と変換の決まり）を確かめるよう依頼してください。")
                .ExecuteAsync(context);
            return;
        }

        // 管理者がいないときに最初の管理者になる操作は、システムの利用を許可される前に使う
        if (context.Request.Path.StartsWithSegments("/api/setup"))
        {
            await next(context);
            return;
        }

        var access = await service.GetAsync(userId, context.RequestAborted);
        if (!access.System.IsAllowed)
        {
            await logger.DeniedAsync(userId, context.Request.Path, ApiProblems.AccessDenied);
            // 管理者に許可を頼むときに伝えられるよう、変換した後の本人の ID だけを返す（システムの情報は返さない）
            await ApiProblems.Create(StatusCodes.Status403Forbidden, ApiProblems.AccessDenied, null, "userId", userId).ExecuteAsync(context);
            return;
        }

        if (context.Request.Path.StartsWithSegments("/api/admin") && !access.Administrator.IsAllowed)
        {
            await logger.DeniedAsync(userId, context.Request.Path, ApiProblems.AdminRequired);
            await ApiProblems.Create(StatusCodes.Status403Forbidden, ApiProblems.AdminRequired).ExecuteAsync(context);
            return;
        }

        context.Features.Set(access);
        await next(context);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "ブラウザーが要求を打ち切りました {Path}")]
    private static partial void LogAborted(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "ログインの情報からユーザー ID を取り出せません。ログイン名：{Name}、{Path}")]
    private static partial void LogUserIdMissing(ILogger logger, string name, string path);
}
