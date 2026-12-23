using System.Net;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Server.Access;
using Microsoft.Extensions.DependencyInjection;

namespace DataViewer.Integration.Tests;

public class AccessGateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task 許可のない人には理由コードだけを返す()
    {
        using var app = TestApp.SignedInAs("U9999", administrator: "U1001");

        var response = await app.CreateClient().GetAsync("/api/session", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("system_access_denied", (await response.ReadJsonAsync()).GetProperty("code").GetString());
        Assert.DoesNotContain("データビュアー", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task 許可のない人には変換した後の本人のユーザーIDを返す()
    {
        using var app = TestApp.SignedInAs("U9999", administrator: "U1001");

        var response = await app.CreateClient().GetAsync("/api/session", Ct);

        Assert.Equal("U9999", (await response.ReadJsonAsync()).GetProperty("userId").GetString());
    }

    [Fact]
    public async Task ログインの情報からユーザーIDを取り出せない人には理由を返す()
    {
        // Entra ID のトークンに ID に使う項目がない構成などで起きる
        using var app = new TestApp(
            ("Authentication:Mode", "Development"),
            ("Authentication:DevelopmentUserId", "@example.co.jp"),
            ("Authentication:UserIdRule:StripUpnSuffix", "true"),
            ("Access:BootstrapAdministrators:0", "U1001"));

        var response = await app.CreateClient().GetAsync("/api/session", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("user_id_missing", body.GetProperty("code").GetString());
        Assert.Contains("ユーザー ID を取り出せません", body.GetProperty("detail").GetString());
    }

    [Theory]
    [InlineData("/api/session")]
    [InlineData("/api/admin/settings/system")]
    [InlineData("/api/none")]
    public async Task 許可のない人は全APIで403になる(string path)
    {
        using var app = TestApp.SignedInAs("U9999", administrator: "U1001");

        Assert.Equal(HttpStatusCode.Forbidden, (await app.CreateClient().GetAsync(path, Ct)).StatusCode);
    }

    [Fact]
    public async Task 管理者でない人は設定のAPIを使えない()
    {
        using var app = TestApp.SignedInAs("U1002", administrator: "U1001",
            s => s.AddSingleton<IUserAccessService>(new FixedAccess()));

        var client = app.CreateClient();
        var response = await client.GetAsync("/api/admin/settings/system", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("admin_required", (await response.ReadJsonAsync()).GetProperty("code").GetString());
        Assert.False((await client.GetJsonAsync("/api/session")).GetProperty("isAdministrator").GetBoolean());
    }

    /// <summary>システムは利用できるが、管理者ではない人。</summary>
    private sealed class FixedAccess : IUserAccessService
    {
        public Task<UserAccess> GetAsync(string userId, CancellationToken ct)
            => EvaluateFreshAsync(userId, ConfigSnapshot.Empty.With([new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id,
                new AccessRulesConfig([new(new Subject(SubjectType.User, userId), Effect.Allow)]), 0)]), ct);

        public Task<UserAccess> EvaluateFreshAsync(string userId, ConfigSnapshot snapshot, CancellationToken ct)
            => Task.FromResult(new UserAccess(UserProfileLoader.Combine(userId, []), [], snapshot, false));

        public void Clear()
        {
        }
    }
}
