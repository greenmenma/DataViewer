using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace DataViewer.Integration.Tests;

public class SystemSettingsApiTests
{
    private const string Path = "/api/admin/settings/system";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static object Body(string systemName, int version = 0)
        => new { value = new { systemName, showConfidential = false, confidentialText = "社外秘" }, version };

    private static TestApp CreateApp() => TestApp.SignedInAs("U1001", administrator: "U1001");

    [Fact]
    public async Task CSRFトークンなしの保存は400になる()
    {
        using var app = CreateApp();
        var client = app.CreateClient();

        var response = await client.PutAsJsonAsync(Path, Body("変更後"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("csrf_invalid", (await response.ReadJsonAsync()).GetProperty("code").GetString());
        var current = await client.GetJsonAsync(Path);
        Assert.Equal("データビュアー", current.GetProperty("value").GetProperty("systemName").GetString());
        Assert.Equal(0, current.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task システム名を保存すると次のセッションに反映される()
    {
        using var app = CreateApp();
        var client = app.CreateClient();

        var response = await client.PutWithTokenAsync(Path, Body(" 受注ビューアー "));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, (await response.ReadJsonAsync()).GetProperty("version").GetInt32());
        var session = await client.GetJsonAsync("/api/session");
        Assert.Equal("受注ビューアー", session.GetProperty("systemName").GetString());
        Assert.False(session.GetProperty("showConfidential").GetBoolean());
        Assert.Equal("社外秘", session.GetProperty("confidentialText").GetString());
    }

    [Fact]
    public async Task 古い版での保存は409になる()
    {
        using var app = CreateApp();
        var client = app.CreateClient();
        await client.PutWithTokenAsync(Path, Body("先に保存"));

        var response = await client.PutWithTokenAsync(Path, Body("後から保存"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("settings_conflict", (await response.ReadJsonAsync()).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("", HttpStatusCode.BadRequest)]
    [InlineData("  　", HttpStatusCode.BadRequest)]
    [InlineData("100", HttpStatusCode.OK)]
    [InlineData("101", HttpStatusCode.BadRequest)]
    public async Task システム名は1文字から100文字まで(string input, HttpStatusCode expected)
    {
        using var app = CreateApp();
        var name = int.TryParse(input, out var length) ? new string('あ', length) : input;

        Assert.Equal(expected, (await app.CreateClient().PutWithTokenAsync(Path, Body(name))).StatusCode);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "value": { "systemName": null }, "version": 0 }""")]
    [InlineData("""{ "value": { "systemName": "名前", "confidentialText": null }, "version": 0 }""")]
    [InlineData("""{ "value": { "systemName": "名前" }, "version": -1 }""")]
    [InlineData("これはJSONではない")]
    public async Task 形の合わない本文は400になる(string json)
    {
        using var app = CreateApp();
        var client = app.CreateClient();
        var token = (await client.GetJsonAsync("/api/session")).GetProperty("csrfToken").GetString();
        var request = new HttpRequestMessage(HttpMethod.Put, Path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-CSRF-Token", token);

        var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task URLの大文字小文字が変わっても保存できる()
    {
        using var app = TestApp.SignedInAs("U1001", administrator: "U1001",
            s => s.AddSingleton<IStartupFilter>(new PathBaseFilter("/DataViewer")));
        var client = app.CreateClient();

        var response = await client.PutWithTokenAsync(
            "/DataViewer" + Path, Body("変更後"), sessionPath: "/dataviewer/api/session");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>IIS のサブフォルダーに置いた状態を再現する。</summary>
    private sealed class PathBaseFilter(string pathBase) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
            => app =>
            {
                app.UsePathBase(pathBase);
                next(app);
            };
    }
}
