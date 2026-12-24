using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Settings;
using DataViewer.Server.Access;
using DataViewer.Server.Authentication;
using Microsoft.AspNetCore.Antiforgery;

namespace DataViewer.Server.Api;

/// <summary>
/// 管理者が 1 人もいないときに、最初に開いた人が管理者になる。
/// システムの利用を許可されていない人も呼べるよう、入口の判定（AccessGate）の対象から外している。
/// </summary>
public static partial class SetupApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/setup");

        group.MapGet("", async (
            HttpContext context, ICurrentUser user, IConfigStore store, BootstrapAdministrators administrators,
            IAntiforgery antiforgery, CancellationToken ct) =>
        {
            var snapshot = await store.GetSnapshotAsync(ct);
            return new
            {
                CanClaimAdministrator = FirstAdministrator.IsOpen(snapshot, !administrators.IsEmpty),
                user.UserId,
                // 許可のない人はセッションを取れないため、管理者になる操作に使うトークンをここで渡す
                CsrfToken = antiforgery.GetAndStoreTokens(context).RequestToken!,
            };
        });

        group.MapPost("/administrator", async (
            ICurrentUser user, IConfigStore store, BootstrapAdministrators administrators, IUserAccessService access,
            ILoggerFactory loggers, CancellationToken ct) =>
        {
            var snapshot = await store.GetSnapshotAsync(ct);
            if (!FirstAdministrator.IsOpen(snapshot, !administrators.IsEmpty))
            {
                return Exists();
            }

            try
            {
                // 読んだ版のまま保存するので、同時に押した人のうち 1 人だけが保存できる
                await store.ApplyAsync(FirstAdministrator.Claim(snapshot, user.UserId), $"{user.UserId}（最初の管理者）", ct);
            }
            catch (SettingsConflictException)
            {
                return Exists();
            }

            access.Clear();
            LogClaimed(loggers.CreateLogger(typeof(SetupApi)), user.UserId);
            return Results.NoContent();
        });
    }

    private static IResult Exists()
        => ApiProblems.Create(StatusCodes.Status409Conflict, ApiProblems.AdministratorExists, "ほかの人が先に管理者になりました。");

    [LoggerMessage(LogLevel.Warning, "最初の管理者になりました {UserId}")]
    private static partial void LogClaimed(ILogger logger, string userId);
}
