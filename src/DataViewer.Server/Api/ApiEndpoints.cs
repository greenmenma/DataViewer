using DataViewer.Core.Access;
using Microsoft.AspNetCore.Http.Features;

namespace DataViewer.Server.Api;

public static class ApiEndpoints
{
    public static void MapApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/health", () => new { status = "ok" }).AllowAnonymous();
        SessionApi.Map(api);

        var admin = api.MapGroup("/admin").AddEndpointFilter(async (context, next) =>
            context.HttpContext.Features.GetRequiredFeature<AccessDecision>().IsAdministrator
                ? await next(context)
                : ApiProblems.Create(StatusCodes.Status403Forbidden, ApiProblems.AdminRequired));
        SystemSettingsApi.Map(admin);

        // 存在しない API に、画面の HTML を返さないようにする
        api.Map("/{**path}", () => Results.Problem(statusCode: StatusCodes.Status404NotFound));
    }
}
