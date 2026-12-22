using System.Net;
using DataViewer.Core.Access;
using Microsoft.Extensions.DependencyInjection;

namespace DataViewer.Integration.Tests;

public class SessionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task 許可された人はセッションを取得できる()
    {
        using var app = TestApp.SignedInAs(@"EXAMPLE\u1001", administrator: "U1001");

        var response = await app.CreateClient().GetAsync("/api/session", Ct);
        var session = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("U1001", session.GetProperty("userId").GetString());
        Assert.Equal("U1001", session.GetProperty("displayName").GetString());
        Assert.Equal("", session.GetProperty("department").GetString());
        Assert.Equal("データビュアー", session.GetProperty("systemName").GetString());
        Assert.True(session.GetProperty("showConfidential").GetBoolean());
        Assert.Equal("Confidential", session.GetProperty("confidentialText").GetString());
        Assert.True(session.GetProperty("isAdministrator").GetBoolean());
        Assert.NotEqual("", session.GetProperty("csrfToken").GetString());
    }

    [Fact]
    public async Task 管理者の指定は大文字小文字を区別しない()
    {
        using var app = TestApp.SignedInAs("U1001", administrator: "u1001");

        Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().GetAsync("/api/session", Ct)).StatusCode);
    }

    [Fact]
    public async Task 例外の詳細を返さない()
    {
        using var app = TestApp.SignedInAs("U1001", administrator: "U1001",
            s => s.AddSingleton<IAccessEvaluator, ThrowingEvaluator>());

        var response = await app.CreateClient().GetAsync("/api/session", Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.NotEqual("", (await response.ReadJsonAsync()).GetProperty("traceId").GetString());
        Assert.DoesNotContain(ThrowingEvaluator.Message, body);
        Assert.DoesNotContain(nameof(ThrowingEvaluator), body);
    }

    private sealed class ThrowingEvaluator : IAccessEvaluator
    {
        public const string Message = "internal-detail";

        public ValueTask<AccessDecision> EvaluateAsync(string userId, CancellationToken ct)
            => throw new InvalidOperationException(Message);
    }
}
