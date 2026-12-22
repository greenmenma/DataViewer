using System.Net;
using System.Text.Encodings.Web;
using DataViewer.Server.Hosting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataViewer.Integration.Tests;

public class SpaHostingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static TestApp CreateApp(string? pathBase = null)
        => TestApp.SignedInAs("U1001", administrator: "U1001", pathBase: pathBase);

    [Theory]
    [InlineData("", "<base href=\"/\">")]
    [InlineData("/DataViewer", "<base href=\"/DataViewer/\">")]
    [InlineData("/社内 表示", "<base href=\"/%E7%A4%BE%E5%86%85%20%E8%A1%A8%E7%A4%BA/\">")]
    public void baseを書き込む(string pathBase, string expected)
        => Assert.Equal(
            $"<head>{expected}</head>",
            SpaIndexRenderer.Render("<head><base href=\"/\"></head>", new PathString(pathBase)));

    [Fact]
    public void baseがない画面は配信せずに知らせる()
        => Assert.Throws<InvalidOperationException>(() => SpaIndexRenderer.Render("<head></head>", "/DataViewer"));

    [Theory]
    [InlineData("/DataViewer", "/DataViewer/")]
    [InlineData("/DataViewer/", "/DataViewer/")]
    [InlineData("/DataViewer/sales/orders", "/DataViewer/")]
    [InlineData("/dataviewer/sales/orders", "/dataviewer/")]
    public async Task 下の階層を直接開いても画面を返す(string path, string expectedBase)
    {
        using var app = CreateApp("/DataViewer");

        var response = await app.CreateClient().GetAsync(path, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains($"<base href=\"{expectedBase}\">", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task 存在しないAPIは画面ではなく404のJSONを返す()
    {
        using var app = CreateApp();

        var response = await app.CreateClient().GetAsync("/api/none", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("/assets/none.js")]
    [InlineData("/index.html")]
    public async Task 存在しない部品と書き換え前の画面は404を返す(string path)
    {
        using var app = CreateApp();

        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync(path, Ct)).StatusCode);
    }

    [Fact]
    public async Task 画面はキャッシュせず部品は長期キャッシュする()
    {
        using var app = CreateApp();
        var client = app.CreateClient();

        var index = await client.GetAsync("/", Ct);
        var asset = await client.GetAsync("/assets/index-abc.js", Ct);

        Assert.True(index.Headers.CacheControl?.NoStore);
        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
        Assert.Equal("public, max-age=31536000, immutable", asset.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/assets/index-abc.js")]
    [InlineData("/api/session")]
    public async Task 応答に保護用ヘッダが付く(string path)
    {
        using var app = CreateApp();

        var response = await app.CreateClient().GetAsync(path, Ct);

        Assert.Equal(
            "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'self'",
            Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
    }

    [Fact]
    public async Task 未ログインで画面を開くとログインへ進む()
    {
        // Windows 認証はテスト用のサーバーで動かないため、常に未ログインとなる方式に差し替える
        using var app = TestApp.SignedInAs("U1001", administrator: "U1001", s => s
            .AddAuthentication("Anonymous")
            .AddScheme<AuthenticationSchemeOptions, AnonymousHandler>("Anonymous", null));
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("/dataviewer/sales/orders?x=1", "/DataViewer/sales/orders?x=1")]
    [InlineData("/DATAVIEWER", "/DataViewer/")]
    public async Task EntraIdでは登録した大文字小文字のURLへ移す(string path, string expected)
    {
        using var app = new TestApp(
            ("Authentication:Mode", "EntraId"),
            ("Authentication:EntraId:TenantId", "00000000-0000-0000-0000-000000000000"),
            ("Authentication:EntraId:ClientId", "00000000-0000-0000-0000-000000000001"),
            ("Hosting:PathBase", "/DataViewer"));
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync(path, Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(expected, response.Headers.Location?.OriginalString);
    }

    private sealed class AnonymousHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            => Task.FromResult(AuthenticateResult.NoResult());
    }
}
