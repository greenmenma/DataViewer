namespace DataViewer.Server.Hosting;

/// <summary>
/// ブラウザーが途中で打ち切った要求（画面の移動、一覧のスクロール、読み直しなど）を、例外を外へ出さずに終える。
/// 返す相手はもういない。外へ出すと、VS のデバッグでは TaskCanceledException で毎回止まってしまう。
/// 静的ファイルや認証で起きた打ち切りも受けるため、いちばん外側に近いところに置く。
/// </summary>
public static partial class RequestAborted
{
    /// <summary>ASP.NET Core が打ち切りに使う状態コード（クライアントが閉じた）。</summary>
    public const int ClientClosedRequest = 499;

    public static IApplicationBuilder UseRequestAborted(this IApplicationBuilder app)
    {
        var logger = app.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RequestAborted).FullName!);
        return app.Use((context, next) => InvokeAsync(context, next, logger));
    }

    public static async Task InvokeAsync(HttpContext context, RequestDelegate next, ILogger logger)
    {
        try
        {
            await next(context);
        }
        // 本文を読む途中で打ち切られると、取り消しではなく入出力の例外になる
        catch (Exception e) when (e is OperationCanceledException or IOException && context.RequestAborted.IsCancellationRequested)
        {
            LogAborted(logger, context.Request.Path);
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = ClientClosedRequest;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "ブラウザーが要求を打ち切りました {Path}")]
    private static partial void LogAborted(ILogger logger, string path);
}
