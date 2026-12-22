using DataViewer.Core.Access;
using DataViewer.Core.Identity;
using DataViewer.Server.Access;
using DataViewer.Server.Api;
using DataViewer.Server.Authentication;
using DataViewer.Server.Hosting;

var builder = WebApplication.CreateBuilder(args);
var dataDirectory = StorageStartup.Prepare(builder);
builder.Services.AddSingleton(InstanceId.FromDataDirectory(dataDirectory));
AuthenticationStartup.Add(
    builder, StorageStartup.ReadStored<AuthenticationSettings>(dataDirectory, AuthenticationSettings.Key));
builder.Services.AddSingleton<IAccessEvaluator, BootstrapAdminAccessEvaluator>();
builder.Services.AddProblemDetails();
// 開発環境でも、本文の形が違うときは例外ではなく 400 にする
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = false);
Csrf.Add(builder.Services);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.Use((context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.Headers.CacheControl = "no-cache, no-store";
    }

    return next(context);
});
app.UseAuthentication();
app.UseMiddleware<AccessGate>();
app.UseAuthorization();
app.UseCsrfCheck();

app.MapApi();

app.Run();

public partial class Program;
