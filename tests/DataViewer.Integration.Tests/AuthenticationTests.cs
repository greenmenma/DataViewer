using System.Net;
using DataViewer.Core.Identity;
using DataViewer.Server.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.Testing;

namespace DataViewer.Integration.Tests;

public class AuthenticationTests
{
    private static AuthenticationSettings Add(AuthenticationSettings? stored, params string[] args)
        => AuthenticationStartup.Add(WebApplication.CreateBuilder(["--environment=Production", .. args]), stored);

    [Fact]
    public void 設定がなければWindows認証になる()
    {
        var actual = Add(null);

        Assert.Equal(new AuthenticationSettings(AuthenticationMode.Windows, new UserIdRule(), null), actual);
    }

    [Fact]
    public void 保存した設定を使う()
    {
        var stored = new AuthenticationSettings(
            AuthenticationMode.EntraId, new UserIdRule(StripUpnSuffix: true), new EntraIdSettings("tenant", "client", "oid"));

        Assert.Equal(stored, Add(stored));
    }

    [Fact]
    public void サーバーの設定ファイルがDBの設定より優先される()
    {
        var stored = new AuthenticationSettings(
            AuthenticationMode.EntraId, new UserIdRule(StripUpnSuffix: true), new EntraIdSettings("tenant", "client"));

        var actual = Add(stored, "--Authentication:Mode=Windows", "--Authentication:UserIdRule:Casing=Lower");

        Assert.Equal(AuthenticationMode.Windows, actual.Mode);
        // 設定ファイルにない項目は、保存した内容のまま
        Assert.Equal(new UserIdRule(StripUpnSuffix: true, Casing: UserIdCasing.Lower), actual.UserIdRule);
    }

    [Fact]
    public void 本番で開発用ログインを選ぶと起動しない()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => Add(null, "--Authentication:Mode=Development", "--Authentication:DevelopmentUserId=U1"));
        Assert.Contains("Development", ex.Message);
    }

    [Fact]
    public async Task 開発用ログインではCookieで利用者を切り替えられる()
    {
        await using var app = TestApp.SignedInAs("U1001", administrator: "U1002");
        var client = app.CreateClient(new() { HandleCookies = false });
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/session", TestContext.Current.CancellationToken)).StatusCode);

        client.DefaultRequestHeaders.Add("Cookie", "DataViewer.DevelopmentUser=U1002");
        var session = await client.GetJsonAsync("/api/session");
        Assert.Equal("U1002", session.GetProperty("userId").GetString());
    }

    [Theory]
    [InlineData("ClientId", "--Authentication:EntraId:TenantId=t")]
    [InlineData("TenantId", "--Authentication:EntraId:ClientId=c")]
    public void EntraIdの必須項目がないと起動しない(string missing, string arg)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Add(null, "--Authentication:Mode=EntraId", arg));
        Assert.Contains(missing, ex.Message);
    }

    [Fact]
    public async Task 未認証のAPIは転送せず401を返す()
    {
        using var app = new TestApp(
            ("Authentication:Mode", "EntraId"),
            ("Authentication:EntraId:TenantId", "00000000-0000-0000-0000-000000000000"),
            ("Authentication:EntraId:ClientId", "00000000-0000-0000-0000-000000000001"));
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/api/session", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
