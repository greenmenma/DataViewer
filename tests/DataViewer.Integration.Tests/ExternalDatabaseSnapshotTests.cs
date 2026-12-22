using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;
using Microsoft.Extensions.DependencyInjection;

namespace DataViewer.Integration.Tests;

public sealed class ExternalDatabaseSnapshotTests
{
    [Fact]
    public async Task 保存する前の接続を指定して問い合わせられる()
    {
        var ct = TestContext.Current.CancellationToken;
        using var app = TestApp.SignedInAs("admin", "admin");
        var database = app.Services.GetRequiredService<IExternalDatabase>();
        var after = ConfigSnapshot.Empty.With([new SaveConfig(ConfigType.Connection, "c",
            new ConnectionConfig("新", DatabaseProvider.Oracle, "h", null, "d", false, false, new("r", null), null), 0)]);

        async Task<string> FailAsync(IExternalDatabase x) => (await Assert.ThrowsAsync<ExternalDatabaseException>(() =>
            x.QueryAsync("c", SqlTemplate.Parse("SELECT 1 FROM DUAL"), new Dictionary<string, object?>(), 1, ct))).Message;

        Assert.Contains("見つかりません", await FailAsync(database));
        // 接続先は見つかり、パスワードがないことで止まる
        Assert.Contains("パスワード", await FailAsync(database.With(after)));
    }
}
