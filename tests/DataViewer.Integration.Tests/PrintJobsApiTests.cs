using System.Net;
using System.Text.Json;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using DataViewer.Core.Settings;
using DataViewer.Server.Api;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace DataViewer.Integration.Tests;

public sealed class PrintJobsApiTests : IDisposable
{
    private const string Url = "/api/screens/s1/print-jobs";

    private static readonly Resource Screen = new(ResourceType.Screen, "s1");

    private readonly FakeScreenDatabase _database = new()
    {
        OnExecute = (statement, _) => Task.FromResult(statement.Text.Contains("COUNT(*)", StringComparison.Ordinal)
            ? FakeScreenDatabase.Rows(["C:int"], ["12345"])
            : FakeScreenDatabase.Rows(["TASK:nvarchar", "AREA:nvarchar", "STARTS:date", "ENDS:date"],
                ["設計", "1", "2026-12-01", "2026-12-05"], ["製造", "2", "2026-12-06", null])),
    };

    private readonly FakeExternalDatabase _options = new()
    {
        // 99 は印刷する行にない（行の制限で見えない）値
        OnQuery = (_, _, _) => Task.FromResult(FakeExternalDatabase.Rows(["V", "L"], ["1", "東京"], ["99", "社外秘の地域"])),
    };

    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-23T01:05:00Z", null));

    private readonly TestApp _app;

    public PrintJobsApiTests() => _app = CreateApp("U1");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _app.Dispose();

    private TestApp CreateApp(string userId) => TestApp.SignedInAs(userId, "admin", x =>
    {
        x.AddSingleton<IScreenDatabase>(_database);
        x.AddSingleton<IExternalDatabase>(_options);
        x.AddSingleton<TimeProvider>(_time);
    });

    private static ScreenConfig Config() => new(
        "工程表", "/plan", "c", new(SourceMode.Sql, Sql: "SELECT * FROM T", KeyColumns: ["ID"]),
        [
            new("ID", "番号", ColumnType.Number, Pinned: true),
            new("TASK", "工程", ColumnType.Text, Width: 160),
            new("AREA", "地域", ColumnType.Text, Options: new(Sql: "SELECT V, L FROM AREAS")),
            new("STARTS", "開始", ColumnType.Date),
            new("ENDS", "終了", ColumnType.Date),
            new("SECRET", "秘密", ColumnType.Text),
        ])
    {
        Gantt = new(true, GanttUnit.Day, [new("STARTS", "ENDS", "TASK", ColorRules: [new("SECRET", "x", "red")])]),
    };

