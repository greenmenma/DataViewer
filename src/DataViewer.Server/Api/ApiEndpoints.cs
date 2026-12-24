using DataViewer.Core.Configuration;
using DataViewer.Core.Settings;
using DataViewer.Server.Api.Admin;

namespace DataViewer.Server.Api;

public static class ApiEndpoints
{
    public static void MapApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/health", () => new { status = "ok" }).AllowAnonymous();
        SessionApi.Map(api);
        SetupApi.Map(api);
        PagesApi.Map(api);
        IconsApi.Map(api);
        ScreensApi.Map(api);
        ExportsApi.MapDownload(api);
        PrintJobsApi.MapFind(api);

        // 管理者かどうかは AccessGate で確かめている
        var admin = api.MapGroup("/admin");
        admin.AddEndpointFilter(async (context, next) =>
        {
            // 画面からは送らないが、手で作った要求でも 500 にしない
            if (context.Arguments.Any(x => x is IValueInput { HasValue: false }))
            {
                return ApiProblems.Validation([new("value", "設定の内容がありません。")]);
            }

            try
            {
                return await next(context);
            }
            catch (SettingsConflictException ex)
            {
                return ApiProblems.Create(StatusCodes.Status409Conflict, ApiProblems.SettingsConflict, ex.Message);
            }
            catch (SelfLockoutException ex)
            {
                return ApiProblems.Create(StatusCodes.Status409Conflict, ApiProblems.SelfLockout, ex.Message);
            }
            catch (ConfigValidationException ex)
            {
                return ApiProblems.Validation(ex.Errors);
            }
        });
        SystemSettingsApi.Map(admin);
        AuthenticationSettingsApi.Map(admin);
        ConnectionsApi.Map(admin);
        Admin.ScreensApi.Map(admin);
        MenusApi.Map(admin);
        UserSourceApi.Map(admin);
        GroupsApi.Map(admin);
        PermissionsApi.Map(admin);
        HistoryApi.Map(admin);
        TransferApi.Map(admin);
        IconsApi.MapAdmin(admin);

        // 存在しない API に、画面の HTML を返さないようにする
        api.Map("/{**path}", () => Results.Problem(statusCode: StatusCodes.Status404NotFound));
    }
}
