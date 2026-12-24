using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Identity;
using DataViewer.Core.Menus;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using DataViewer.Core.Transfer;
using DataViewer.Infrastructure.External;
using DataViewer.Infrastructure.Storage;
using DataViewer.Server.Access;
using DataViewer.Server.Api;
using DataViewer.Server.Api.Admin;
using DataViewer.Server.Authentication;
using DataViewer.Server.Exporting;
using DataViewer.Server.Hosting;

var builder = WebApplication.CreateBuilder(args);
var storage = StorageStartup.Prepare(builder);
var dataDirectory = storage.DataDirectory;
builder.Services.AddSingleton(InstanceId.FromDataDirectory(dataDirectory));
var authentication = AuthenticationStartup.Add(
    builder, StorageStartup.ReadStored<AuthenticationSettings>(storage, AuthenticationSettings.Key));
builder.Services.AddSingleton(BootstrapAdministrators.Create);
if (OperatingSystem.IsWindows() && authentication.Mode == AuthenticationMode.Windows)
{
    builder.Services.AddSingleton<IDirectoryDisplayNames>(x => new CachedDirectoryDisplayNames(
        OperatingSystem.IsWindows()
            ? new ActiveDirectoryDisplayNames(x.GetRequiredService<TimeProvider>(), x.GetRequiredService<ILogger<ActiveDirectoryDisplayNames>>())
            : new NoDirectoryDisplayNames(),
        x.GetRequiredService<TimeProvider>(), x.GetRequiredService<ILogger<CachedDirectoryDisplayNames>>()));
}
else
{
    builder.Services.AddSingleton<IDirectoryDisplayNames, NoDirectoryDisplayNames>();
}

builder.Services.AddSingleton<IUserAccessService, UserAccessService>();
builder.Services.AddSingleton<AccessLogger>();
builder.Services.AddSingleton<IConfigValidator, GroupValidator>();
builder.Services.AddSingleton<IConfigValidator, MenuValidator>();
builder.Services.AddSingleton<IConfigValidator, ScreenValidator>();
builder.Services.AddSingleton<IConfigValidator, UserSourceValidator>();
builder.Services.AddSingleton<IConfigValidator, PermissionValidator>();
builder.Services.AddScoped<ConfigWriter>();
builder.Services.AddSingleton<ConnectionSecrets>();
builder.Services.AddSingleton<IExternalDatabase, ExternalDatabase>();
builder.Services.AddSingleton<IScreenDatabase, ScreenDatabase>();
builder.Services.AddSingleton<ScreenCursor>();
builder.Services.AddSingleton(x => new RowKeyProtector(
    x.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(), Path.Combine(dataDirectory, "keys", "row-id.secret")));
builder.Services.AddSingleton<IScreenWriter, ScreenWriter>();
builder.Services.AddSingleton<DataChangeLogStore>();
builder.Services.AddSingleton<UserViewStore>();
builder.Services.AddSingleton(x => new ExportStore(Path.Combine(dataDirectory, "exports"), x.GetRequiredService<TimeProvider>()));
builder.Services.AddHostedService<ExportSweeper>();
builder.Services.AddSingleton<PrintJobStore>();
builder.Services.AddSingleton<IConfigValidator, ConnectionValidator>();
builder.Services.AddHttpClient(AuthenticationSettingsApi.MetadataClient, x => x.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddSingleton<ISettingsImporter, JsonSettingsImporter>();
builder.Services.AddSingleton<ISettingsImporter, LegacyXmlSettingsImporter>();
builder.Services.ConfigureHttpJsonOptions(o => ConfigJson.Configure(o.SerializerOptions));
// 画面に出す問い合わせ番号を、ログの各行と同じ短い形にそろえる
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context => context.ProblemDetails.Extensions["traceId"] = InquiryNumber.Of(context.HttpContext));
// 開発環境でも、本文の形が違うときは例外ではなく 400 にする
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = false);
Csrf.Add(builder.Services);

builder.Services.AddHostedService<ClientWatcher>();

var app = builder.Build();

app.UseInquiryNumber();
app.UseRequestAborted();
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
