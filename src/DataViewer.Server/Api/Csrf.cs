using DataViewer.Server.Hosting;
using Microsoft.AspNetCore.Antiforgery;

namespace DataViewer.Server.Api;

/// <summary>他のサイトから、ログイン中の人になりすまして保存させる攻撃を防ぐ。</summary>
public static class Csrf
{
    public const string HeaderName = "X-CSRF-Token";

    public static void Add(IServiceCollection services)
    {
        services.AddAntiforgery();
        services.AddOptions<AntiforgeryOptions>().Configure<InstanceId>((o, instance) =>
        {
            o.HeaderName = HeaderName;
            instance.Apply(o.Cookie, "Csrf");
            o.Cookie.SameSite = SameSiteMode.Strict;
        });
    }

    /// <summary>/api への書き込みは、個々の API で指定しなくても必ずトークンを確かめる。</summary>
    public static IApplicationBuilder UseCsrfCheck(this IApplicationBuilder app)
        => app.Use(async (context, next) =>
        {
            var method = context.Request.Method;
            var isRead = HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method);
            if (!isRead && context.Request.Path.StartsWithSegments("/api"))
            {
                var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
                if (!await antiforgery.IsRequestValidAsync(context))
                {
                    await ApiProblems.Create(StatusCodes.Status400BadRequest, ApiProblems.CsrfInvalid)
                        .ExecuteAsync(context);
                    return;
                }
            }

            await next(context);
        });
}
