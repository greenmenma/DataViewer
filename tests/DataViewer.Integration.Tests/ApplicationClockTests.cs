using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Identity;
using DataViewer.Core.Queries;
using DataViewer.Core.Settings;
using DataViewer.Server.Access;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace DataViewer.Integration.Tests;

public sealed class ApplicationClockTests
{
    private static readonly FakeTimeProvider Time = new(DateTimeOffset.Parse("2026-12-21T15:30:00Z", null));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ConfigSnapshot Snapshot(string? timeZone, params ConfigDocument[] others)
        => new(1, [new SaveConfig(ConfigType.AppSetting, SystemSettings.Key, new SystemSettings { TimeZone = timeZone! }, 0).ToDocument(1), .. others]);

    [Theory]
    [InlineData("Asia/Tokyo", 22)]
    [InlineData("America/New_York", 21)]
    [InlineData(null, 22)]
    public void 今日の日付は設定した地域で決まる(string? timeZone, int day)
    {
        Assert.Equal(new DateOnly(2026, 12, day), Snapshot(timeZone).GetToday(Time));
        Assert.Equal(new DateOnly(2026, 12, 22), ConfigSnapshot.Empty.GetToday(Time));
    }

    [Fact]
    public async Task グループの今日も同じ地域で決まる()
    {
        using var app = TestApp.SignedInAs("U1", "admin");
        var database = new FakeExternalDatabase();
        var service = new UserAccessService(
            app.Services.GetRequiredService<IConfigStore>(), database, new BootstrapAdministrators([], new UserIdRule()), Time);
        var group = new SaveConfig(ConfigType.Group, "g", new GroupConfig("G", "", [new SqlPerUserRule("c", "SELECT 1 FROM T WHERE D = :today AND U = :userId")]), 0);

        await service.EvaluateFreshAsync("U1", Snapshot("Asia/Tokyo", group.ToDocument(1)), Ct);

        Assert.Equal(new DateTime(2026, 12, 22), Assert.Single(database.Queries).Parameters["today"]);
    }

    [Theory]
    [InlineData("Asia/Tokyo", true)]
    [InlineData("No/Where", false)]
    public async Task 地域は知っているものだけを保存できる(string timeZone, bool isValid)
    {
        using var app = TestApp.SignedInAs("U1", "U1");
        var client = app.CreateClient();

        var response = await client.PutWithTokenAsync("/api/admin/settings/system",
            new { value = new { systemName = "x", showConfidential = false, confidentialText = "", timeZone }, version = 0 });

        Assert.Equal(isValid, response.IsSuccessStatusCode);
        if (isValid)
        {
            Assert.Equal(timeZone, (await client.GetJsonAsync("/api/admin/settings/system")).GetProperty("value").GetProperty("timeZone").GetString());
        }
    }
}