    /// <summary>U1 と U2 に閲覧を、U1 にだけ印刷を許可する。U1 には SECRET を見せない。</summary>
    private static async Task SetUpAsync(TestApp app, SystemSettings? system = null)
    {
        Subject[] users = [new(SubjectType.User, "U1"), new(SubjectType.User, "U2")];
        await app.Services.GetRequiredService<IConfigStore>().ApplyAsync(
        [
            new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig([.. users.Select(x => new AccessRule(x, Effect.Allow))]), 0),
            new SaveConfig(ConfigType.Connection, "c", new ConnectionConfig("基幹DB", DatabaseProvider.SqlServer, "h", null, "D", false, false, new("r", null), null), 0),
            new SaveConfig(ConfigType.Group, "g", new GroupConfig("社外", "", [new UserListRule(["U1"])]), 0),
            new SaveConfig(ConfigType.Screen, "s1", Config() with { Restrictions = [new("g", ["SECRET"], RowFilterSql: "OWNER = :userId")] }, 0),
            new SaveConfig(ConfigType.Permissions, Screen.Key, new PermissionsConfig(
            [
                .. users.Select(x => new PermissionEntry(x, Right.View, Effect.Allow)),
                new(users[0], Right.Print, Effect.Allow),
            ]), 0),
        ], "admin", Ct);
        if (system is not null)
        {
            await app.Services.GetRequiredService<ISettingsStore>().SaveAsync(SystemSettings.Key, system, 0, "admin", Ct);
        }
    }

    private Task SetUpAsync(SystemSettings? system = null) => SetUpAsync(_app, system);

    private static object Body(bool withGantt = false, string condition = "工程 が 設 を含む", string[]? columns = null) => new
    {
        filter = new { kind = "condition", column = "TASK", @operator = "contains", values = new[] { "設" } },
        sort = new[] { new { column = "STARTS", direction = "asc" } },
        columns = columns ?? ["TASK", "AREA"],
        condition,
        paper = "a4",
        orientation = "landscape",
        fitToPaper = true,
        withGantt,
    };

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, object body) => client.SendWithTokenAsync(HttpMethod.Post, Url, body);

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
        => (await response.ReadJsonAsync()).GetProperty("code").GetString();

    private static async Task<JsonElement> PrintAsync(HttpClient client, object body)
    {
        var response = await PostAsync(client, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var id = (await response.ReadJsonAsync()).GetProperty("jobId").GetString();
        return await client.GetJsonAsync($"/api/print-jobs/{id}");
    }

    [Fact]
    public async Task 条件と並び順と列のとおりに印刷の内容を作る()
    {
        await SetUpAsync();

        var job = await PrintAsync(_app.CreateClient(), Body());

        var statement = _database.Statements.Single();
        Assert.Contains("LIKE", statement.Text);
        Assert.Contains("OWNER = ", statement.Text);
        Assert.Contains("ORDER BY", statement.Text);
        // 上限より 1 行多く取り、超えるかを調べる
        Assert.Equal("5001", statement.Parameters.Single(x => x.Name == "l").Value);
        Assert.Equal(["TASK", "AREA"], job.GetProperty("columns").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
        Assert.Equal(160, job.GetProperty("columns")[0].GetProperty("width").GetInt32());
        // DB から取る選択肢も、表示名を引けるよう中身を渡す
        Assert.Equal("東京", job.GetProperty("columns")[1].GetProperty("options")[0].GetProperty("label").GetString());
        Assert.Equal("""[["設計","1"],["製造","2"]]""",
            JsonSerializer.Serialize(job.GetProperty("rows"), new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.Equal(("a4", "landscape", true), (job.GetProperty("paper").GetString(), job.GetProperty("orientation").GetString(), job.GetProperty("fitToPaper").GetBoolean()));
    }

    [Fact]
    public async Task 選択肢は印刷する行にある値の分だけを渡し行の制限の外の表示名を漏らさない()
    {
        await SetUpAsync();

        var job = await PrintAsync(_app.CreateClient(), Body());

        var options = job.GetProperty("columns")[1].GetProperty("options").EnumerateArray()
            .Select(x => (x.GetProperty("value").GetString(), x.GetProperty("label").GetString())).ToList();
        Assert.Equal([("1", "東京")], options);
    }

    [Fact]
    public void 預かる印刷の内容は本人ごとに新しい3件までにする()
    {
        var store = new DataViewer.Server.Exporting.PrintJobStore(_time);
        PrintJob Job(string name) => new(name, "データビュアー", null, "条件なし", "", "", [], [], [], PaperSize.A4, PaperOrientation.Landscape, true, null);
        var ids = Enumerable.Range(1, 4).Select(i => store.Add("U1", Job($"画面{i}"))).ToList();
        var other = store.Add("U2", Job("ほかの人"));

        Assert.Null(store.Find("U1", ids[0]));
        Assert.Equal(["画面2", "画面3", "画面4"], ids.Skip(1).Select(x => store.Find("U1", x)?.ScreenName));
        Assert.Equal("ほかの人", store.Find("U2", other)?.ScreenName);
    }

    [Fact]
    public async Task 印刷の権限がなければ断る()
    {
        using var other = CreateApp("U2");
        await SetUpAsync(other);

        var response = await PostAsync(other.CreateClient(), Body());

        Assert.Equal((HttpStatusCode.Forbidden, "permission_denied"), (response.StatusCode, await CodeAsync(response)));
        Assert.Empty(_database.Statements);
    }

    [Fact]
    public async Task 上限を超えたら件数と上限を示して断る()
    {
        await SetUpAsync(new SystemSettings(PrintLimit: 1));

        var response = await PostAsync(_app.CreateClient(), Body());

        Assert.Equal((HttpStatusCode.BadRequest, "print_limit"), (response.StatusCode, await CodeAsync(response)));
        Assert.Contains("印刷できるのは 1 行までです（12,345 行あります）。条件を絞ってください。", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task 見出しに必要な情報を入れる()
    {
        await SetUpAsync(new SystemSettings("受注システム", ShowConfidential: true, ConfidentialText: "社外秘"));

        var job = await PrintAsync(_app.CreateClient(), Body());

        Assert.Equal("受注システム", job.GetProperty("systemName").GetString());
        Assert.Equal("工程表", job.GetProperty("screenName").GetString());
        Assert.Equal("工程 が 設 を含む", job.GetProperty("condition").GetString());
        // 地域（既定は東京）の時刻
        Assert.Equal("2026/12/23 10:05", job.GetProperty("printedAt").GetString());
        Assert.False(string.IsNullOrEmpty(job.GetProperty("printedBy").GetString()));
        Assert.Equal("社外秘", job.GetProperty("confidentialText").GetString());

        await _app.Services.GetRequiredService<ISettingsStore>().SaveAsync(SystemSettings.Key, new SystemSettings(ShowConfidential: false), 1, "admin", Ct);
        var hidden = await PrintAsync(_app.CreateClient(), Body());
        Assert.Equal(JsonValueKind.Null, hidden.GetProperty("confidentialText").ValueKind);
    }

    [Fact]
    public async Task ガント付きならガントの列も取り見せない列は使わない()
    {
        await SetUpAsync();

        var job = await PrintAsync(_app.CreateClient(), Body(withGantt: true));

        // 印刷する列の後ろに、ガントだけが使う列を足す
        Assert.Equal(["STARTS", "ENDS"], job.GetProperty("ganttColumns").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
        Assert.Equal(4, job.GetProperty("rows")[0].GetArrayLength());
        var bar = Assert.Single(job.GetProperty("gantt").GetProperty("bars").EnumerateArray());
        Assert.Empty(bar.GetProperty("colorRules").EnumerateArray());
        Assert.DoesNotContain("SECRET", _database.Statements.Single().Text[..(_database.Statements.Single().Text.IndexOf("FROM", StringComparison.Ordinal))]);

        var without = await PrintAsync(_app.CreateClient(), Body(withGantt: false));
        Assert.Equal(JsonValueKind.Null, without.GetProperty("gantt").ValueKind);
        Assert.Empty(without.GetProperty("ganttColumns").EnumerateArray());
    }

    [Fact]
    public async Task 他人の番号と十分を過ぎた番号では開けない()
    {
        await SetUpAsync();
        var client = _app.CreateClient();
        var id = (await (await PostAsync(client, Body())).ReadJsonAsync()).GetProperty("jobId").GetString()!;

        var store = _app.Services.GetRequiredService<DataViewer.Server.Exporting.PrintJobStore>();
        Assert.Null(store.Find("U2", id));
        // 本人なら何度でも開ける（再読み込みのため）
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/print-jobs/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/print-jobs/{id}", Ct)).StatusCode);

        _time.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));

        var expired = await client.GetAsync($"/api/print-jobs/{id}", Ct);
        Assert.Equal(HttpStatusCode.NotFound, expired.StatusCode);
        Assert.Contains("印刷の内容が見つかりません。", await expired.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task 条件の文が長すぎたら断る()
    {
        await SetUpAsync();

        var response = await PostAsync(_app.CreateClient(), Body(condition: new string('あ', 2_001)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_database.Statements);
    }
}
