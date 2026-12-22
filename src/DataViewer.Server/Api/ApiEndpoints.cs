using DataViewer.Core.Configuration;
using DataViewer.Core.Settings;
using DataViewer.Server.Access;
using DataViewer.Server.Api.Admin;

namespace DataViewer.Server.Api;

public static class ApiEndpoints
{
    public static void MapApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/health", () => new { status = "ok" }).AllowAnonymous();
        SessionApi.Map(api);
        PagesApi.Map(api);
        IconsApi.Map(api);

        var admin = api.MapGroup("/admin").AddEndpointFilter(async (context, next) =>
            context.HttpContext.GetUserAccess().Administrator.IsAllowed
                ? await next(context)
                : ApiProblems.Create(StatusCodes.Status403Forbidden, ApiProblems.AdminRequired));
        admin.AddEndpointFilter(async (context, next) =>
        {
            try
            {
                return await next(context);
            }
            catch (SettingsConflictException ex)
            {
                return ApiProblems.Create(StatusCodes.Status409Conflict, ApiProblems.SettingsConflict, ex.Message);
            }
            catch (ConfigValidationException ex)
            {
                return ApiProblems.Validation(ex.Errors);
            }
        });
        SystemSettingsApi.Map(admin);
        ConnectionsApi.Map(admin);
        MenusApi.Map(admin);
        IconsApi.MapAdmin(admin);

        // 存在しない API に、画面の HTML を返さないようにする
        api.Map("/{**path}", () => Results.Problem(statusCode: StatusCodes.Status404NotFound));
    }
}
