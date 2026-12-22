using DataViewer.Server.Hosting;

var builder = WebApplication.CreateBuilder(args);
StorageStartup.Prepare(builder);

var app = builder.Build();

app.MapGet("/api/health", () => new { status = "ok" });

app.Run();

public partial class Program;
