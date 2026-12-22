using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Server.IIS;

namespace DataViewer.Server.Hosting;

/// <summary>
/// Entra ID はログイン後に戻る URL の大文字と小文字を区別するが、IIS は区別しない。
/// 違う表記で開かれたときは、IIS に登録した表記の URL へ移してからログインさせる。
/// </summary>
public static class CanonicalPathBase
{
    public static void UseCanonicalPathBase(this WebApplication app)
    {
        var registered = app.Services.GetRequiredService<IServer>().Features
            .Get<IIISEnvironmentFeature>()?.ApplicationVirtualPath
            ?? (app.Environment.IsDevelopment() ? app.Configuration["Hosting:PathBase"] : null);
        if (string.IsNullOrEmpty(registered) || registered == "/")
        {
            return;
        }

        var canonical = new PathString(registered);
        app.Use((context, next) =>
        {
            var request = context.Request;
            if (!HttpMethods.IsGet(request.Method)
                || request.Path.StartsWithSegments("/api")
                || !request.PathBase.Equals(canonical, StringComparison.OrdinalIgnoreCase)
                || request.PathBase.Equals(canonical, StringComparison.Ordinal))
            {
                return next(context);
            }

            var path = request.Path.HasValue ? request.Path : new PathString("/");
            context.Response.Redirect(canonical.Add(path).ToUriComponent() + request.QueryString.ToUriComponent());
            return Task.CompletedTask;
        });
    }
}
