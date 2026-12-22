using DataViewer.Core.Access;
using DataViewer.Server.Api;
using DataViewer.Server.Authentication;

namespace DataViewer.Server.Access;

/// <summary>システムの利用を許可されていない人からの API 呼び出しを、処理の手前で断る。</summary>
public sealed partial class AccessGate(RequestDelegate next, ILogger<AccessGate> logger)
{
    public async Task InvokeAsync(HttpContext context, ICurrentUser user, IAccessEvaluator evaluator)
    {
        // 未ログインは後段の認可が 401 にする。画面のファイルには利用者の情報を含めないため対象外
        if (context.User.Identity?.IsAuthenticated != true
            || !context.Request.Path.StartsWithSegments("/api")
            || context.Request.Path.StartsWithSegments("/api/health"))
        {
            await next(context);
            return;
        }

        var userId = user.UserId;
        var decision = await evaluator.EvaluateAsync(userId, context.RequestAborted);
        if (!decision.IsAllowed)
        {
            LogDenied(userId, context.Request.Path, ApiProblems.AccessDenied);
            await ApiProblems.Create(StatusCodes.Status403Forbidden, ApiProblems.AccessDenied).ExecuteAsync(context);
            return;
        }

        context.Features.Set(decision);
        await next(context);
    }

    [LoggerMessage(LogLevel.Warning, "利用を拒否しました。ユーザー: {UserId}、URL: {Path}、理由: {Reason}")]
    private partial void LogDenied(string userId, PathString path, string reason);
}
