using System.Net;
using System.Text;
using System.Text.Json;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Identity;
using DataViewer.Core.Menus;
using DataViewer.Core.Queries;
using DataViewer.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace DataViewer.Integration.Tests;

public sealed class TransferApiTests : IDisposable
{
    private const string Export = "/api/admin/transfer/export";
    private const string Preview = "/api/admin/transfer/import/preview";
    private const string Apply = "/api/admin/transfer/import/apply";

    private readonly List<TestApp> _apps = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        foreach (var app in _apps)
        {
            app.Dispose();
        }
    }

    private (TestApp App, HttpClient Client) Start(string userId = "admin")
    {
        var app = TestApp.SignedInAs(userId, "admin");
        _apps.Add(app);
        return (app, app.CreateClient());
    }

    private static Task<ConfigSnapshot> SaveAsync(TestApp app, params ConfigChange[] changes)
        => app.Services.GetRequiredService<IConfigStore>().ApplyAsync(changes, "admin", Ct);

    private static ValueTask<ConfigSnapshot> SnapshotAsync(TestApp app)
        => app.Services.GetRequiredService<IConfigStore>().GetSnapshotAsync(Ct);

    private static SaveConfig Menu(string id, string name, string iconId = "builtin:folder")
        => new(ConfigType.Menu, id, new MenuConfig(null, 1, name, "", "#2F7D5B", "#FFFFFF", iconId, MenuLinkType.Page, "/" + id), 0);

    private static SaveConfig Connection(string host, string? password)
        => new(ConfigType.Connection, "c1",
            new ConnectionConfig("受注DB", DatabaseProvider.SqlServer, host, null, "orders", false, true, new("reader", password), null), 0);

    private static async Task<string> ExportAsync(HttpClient client, bool includeUserViews = true)
    {
        var response = await client.SendWithTokenAsync(HttpMethod.Post, Export, new { includeUserViews });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    private static MultipartFormDataContent Form(string file, string format = "json", long? baseRevision = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(format), "format" },
            { new ByteArrayContent(Encoding.UTF8.GetBytes(file)), "file", "settings.json" },
        };
        if (baseRevision is { } revision)
        {
            form.Add(new StringContent(revision.ToString(System.Globalization.CultureInfo.InvariantCulture)), "baseRevision");
        }

        return form;
    }

    [Fact]
    public async Task 書き出しにパスワードと認証の設定が入らない()
    {
        var (app, client) = Start();
        await SaveAsync(app,
            Connection("db1", "暗号のパスワード"),
            new SaveConfig(ConfigType.AppSetting, AuthenticationSettings.Key,
                new AuthenticationSettings(AuthenticationMode.Windows, new UserIdRule(), null), 0));

        var response = await client.SendWithTokenAsync(HttpMethod.Post, Export, new { includeUserViews = true });
        var body = await response.Content.ReadAsStringAsync(Ct);

        Assert.DoesNotContain("protectedPassword", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("暗号のパスワード", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"authentication\"", body, StringComparison.Ordinal);
        Assert.Contains("受注DB", body, StringComparison.Ordinal);
        Assert.StartsWith("dataviewer-settings_", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 利用者の条件を含めるかを選べる()
    {
        var (app, client) = Start();
        await app.Services.GetRequiredService<UserViewStore>()
            .CreateAsync(new UserViewScope("U9", "s1", UserViewKind.Filter), "今月", "{}", Ct);

        using var without = JsonDocument.Parse(await ExportAsync(client, includeUserViews: false));
        using var with = JsonDocument.Parse(await ExportAsync(client, includeUserViews: true));

        Assert.Equal(JsonValueKind.Null, without.RootElement.GetProperty("userViews").ValueKind);
        Assert.Equal("今月", with.RootElement.GetProperty("userViews")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task 書き出したファイルを別の環境に取り込める()
    {
        var (source, sourceClient) = Start();
        var iconId = Guid.CreateVersion7();
        await using (var db = AppDatabase.Open(source.DataDirectory))
        {
            db.IconAssets.Add(new IconAssetEntity { Id = iconId, Name = "箱.svg", ContentType = "image/svg+xml", Data = "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray() });
            await db.SaveChangesAsync(Ct);
        }

        await SaveAsync(source, Menu("m1", "売上", $"asset:{iconId}"), Connection("db1", "暗号"),
            new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id,
                new AccessRulesConfig([new(new Subject(SubjectType.User, "U9"), Effect.Allow)]), 0));
        await source.Services.GetRequiredService<UserViewStore>()
            .CreateAsync(new UserViewScope("U9", "s1", UserViewKind.Filter), "今月", """{"op":"and"}""", Ct);
        var file = await ExportAsync(sourceClient);

        var (target, client) = Start();
        await SaveAsync(target, Menu("old", "消えるメニュー"));
        var preview = await (await client.SendWithTokenAsync(HttpMethod.Post, Preview, Form(file))).ReadJsonAsync();

        Assert.True(preview.GetProperty("canApply").GetBoolean());
        var menus = preview.GetProperty("summary").EnumerateArray().Single(x => x.GetProperty("type").GetString() == "menu");
        Assert.Equal((1, 1), (menus.GetProperty("added").GetInt32(), menus.GetProperty("deleted").GetInt32()));
        Assert.Equal(1, preview.GetProperty("icons").GetInt32());
        Assert.Equal(1, preview.GetProperty("userViews").GetInt32());
        var note = Assert.Single(preview.GetProperty("notes").EnumerateArray());
        Assert.Equal(("review", "接続「受注DB」：パスワードを入力し直してください。"),
            (note.GetProperty("level").GetString(), note.GetProperty("message").GetString()));

        var revision = preview.GetProperty("baseRevision").GetInt64();
        var applied = await client.SendWithTokenAsync(HttpMethod.Post, Apply, Form(file, baseRevision: revision));
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);

        var after = await SnapshotAsync(target);
        Assert.Equal("売上", after.Find<MenuConfig>(ConfigType.Menu, "m1")!.Value.Name);
        Assert.Null(after.Find<MenuConfig>(ConfigType.Menu, "old"));
        Assert.Null(after.Find<ConnectionConfig>(ConfigType.Connection, "c1")!.Value.Read!.ProtectedPassword);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/icons/{iconId}", Ct)).StatusCode);
        var views = await target.Services.GetRequiredService<UserViewStore>()
            .ListAsync(new UserViewScope("U9", "s1", UserViewKind.Filter), Ct);
        Assert.Equal(("今月", """{"op":"and"}"""), (Assert.Single(views).Name, views[0].Json));
    }

    [Fact]
    public async Task 確認の後に設定が変わったら反映しない()
    {
        var (app, client) = Start();
        var file = await ExportAsync(client);
        var preview = await (await client.SendWithTokenAsync(HttpMethod.Post, Preview, Form(file))).ReadJsonAsync();
        await SaveAsync(app, Menu("m1", "あとから足した"));

        var response = await client.SendWithTokenAsync(HttpMethod.Post, Apply, Form(file, baseRevision: preview.GetProperty("baseRevision").GetInt64()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("settings_changed", (await response.ReadJsonAsync()).GetProperty("code").GetString());
        Assert.NotNull((await SnapshotAsync(app)).Find<MenuConfig>(ConfigType.Menu, "m1"));
    }

    [Fact]
    public async Task 壊れたファイルは400で何も変えない()
    {
        var (app, client) = Start();
        var before = (await SnapshotAsync(app)).Revision;

        var preview = await client.SendWithTokenAsync(HttpMethod.Post, Preview, Form("壊れたファイル"));
        var apply = await client.SendWithTokenAsync(HttpMethod.Post, Apply, Form("壊れたファイル", baseRevision: before));

        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (preview.StatusCode, apply.StatusCode));
        Assert.Equal("import_format", (await preview.ReadJsonAsync()).GetProperty("code").GetString());
        Assert.Equal(before, (await SnapshotAsync(app)).Revision);
    }

    [Fact]
    public async Task 分からない種類の利用者の条件は取り込まない()
    {
        var (_, client) = Start();
        var file = await ExportAsync(client);
        var node = System.Text.Json.Nodes.JsonNode.Parse(file)!;
        node["userViews"] = new System.Text.Json.Nodes.JsonArray(
            new System.Text.Json.Nodes.JsonObject { ["userId"] = "U9", ["screenId"] = "s1", ["kind"] = "Unknown", ["name"] = "x", ["json"] = "{}" });

        var response = await client.SendWithTokenAsync(HttpMethod.Post, Preview, Form(node.ToJsonString()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("分からない表示設定の種類があります：Unknown", (await response.ReadJsonAsync()).GetProperty("detail").GetString());
    }

    private static string WithUserViews(string file, params System.Text.Json.Nodes.JsonObject[] views)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(file)!;
        node["userViews"] = new System.Text.Json.Nodes.JsonArray(views);
        return node.ToJsonString();
    }

    private static System.Text.Json.Nodes.JsonObject View(string userId = "U9", string screenId = "s1", string name = "今月", string json = "{}")
        => new() { ["userId"] = userId, ["screenId"] = screenId, ["kind"] = "Filter", ["name"] = name, ["json"] = json };

    public static TheoryData<string, string> BadUserViews => new()
    {
        { "壊れた中身", "利用者が保存した条件「今月」（U9）の内容が読めません。" },
        { "大文字だけ違う名前", "利用者が保存した条件が重なっています：U9 の「daily」" },
        { "長すぎる名前", "利用者が保存した条件の名前か ID が長すぎます：U9" },
    };

    [Theory]
    [MemberData(nameof(BadUserViews))]
    public async Task 保存先に入らない利用者の条件は確認の段階で断る(string kind, string message)
    {
        var (_, client) = Start();
        var file = await ExportAsync(client);
        file = kind switch
        {
            "壊れた中身" => WithUserViews(file, View(json: "{ 壊れた")),
            "大文字だけ違う名前" => WithUserViews(file, View(name: "Daily"), View(name: "daily")),
            _ => WithUserViews(file, View(name: new string('x', 101))),
        };

        var response = await client.SendWithTokenAsync(HttpMethod.Post, Preview, Form(file));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(message, (await response.ReadJsonAsync()).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task 反映の前に今の設定をバックアップの場所に書き出す()
    {
        var (app, client) = Start();
        var file = await ExportAsync(client);
        await SaveAsync(app, Menu("m1", "取り込む前のメニュー"));
        await app.Services.GetRequiredService<UserViewStore>()
            .CreateAsync(new UserViewScope("U9", "s1", UserViewKind.Filter), "今月", "{}", Ct);
        var revision = (await (await client.SendWithTokenAsync(HttpMethod.Post, Preview, Form(file))).ReadJsonAsync())
            .GetProperty("baseRevision").GetInt64();

        var applied = await (await client.SendWithTokenAsync(HttpMethod.Post, Apply, Form(file, baseRevision: revision))).ReadJsonAsync();

        var name = applied.GetProperty("savedAs").GetString()!;
        Assert.Matches(@"^before-import_\d{8}_\d{6}\.json$", name);
        var saved = await File.ReadAllTextAsync(Path.Combine(app.DataDirectory, "backups", name), Ct);
        Assert.Contains("取り込む前のメニュー", saved, StringComparison.Ordinal);
        Assert.Contains("今月", saved, StringComparison.Ordinal);
        // 書き出したファイルは、日ごとのバックアップの世代に数えない
        var list = await (await client.GetAsync("/api/admin/transfer/backups", Ct)).ReadJsonAsync();
        Assert.Empty(list.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task 同じ秒に2回反映しても先の控えを上書きしない()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(DateTimeOffset.Parse("2026-12-23T01:00:00Z", null));
        var app = TestApp.SignedInAs("admin", "admin", x => x.AddSingleton<TimeProvider>(time));
        _apps.Add(app);
        var client = app.CreateClient();
        var file = await ExportAsync(client);
        var names = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            var revision = (await (await client.SendWithTokenAsync(HttpMethod.Post, Preview, Form(file))).ReadJsonAsync())
                .GetProperty("baseRevision").GetInt64();
            var applied = await (await client.SendWithTokenAsync(HttpMethod.Post, Apply, Form(file, baseRevision: revision))).ReadJsonAsync();
            names.Add(applied.GetProperty("savedAs").GetString()!);
        }

        Assert.Equal(["before-import_20261223_100000.json", "before-import_20261223_100000_2.json"], names);
    }

    [Fact]
    public async Task 本人を指定したIDはこの環境の変換規則で変える()
    {
        var (source, sourceClient) = Start();
        await SaveAsync(source, new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id,
            new AccessRulesConfig([new(new Subject(SubjectType.User, @"CORP\u9"), Effect.Deny)]), 0));
        var file = await ExportAsync(sourceClient);
        var (target, client) = Start();

        var preview = await (await client.SendWithTokenAsync(HttpMethod.Post, Preview, Form(file))).ReadJsonAsync();
        await client.SendWithTokenAsync(HttpMethod.Post, Apply, Form(file, baseRevision: preview.GetProperty("baseRevision").GetInt64()));

        Assert.Contains(preview.GetProperty("notes").EnumerateArray(),
            x => x.GetProperty("message").GetString()!.StartsWith(@"本人を指定したユーザー ID を、この環境の変換規則に合わせて変えました（CORP\u9 → U9）", StringComparison.Ordinal));
        var rules = (await SnapshotAsync(target)).Find<AccessRulesConfig>(ConfigType.AccessRules, AccessRulesConfig.Id)!.Value;
        Assert.Equal("U9", Assert.Single(rules.Rules).Subject.Id);
    }

    [Fact]
    public async Task 取り込みによる変更は履歴で見分けられる()
    {
        var (app, client) = Start();
        var file = await ExportAsync(client);
        await SaveAsync(app, Menu("m1", "消えるメニュー"));
        var revision = (await (await client.SendWithTokenAsync(HttpMethod.Post, Preview, Form(file))).ReadJsonAsync())
            .GetProperty("baseRevision").GetInt64();

        await client.SendWithTokenAsync(HttpMethod.Post, Apply, Form(file, baseRevision: revision));

        var latest = (await client.GetJsonAsync("/api/admin/history?type=menu")).GetProperty("items")[0];
        Assert.Equal(("delete", "ADMIN（取り込み）"), (latest.GetProperty("action").GetString(), latest.GetProperty("changedBy").GetString()));
    }

    [Fact]
    public async Task 旧XMLを選ぶとまだ取り込めないと出る()
    {
        var (_, client) = Start();

        var response = await client.SendWithTokenAsync(HttpMethod.Post, Preview, Form("<root />", format: "xml"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("まだ取り込めません", (await response.ReadJsonAsync()).GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 取り込んだ後も最初の管理者は入れる()
    {
        var (source, sourceClient) = Start();
        await SaveAsync(source, new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig([]), 0));
        var file = await ExportAsync(sourceClient);
        var (target, client) = Start();
        await SaveAsync(target, new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id,
            new AccessRulesConfig([new(new Subject(SubjectType.User, "U9"), Effect.Allow)]), 0));
        var preview = await (await client.SendWithTokenAsync(HttpMethod.Post, Preview, Form(file))).ReadJsonAsync();

        var applied = await client.SendWithTokenAsync(HttpMethod.Post, Apply, Form(file, baseRevision: preview.GetProperty("baseRevision").GetInt64()));

        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/admin/settings/system", Ct)).StatusCode);
    }

    [Fact]
    public async Task 管理者でなければ使えない()
    {
        var (app, client) = Start("U1");
        await SaveAsync(app, new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id,
            new AccessRulesConfig([new(new Subject(SubjectType.User, "U1"), Effect.Allow)]), 0));

        var responses = new[]
        {
            await client.SendWithTokenAsync(HttpMethod.Post, Export, new { includeUserViews = true }),
            await client.SendWithTokenAsync(HttpMethod.Post, Preview, Form("{}")),
            await client.SendWithTokenAsync(HttpMethod.Post, Apply, Form("{}", baseRevision: 1)),
            await client.GetAsync("/api/admin/transfer/backups", Ct),
        };

        Assert.All(responses, x => Assert.Equal(HttpStatusCode.Forbidden, x.StatusCode));
    }

    [Fact]
    public async Task バックアップの一覧を返す()
    {
        var (app, client) = Start();
        Directory.CreateDirectory(Path.Combine(app.DataDirectory, "backups", "20261222", "keys"));
        File.WriteAllText(Path.Combine(app.DataDirectory, "backups", "20261222", "keys", "k.xml"), "<k/>");

        var backups = await client.GetJsonAsync("/api/admin/transfer/backups");

        Assert.Equal((true, 14, "sqlite"),
            (backups.GetProperty("enabled").GetBoolean(), backups.GetProperty("generations").GetInt32(), backups.GetProperty("provider").GetString()));
        var item = Assert.Single(backups.GetProperty("items").EnumerateArray());
        Assert.Equal(("20261222", 4L), (item.GetProperty("name").GetString(), item.GetProperty("sizeBytes").GetInt64()));
    }
}
