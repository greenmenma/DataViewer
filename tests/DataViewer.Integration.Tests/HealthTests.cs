using System.Net;

namespace DataViewer.Integration.Tests;

public class HealthTests
{
    [Fact]
    public async Task Health_は認証なしで応答する()
    {
        // TestServer では Windows 認証が動かないため、今までどおり開発用ログインで起動する
        using var factory = new TestApp(("Authentication:Mode", "Development"), ("Authentication:DevelopmentUserId", "U1"));

        var response = await factory.CreateClient().GetAsync("/api/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
