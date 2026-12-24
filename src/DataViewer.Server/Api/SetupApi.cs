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
            IUserAccessService access, IAntiforgery antiforgery) =>
        {
            // 管理者がいないときだけ使う、手元の DB で終わる処理なので、ブラウザーが打ち切っても止めない
            var ct = CancellationToken.None;
            var snapshot = await store.GetSnapshotAsync(ct);
            return new
            {
                CanClaimAdministrator = FirstAdministrator.IsOpen(snapshot, !administrators.IsEmpty)
                    && await IsGrantedAsync(access, user.UserId, snapshot, ct),
                user.UserId,
                // 許可のない人はセッションを取れないため、管理者になる操作に使うトークンをここで渡す
                CsrfToken = antiforgery.GetAndStoreTokens(context).RequestToken!,
            };
        });

        group.MapPost("/administrator", async (
            ICurrentUser user, IConfigStore store, BootstrapAdministrators administrators, IUserAccessService access,
            ILoggerFactory loggers) =>
        {
            // 押した後に画面を離れても、管理者になる処理は最後まで終える
            var ct = CancellationToken.None;
            var snapshot = await store.GetSnapshotAsync(ct);
            if (!FirstAdministrator.IsOpen(snapshot, !administrators.IsEmpty))
            {
                return Exists();
            }

            if (!await IsGrantedAsync(access, user.UserId, snapshot, ct))
            {
                // 本人や所属グループへの拒否が残っていると、保存しても管理者になれず、ほかの人も押せなくなる
                return ApiProblems.Create(StatusCodes.Status409Conflict, ApiProblems.AdministratorBlocked,
                    "利用許可か設定画面の権限で、あなた（または所属するグループ）が拒否されているため、管理者になれません。"
                    + "サーバーの設定ファイルで管理者を指定してください。");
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

    /// <summary>管理者になる変更を当てた設定で、本人がシステムと設定画面を本当に使えるようになるか。</summary>
    private static async Task<bool> IsGrantedAsync(
        IUserAccessService access, string userId, ConfigSnapshot snapshot, CancellationToken ct)
    {
        var after = await access.EvaluateFreshAsync(userId, snapshot.With(FirstAdministrator.Claim(snapshot, userId)), ct);
        return after.System.IsAllowed && after.Administrator.IsAllowed;
    }

    private static IResult Exists()
        => ApiProblems.Create(StatusCodes.Status409Conflict, ApiProblems.AdministratorExists, "ほかの人が先に管理者になりました。");

    [LoggerMessage(LogLevel.Warning, "最初の管理者になりました {UserId}")]
    private static partial void LogClaimed(ILogger logger, string userId);
}
