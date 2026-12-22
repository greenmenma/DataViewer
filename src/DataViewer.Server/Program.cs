using System.Text.Json.Serialization;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Identity;
using DataViewer.Core.Queries;
using DataViewer.Infrastructure.External;
using DataViewer.Server.Access;
using DataViewer.Server.Api;
using DataViewer.Server.Authentication;
using DataViewer.Server.Hosting;

var builder = WebApplication.CreateBuilder(args);
var dataDirectory = StorageStartup.Prepare(builder);
builder.Services.AddSingleton(InstanceId.FromDataDirectory(dataDirectory));
var authentication = AuthenticationStartup.Add(
    builder, StorageStartup.ReadStored<AuthenticationSettings>(dataDirectory, AuthenticationSettings.Key));
builder.Services.AddSingleton<IAccessEvaluator, BootstrapAdminAccessEvaluator>();
builder.Services.AddSingleton<ConnectionSecrets>();
builder.Services.AddSingleton<IExternalDatabase, ExternalDatabase>();
builder.Services.AddSingleton<IConfigValidator, ConnectionValidator>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false)));
builder.Services.AddProblemDetails();
// 開発環境でも、本文の形が違うときは例外ではなく 400 にする
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = false);
Csrf.Add(builder.Services);

var app = builder.Build();

app.UseSecurityHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment() && app.Configuration["Hosting:PathBase"] is { Length: > 0 } pathBase)
{
    // IIS のサブフォルダーに置いた状態を、開発中に再現する
    app.UsePathBase(pathBase);
}

if (authentication.Mode == AuthenticationMode.EntraId)
{
    app.UseCanonicalPathBase();
}

app.Use((context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.Headers.CacheControl = "no-cache, no-store";
    }

    return next(context);
});
app.UseSpaFiles();
app.UseRouting();
app.UseAuthentication();
app.UseMiddleware<AccessGate>();
app.UseAuthorization();
app.UseCsrfCheck();

app.MapApi();
app.MapSpa();

app.Run();

public partial class Program;
