using System.Net;
using System.Text.Json;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace DataViewer.Integration.Tests;

/// <summary>画面に渡すガントの情報。</summary>
public sealed class GanttInfoTests : IDisposable
{
    private const string Url = "/api/screens/s1";

    private readonly FakeScreenDatabase _database = new();

    // 日本時間では 12 月 23 日
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-22T15:30:00Z", null));

    private readonly TestApp _app;

    public GanttInfoTests() => _app = TestApp.SignedInAs("U1", "admin", x =>
    {
        x.AddSingleton<IScreenDatabase>(_database);
        x.AddSingleton<TimeProvider>(_time);
    });

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _app.Dispose();

    private static readonly GanttConfig Gantt = new(true, GanttUnit.Week,
        [
            new("STARTS", "ENDS", "TASK", "green", [new("PROGRESS", "100", "gray"), new("COST", "0", "red")]),
            new("PLAN_S", "PLAN_E"),
        ],
        [new("DUE", GanttShape.Circle, "blue")]);

    private static ScreenConfig Config() => new(
        "工程", "/plan", "c", new(SourceMode.Sql, Sql: "SELECT * FROM T", KeyColumns: ["ID"]),
        [
            new("ID", "番号", ColumnType.Number),
            new("TASK", "工程", ColumnType.Text),
            new("STARTS", "開始", ColumnType.Date),
            new("ENDS", "終了", ColumnType.DateTime),
            new("PLAN_S", "計画開始", ColumnType.Date),
            new("PLAN_E", "計画終了", ColumnType.Date),
            new("DUE", "納期", ColumnType.Date),
            new("PROGRESS", "進捗", ColumnType.Number),
            new("COST", "原価", ColumnType.Number),
        ])
    {
        Gantt = Gantt,
    };

    private async Task SetUpAsync(ScreenRestriction? restriction = null)
    {
        var user = new Subject(SubjectType.User, "U1");
        await _app.Services.GetRequiredService<IConfigStore>().ApplyAsync(
        [
            new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig([new AccessRule(user, Effect.Allow)]), 0),
            new SaveConfig(ConfigType.Connection, "c", new ConnectionConfig("基幹DB", DatabaseProvider.SqlServer, "db", null, "D", false, false, new("reader", null), null), 0),
            new SaveConfig(ConfigType.Group, "g", new GroupConfig("派遣", "", [new UserListRule(["U1"])]), 0),
            new SaveConfig(ConfigType.Screen, "s1", restriction is null ? Config() : Config() with { Restrictions = [restriction] }, 0),
            new SaveConfig(ConfigType.Permissions, new Resource(ResourceType.Screen, "s1").Key,
                new PermissionsConfig([new PermissionEntry(user, Right.View, Effect.Allow)]), 0),
        ], "admin", Ct);
    }

    [Fact]
    public async Task 見せない列を使う線とラベルと色の決まりは本人に出さない()
    {
        await SetUpAsync(new("g", ["PLAN_E", "TASK", "COST"]));

        var gantt = (await _app.CreateClient().GetJsonAsync(Url)).GetProperty("gantt");

        Assert.Equal("week", gantt.GetProperty("unit").GetString());
        var bar = Assert.Single(gantt.GetProperty("bars").EnumerateArray());
        Assert.Equal("STARTS", bar.GetProperty("start").GetString());
        Assert.Equal(JsonValueKind.Null, bar.GetProperty("label").ValueKind);
        Assert.Equal(["PROGRESS"], bar.GetProperty("colorRules").EnumerateArray().Select(x => x.GetProperty("column").GetString()));
        Assert.Equal("circle", gantt.GetProperty("milestones")[0].GetProperty("shape").GetString());
    }

    [Fact]
    public async Task 見える線もマイルストーンもなければガントを出さない()
    {
        await SetUpAsync(new("g", ["STARTS", "PLAN_S", "DUE"]));

        Assert.Equal(JsonValueKind.Null, (await _app.CreateClient().GetJsonAsync(Url)).GetProperty("gantt").ValueKind);
    }

    [Fact]
    public async Task 画面の応答に設定の地域の今日を付ける()
    {
        await SetUpAsync();

        Assert.Equal("2026-12-23", (await _app.CreateClient().GetJsonAsync(Url)).GetProperty("today").GetString());
    }

    [Fact]
    public async Task 表示設定のガントの幅と単位と表示を保存して読める()
    {
        await SetUpAsync();
        var client = _app.CreateClient();
        var layout = new
        {
            columns = new[] { new { name = "ID", visible = true, width = 100 } },
            sort = Array.Empty<object>(),
            gantt = new { width = 99_999, unit = "month", visible = false },
        };

        Assert.Equal(HttpStatusCode.NoContent, (await client.SendWithTokenAsync(HttpMethod.Put, $"{Url}/layouts/current", layout)).StatusCode);

        var gantt = (await client.GetJsonAsync($"{Url}/layouts")).GetProperty("current").GetProperty("gantt");
        Assert.Equal(("month", false), (gantt.GetProperty("unit").GetString(), gantt.GetProperty("visible").GetBoolean()));
        // 幅は決まった範囲に収める
        Assert.Equal(4_000, gantt.GetProperty("width").GetInt32());
    }
}
