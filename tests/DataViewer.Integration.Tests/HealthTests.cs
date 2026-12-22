using System.Net;

namespace DataViewer.Integration.Tests;

public class HealthTests
{
    [Fact]
    public async Task Health_は認証なしで応答する()
    {
        using var factory = new TestApp();

        var response = await factory.CreateClient().GetAsync("/api/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
