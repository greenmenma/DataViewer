using DataViewer.Core.Identity;
using DataViewer.Server.Authentication;
using DataViewer.Server.Hosting;

var builder = WebApplication.CreateBuilder(args);
var dataDirectory = StorageStartup.Prepare(builder);
builder.Services.AddSingleton(InstanceId.FromDataDirectory(dataDirectory));
AuthenticationStartup.Add(
    builder, StorageStartup.ReadStored<AuthenticationSettings>(dataDirectory, AuthenticationSettings.Key));

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/api/health", () => new { status = "ok" }).AllowAnonymous();
app.Map("/api/{**path}", () => Results.Problem(statusCode: StatusCodes.Status404NotFound));

app.Run();

public partial class Program;
