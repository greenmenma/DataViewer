using System.Net;
using DataViewer.Core.Access;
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
            s => s.AddSingleton<IAccessEvaluator>(new FixedEvaluator(new AccessDecision(true, false))));

        var client = app.CreateClient();
        var response = await client.GetAsync("/api/admin/settings/system", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("admin_required", (await response.ReadJsonAsync()).GetProperty("code").GetString());
        Assert.False((await client.GetJsonAsync("/api/session")).GetProperty("isAdministrator").GetBoolean());
    }

    private sealed class FixedEvaluator(AccessDecision decision) : IAccessEvaluator
    {
        public ValueTask<AccessDecision> EvaluateAsync(string userId, CancellationToken ct) => new(decision);
    }
}
