using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Infrastructure.Storage;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataViewer.Integration.Tests;

/// <summary>開発環境で、すべての設定を消してまっさらな状態に戻す。</summary>
public sealed class AppDataResetTests
{
    private const string Reset = "/api/admin/transfer/reset";
    private const string Backups = "/api/admin/transfer/backups";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>設定・アイコン・利用者の条件・履歴・記録を 1 件ずつ入れる。</summary>
    private static async Task FillAsync(TestApp app)
    {
        await app.Services.GetRequiredService<IConfigStore>().ApplyAsync(
            [new SaveConfig(ConfigType.Menu, "m1", new MenuConfig(null, 0, "販売", "", "", "", "", MenuLinkType.Page, "/sales"), 0)],
            "admin", Ct);
        await using var db = app.Services.GetRequiredService<Func<AppDbContext>>()();
        db.IconAssets.Add(new IconAssetEntity { Id = Guid.NewGuid(), Name = "a", ContentType = "image/png", Data = [1] });
        db.UserViews.Add(new UserViewEntity { Id = Guid.NewGuid(), UserId = "U1", ScreenId = "s", Name = "n", Json = "{}" });
        db.AccessLogs.Add(new AccessLogEntity { Id = Guid.NewGuid(), UserId = "U9", Path = "/api", Reason = "r", At = "2026-01-01" });
        db.DataChangeLogs.Add(new DataChangeLogEntity
        {
            Id = Guid.NewGuid(), UserId = "U1", ScreenId = "s", RowKeyJson = "{}", Action = "Update", ChangesJson = "{}",
            Result = "Succeeded", At = "2026-01-01",
        });
        await db.SaveChangesAsync(Ct);
    }

    private static async Task<int[]> CountsAsync(TestApp app)
    {
        await using var db = app.Services.GetRequiredService<Func<AppDbContext>>()();
        return
        [
            await db.ConfigDocuments.CountAsync(Ct), await db.ConfigHistories.CountAsync(Ct), await db.IconAssets.CountAsync(Ct),
            await db.AccessLogs.CountAsync(Ct), await db.UserViews.CountAsync(Ct), await db.DataChangeLogs.CountAsync(Ct),
        ];
    }

    [Fact]
    public async Task 開発環境ではすべての設定を消せる()
    {
        using var app = TestApp.SignedInAs("admin", "admin");
        var client = app.CreateClient();
        await FillAsync(app);
        Assert.All(await CountsAsync(app), x => Assert.True(x > 0));

        Assert.True((await client.GetJsonAsync(Backups)).GetProperty("canResetAll").GetBoolean());
        var response = await client.SendWithTokenAsync(HttpMethod.Post, Reset);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.All(await CountsAsync(app), x => Assert.Equal(0, x));
        Assert.Empty((await app.Services.GetRequiredService<IConfigStore>().GetSnapshotAsync(Ct)).Documents);
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(app.DataDirectory, "keys")));
    }

    [Fact]
    public async Task 消した後は再起動しなくても管理者がいない状態になる()
    {
        using var app = new TestApp(("Authentication:Mode", "Development"), ("Authentication:DevelopmentUserId", "U1"),
            ("Access:BootstrapAdministrators:0", ""));
        var client = app.CreateClient();
        var setup = await client.GetJsonAsync("/api/setup");
        var claim = new HttpRequestMessage(HttpMethod.Post, "/api/setup/administrator");
        claim.Headers.Add("X-CSRF-Token", setup.GetProperty("csrfToken").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(claim, Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.SendWithTokenAsync(HttpMethod.Post, Reset)).StatusCode);

        var session = await client.GetAsync("/api/session", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, session.StatusCode);
        Assert.Equal("system_access_denied", (await session.ReadJsonAsync()).GetProperty("code").GetString());
        Assert.True((await client.GetJsonAsync("/api/setup")).GetProperty("canClaimAdministrator").GetBoolean());
    }

    [Fact]
    public async Task 本番の環境では消せない()
    {
        // 本番では開発用ログインを使えないため、Windows 認証の代わりに決まった人でログインさせる
        using var app = new TestApp(("Authentication:Mode", "Windows"), ("Access:BootstrapAdministrators:0", "admin"))
        {
            Environment = "Production",
            ReplaceServices = s => s.PostConfigure<AuthenticationOptions>(
                o => o.SchemeMap["Negotiate"].HandlerType = typeof(FixedUser)),
        };
        var client = app.CreateClient();
        await FillAsync(app);

        Assert.False((await client.GetJsonAsync(Backups)).GetProperty("canResetAll").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendWithTokenAsync(HttpMethod.Post, Reset)).StatusCode);
        Assert.All(await CountsAsync(app), x => Assert.True(x > 0));
    }

    /// <summary>常に admin としてログインさせる。</summary>
    private sealed class FixedUser(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            => Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(
                new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin")], Scheme.Name)), Scheme.Name)));
    }
}
