using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace DataViewer.Integration.Tests;

/// <summary>一時フォルダーをデータの置き場所にして、アプリ全体を起動する。</summary>
public sealed class TestApp(params (string Key, string? Value)[] settings) : WebApplicationFactory<Program>
{
    private readonly TempDirectory _temp = new();

    public string DataDirectory => _temp.Path;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Storage:DataDirectory", _temp.Path);
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _temp.Dispose();
        }
    }
}
