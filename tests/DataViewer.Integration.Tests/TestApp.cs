using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace DataViewer.Integration.Tests;

/// <summary>一時フォルダーをデータの置き場所にして、アプリ全体を起動する。</summary>
public sealed class TestApp(params (string Key, string? Value)[] settings) : WebApplicationFactory<Program>
{
    private readonly TempDirectory _temp = new();

    public string DataDirectory => _temp.Path;

    /// <summary>本物の部品をテスト用に差し替える。</summary>
    public Action<IServiceCollection>? ReplaceServices { get; init; }

    /// <summary>指定した人でログイン済みにする。</summary>
    public static TestApp SignedInAs(
        string userId, string administrator, Action<IServiceCollection>? services = null)
        => new(
            ("Authentication:Mode", "Development"),
            ("Authentication:DevelopmentUserId", userId),
            ("Access:BootstrapAdministrators:0", administrator))
        {
            ReplaceServices = services,
        };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Storage:DataDirectory", _temp.Path);
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }

        if (ReplaceServices is not null)
        {
            builder.ConfigureTestServices(ReplaceServices);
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

public static class TestHttpExtensions
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<JsonElement> ReadJsonAsync(this HttpResponseMessage response)
        => await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    public static async Task<JsonElement> GetJsonAsync(this HttpClient client, string path)
    {
        var response = await client.GetAsync(path, Ct);
        response.EnsureSuccessStatusCode();
        return await response.ReadJsonAsync();
    }

    /// <summary>セッションから CSRF トークンを取り、付けて送る。</summary>
    public static async Task<HttpResponseMessage> PutWithTokenAsync(
        this HttpClient client, string path, object body, string sessionPath = "/api/session")
    {
        var session = await client.GetJsonAsync(sessionPath);
        var request = new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-Token", session.GetProperty("csrfToken").GetString());
        return await client.SendAsync(request, Ct);
    }
}
