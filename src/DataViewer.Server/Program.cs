var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/api/health", () => new { status = "ok" });

app.Run();

public partial class Program;
