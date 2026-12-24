using System.Net;
using System.Text.Json;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Screens;
using DataViewer.Core.Queries;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace DataViewer.Integration.Tests;

/// <summary>ユーザー情報、グループ、利用許可、権限、履歴の管理 API。</summary>
public sealed class PermissionAdminApiTests : IDisposable
{
    private const string Admin = "/api/admin";

    private static readonly Subject Me = new(SubjectType.User, "U1");
    private static readonly Subject Managers = new(SubjectType.Group, "managers");

    private readonly FakeExternalDatabase _database = new();
    private TestApp? _app;
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _app?.Dispose();

    /// <summary>U1 が、グループ「管理者」の一員として設定画面を使える状態で始める。</summary>
    private async Task StartAsync(string userId = "U1", params ConfigChange[] changes)
    {
        _app = TestApp.SignedInAs(userId, "admin", s => s.AddSingleton<IExternalDatabase>(_database));
        _client = _app.CreateClient();
        await SaveAsync([
            new SaveConfig(ConfigType.Connection, "c", new ConnectionConfig("人事", DatabaseProvider.Oracle, "h", null, "d", false, false, new("r", "暗号"), null), 0),
            new SaveConfig(ConfigType.Group, "managers", new GroupConfig("管理者", "", [new UserListRule(["U1"])]), 0),
            new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig([new(Managers, Effect.Allow)]), 0),
            new SaveConfig(ConfigType.Permissions, "Admin:*", new PermissionsConfig([new(Managers, Right.View, Effect.Allow)]), 0),
            .. changes]);
    }

    private IConfigStore Store => _app!.Services.GetRequiredService<IConfigStore>();

    private Task<ConfigSnapshot> SaveAsync(params ConfigChange[] changes) => Store.ApplyAsync(changes, "admin", Ct);

    private Task<HttpResponseMessage> PutAsync(string path, object value, int version, string query = "")
        => _client.PutWithTokenAsync($"{Admin}{path}{query}", new { value, version });

    private Task<HttpResponseMessage> PostAsync(string path, object body)
        => _client.SendWithTokenAsync(HttpMethod.Post, Admin + path, body);

    private static async Task AssertProblemAsync(HttpStatusCode status, string code, HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(status == response.StatusCode, body);
        Assert.Equal(code, JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
    }

    private static object Group(string name, params object[] rules) => new { name, description = "", rules };

    private static object Users(params string[] userIds) => new { kind = "users", userIds };

    private static object Rule(string type, string id, string effect = "allow") => new { subject = new { type, id }, effect };

    public static TheoryData<string, string, object> LockoutCases => new()
    {
        { "/access-rules", "アクセス許可を空にする", new { rules = Array.Empty<object>() } },
        { "/permissions/Admin:*", "設定画面の権限を空にする", new { entries = Array.Empty<object>() } },
        { "/groups/managers", "グループから自分を外す", Group("管理者", Users("U2")) },
    };

    [Theory]
    [MemberData(nameof(LockoutCases))]
    public async Task 自分が入れなくなる保存は確認を求める(string path, string _, object value)
    {
        await StartAsync();

        await AssertProblemAsync(HttpStatusCode.Conflict, "self_lockout", await PutAsync(path, value, 1));
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"{Admin}/groups", Ct)).StatusCode);

        // 確認済みなら保存でき、次の操作から入れなくなる
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(path, value, 1, "?confirmed=true")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync($"{Admin}/groups", Ct)).StatusCode);
    }

    /// <summary>管理者かどうかを SQL で決めている状態で始める。</summary>
    private async Task StartWithSqlManagersAsync()
    {
        _database.OnQuery = (_, _, _) => Task.FromResult(FakeExternalDatabase.Rows(["ID"], ["U1"]));
        _database.UnreachableHosts.Add("wrong");
        await StartAsync();
        await SaveAsync(new SaveConfig(ConfigType.Group, "managers",
            new GroupConfig("管理者", "", [new SqlListRule("c", "SELECT ID FROM T")]), 1));
    }

    [Fact]
    public async Task 接続先を変えて自分が入れなくなる保存は確認を求める()
    {
        await StartWithSqlManagersAsync();
        var value = new
        {
            name = "人事", provider = "oracle", host = "wrong", database = "d",
            integratedSecurity = false, trustServerCertificate = false, read = new { userName = "r", password = "p" },
        };

        await AssertProblemAsync(HttpStatusCode.Conflict, "self_lockout", await PutAsync("/connections/c", value, 1));
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"{Admin}/groups", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await PutAsync("/connections/c", value, 1, "?confirmed=true")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync($"{Admin}/groups", Ct)).StatusCode);
    }

    [Fact]
    public async Task 自分が入れなくなる接続の復元は確認を求める()
    {
        await StartWithSqlManagersAsync();
        ConnectionConfig To(string host) => new("人事", DatabaseProvider.Oracle, host, null, "d", false, false, new("r", "暗号"), null);
        await SaveAsync(new SaveConfig(ConfigType.Connection, "c", To("wrong"), 1));
        await SaveAsync(new SaveConfig(ConfigType.Connection, "c", To("h"), 2));
        var items = (await _client.GetJsonAsync($"{Admin}/history?type=connection")).GetProperty("items");

        await AssertProblemAsync(HttpStatusCode.Conflict, "self_lockout",
            await PostAsync($"/history/{items[1].GetProperty("id").GetString()}/restore", new { version = 3 }));
    }

    [Fact]
    public async Task 設定ファイルの管理者には確認を求めない()
    {
        await StartAsync("admin");

        Assert.Equal(HttpStatusCode.OK, (await PutAsync("/access-rules", new { rules = Array.Empty<object>() }, 1)).StatusCode);
    }

    [Fact]
    public async Task 使用中の接続は削除できない()
    {
        await StartAsync("U1",
            new SaveConfig(ConfigType.Group, "sql", new GroupConfig("営業", "", [new SqlListRule("c", "SELECT ID FROM T")]), 0),
            new SaveConfig(ConfigType.UserSource, UserSourceConfig.Id, new UserSourceConfig([new("c", "SELECT N FROM T WHERE I = :userId",
                new Dictionary<string, string> { ["N"] = "displayName" })]), 0));

        var response = await _client.SendWithTokenAsync(HttpMethod.Delete, $"{Admin}/connections/c?version=1");

        await AssertProblemAsync(HttpStatusCode.Conflict, "in_use", response);
        var detail = (await response.ReadJsonAsync()).GetProperty("detail").GetString();
        Assert.Contains("グループ「営業」", detail);
        Assert.Contains("ユーザー情報", detail);
    }

    [Fact]
    public async Task 使用中のグループは削除できない()
    {
        await StartAsync("U1",
            new SaveConfig(ConfigType.Group, "inner", new GroupConfig("内側", "", []), 0),
            new SaveConfig(ConfigType.Group, "outer", new GroupConfig("外側", "", [new NestedGroupRule(["inner"])]), 0),
            new SaveConfig(ConfigType.Group, "free", new GroupConfig("未使用", "", []), 0));

        var used = await _client.SendWithTokenAsync(HttpMethod.Delete, $"{Admin}/groups/managers?version=1");
        await AssertProblemAsync(HttpStatusCode.Conflict, "in_use", used);
        var detail = (await used.ReadJsonAsync()).GetProperty("detail").GetString();
        Assert.Contains("利用許可", detail);
        Assert.Contains("設定画面の利用", detail);

        var nested = await _client.SendWithTokenAsync(HttpMethod.Delete, $"{Admin}/groups/inner?version=1");
        Assert.Contains("グループ「外側」", (await nested.ReadJsonAsync()).GetProperty("detail").GetString());

        Assert.Equal(HttpStatusCode.NoContent,
            (await _client.SendWithTokenAsync(HttpMethod.Delete, $"{Admin}/groups/free?version=1")).StatusCode);
    }

    [Fact]
    public async Task 誤ったグループは保存できない()
    {
        await StartAsync("U1", new SaveConfig(ConfigType.Group, "a", new GroupConfig("A", "", [new NestedGroupRule(["managers"])]), 0));

        foreach (var (path, value) in new[]
        {
            // 循環
            ("/groups/managers", Group("管理者", Users("U1"), new { kind = "groups", groupIds = new[] { "a" } })),
            // ないグループ
            ("/groups/managers", Group("管理者", Users("U1"), new { kind = "groups", groupIds = new[] { "none" } })),
            // ない接続
            ("/groups/managers", Group("管理者", Users("U1"), new { kind = "sqlList", connectionId = "none", sql = "SELECT 1" })),
            ("/access-rules", new { rules = new[] { Rule("group", "managers"), Rule("group", "none") } }),
            ("/permissions/Menu:none", new { entries = Array.Empty<object>() }),
            ("/permissions/Menu:*", new { entries = new[] { new { subject = new { type = "user", id = "U1" }, right = "edit", effect = "allow" } } }),
        })
        {
            var response = await PutAsync(path, value, path.StartsWith("/permissions", StringComparison.Ordinal) ? 0 : 1);
            await AssertProblemAsync(HttpStatusCode.BadRequest, "validation_failed", response);
        }
    }

    [Fact]
    public async Task 使用中の属性は取得元から外せない()
    {
        await StartAsync();
        static object Source(string attribute) => new
        {
            items = new[] { new { connectionId = "c", sql = "SELECT R FROM T WHERE I = :userId", mapping = new Dictionary<string, string> { ["R"] = attribute } } },
        };
        Assert.Equal(HttpStatusCode.OK, (await PutAsync("/user-source", Source("役職"), 0)).StatusCode);
        var created = await PostAsync("/groups", new
        {
            value = Group("部長", new { kind = "attribute", condition = new { kind = "condition", column = "役職", @operator = "eq", values = new[] { "部長" } } }),
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        var response = await PutAsync("/user-source", Source("階級"), 1);

        await AssertProblemAsync(HttpStatusCode.BadRequest, "validation_failed", response);
        Assert.Contains("部長", (await response.ReadJsonAsync()).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task 利用者で絞り込まないSQLは保存できない()
    {
        await StartAsync();
        var source = new { items = new[] { new { connectionId = "c", sql = "SELECT N FROM T WHERE D = :today", mapping = new { N = "displayName" } } } };
        var group = Group("営業", new { kind = "sqlPerUser", connectionId = "c", sql = "SELECT 1 FROM T WHERE D = :today" });

        foreach (var (response, field) in new[]
        {
            (await PutAsync("/user-source", source, 0), "items[0].sql"),
            (await PostAsync("/groups", new { value = group }), "rules[0].sql"),
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(field, (await response.ReadJsonAsync()).GetProperty("errors")[0].GetProperty("field").GetString());
        }
    }

    [Fact]
    public async Task SQLは接続先のDBの種類に合わせて検査する()
    {
        await StartAsync();
        // 配列の添字は、PostgreSQL では引用ではない
        var group = Group("営業", new { kind = "sqlList", connectionId = "c", sql = "SELECT x['a]'] ; DELETE FROM T --']" });

        await SaveAsync(new SaveConfig(ConfigType.Connection, "c",
            new ConnectionConfig("人事", DatabaseProvider.PostgreSql, "h", null, "d", false, false, new("r", "暗号"), null), 1));

        await AssertProblemAsync(HttpStatusCode.BadRequest, "validation_failed", await PostAsync("/groups", new { value = group }));
    }

    [Fact]
    public async Task ドメインだけのユーザーIDは入力エラーになる()
    {
        await StartAsync();
        const string onlyDomain = @"EXAMPLE\";

        foreach (var response in new[]
        {
            await PostAsync("/permissions/evaluate", new { userId = onlyDomain }),
            await PostAsync("/groups", new { value = Group("営業", Users("U1", onlyDomain)) }),
            await PutAsync("/access-rules", new { rules = new[] { Rule("user", onlyDomain) } }, 1),
        })
        {
            await AssertProblemAsync(HttpStatusCode.BadRequest, "validation_failed", response);
        }
    }

    [Fact]
    public async Task ユーザー情報を保存前に試せる()
    {
        await StartAsync();
        _database.OnQuery = (_, p, _) => Task.FromResult(FakeExternalDatabase.Rows(["NAME", "DEPT"], [$"氏名 {p["userId"]}", "営業部"]));

        var response = await PostAsync("/user-source/preview", new
        {
            userId = @"EXAMPLE\u5",
            config = new { items = new[] { new { connectionId = "c", sql = "SELECT * FROM T WHERE I = :userId", mapping = new { NAME = "displayName" } } } },
        });

        var json = await response.ReadJsonAsync();
        Assert.Equal("氏名 U5", json.GetProperty("displayName").GetString());
        Assert.Equal(["NAME", "DEPT"], json.GetProperty("sources")[0].GetProperty("columns").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public async Task 所属者は二百人まで返し続きがあると示す()
    {
        await StartAsync();
        _database.OnQuery = (_, _, _) => Task.FromResult(new QueryResult(["ID"], [.. Enumerable.Range(1, 250).Select(i => new object?[] { $"E{i:000}" })]));

        var response = await PostAsync("/groups/members/preview", new
        {
            value = Group("全員", new { kind = "sqlList", connectionId = "c", sql = "SELECT ID FROM T" }, Users("X1"),
                new { kind = "sqlPerUser", connectionId = "c", sql = "SELECT 1 FROM T WHERE I = :userId" }),
            userId = "x1",
        });

        var json = await response.ReadJsonAsync();
        Assert.Equal(200, json.GetProperty("members").GetArrayLength());
        Assert.True(json.GetProperty("hasMore").GetBoolean());
        Assert.Contains("一覧にできません", json.GetProperty("notes")[0].GetString());
        Assert.Equal("member", json.GetProperty("user").GetProperty("state").GetString());
    }

    [Fact]
    public async Task 権限の確認は実際の判定と一致する()
    {
        await StartAsync("U1",
            new SaveConfig(ConfigType.Menu, "m", new Core.Menus.MenuConfig(null, 0, "販売", "", "#2F7D5B", "#FFFFFF", "builtin:folder", Core.Menus.MenuLinkType.Page, "/sales"), 0),
            new SaveConfig(ConfigType.Permissions, "Screen:*", new PermissionsConfig([new(Managers, Right.View, Effect.Allow)]), 0));

        var me = await (await PostAsync("/permissions/evaluate", new { userId = "u1" })).ReadJsonAsync();
        var other = await (await PostAsync("/permissions/evaluate", new { userId = "U2" })).ReadJsonAsync();

        Assert.True(me.GetProperty("system").GetProperty("isAllowed").GetBoolean());
        Assert.True(me.GetProperty("administrator").GetProperty("isAllowed").GetBoolean());
        Assert.True(me.GetProperty("menus")[0].GetProperty("view").GetProperty("isAllowed").GetBoolean());
        Assert.Contains("グループ「管理者」", me.GetProperty("menus")[0].GetProperty("view").GetProperty("reason").GetString());
        Assert.Equal("member", me.GetProperty("groups")[0].GetProperty("state").GetString());
        Assert.False(other.GetProperty("system").GetProperty("isAllowed").GetBoolean());
        Assert.Single((await _client.GetJsonAsync("/api/menus/root")).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task 権限には引き継いだ設定も付く()
    {
        await StartAsync("U1",
            new SaveConfig(ConfigType.Menu, "m", new Core.Menus.MenuConfig(null, 0, "販売", "", "#2F7D5B", "#FFFFFF", "builtin:folder", Core.Menus.MenuLinkType.Page, "/sales"), 0),
            new SaveConfig(ConfigType.Permissions, "Screen:*", new PermissionsConfig([new(Managers, Right.View, Effect.Allow)]), 0));

        var json = await _client.GetJsonAsync($"{Admin}/permissions/Menu:m");

        Assert.Equal(0, json.GetProperty("version").GetInt32());
        var inherited = Assert.Single(json.GetProperty("inherited").EnumerateArray());
        Assert.Equal("「全体」", inherited.GetProperty("label").GetString());
        Assert.Equal("managers", inherited.GetProperty("entries")[0].GetProperty("subject").GetProperty("id").GetString());
    }

    [Fact]
    public async Task 全体の利用と権限と設定画面を_まとめて読み書きできる()
    {
        await StartAsync();
        var before = await _client.GetJsonAsync($"{Admin}/permissions/overall");
        Assert.Equal("managers", before.GetProperty("value").GetProperty("rules")[0].GetProperty("subject").GetProperty("id").GetString());
        var version = before.GetProperty("version").GetInt32();
        var versions = before.GetProperty("value").GetProperty("versions");
        static object Entry(string type, string id) => new { subject = new { type, id }, right = "view", effect = "allow" };
        object Value(bool isAdmin = true) => new
        {
            rules = new[] { Rule("group", "managers"), Rule("user", @"EXAMPLE\u7") },
            entries = new[] { Entry("user", "u7") },
            admins = isAdmin ? new[] { Entry("group", "managers") } : [],
            versions,
        };

        await AssertProblemAsync(HttpStatusCode.Conflict, "self_lockout", await PutAsync("/permissions/overall", Value(isAdmin: false), version));

        var saved = await (await PutAsync("/permissions/overall", Value(), version)).ReadJsonAsync();

        Assert.True(saved.GetProperty("version").GetInt32() > version);
        Assert.Equal("U7", saved.GetProperty("value").GetProperty("rules")[1].GetProperty("subject").GetProperty("id").GetString());
        var u7 = await (await PostAsync("/permissions/evaluate", new { userId = "u7" })).ReadJsonAsync();
        Assert.True(u7.GetProperty("system").GetProperty("isAllowed").GetBoolean());
        Assert.False(u7.GetProperty("administrator").GetProperty("isAllowed").GetBoolean());
        // 前に読んだ版のままでは、上書きしない
        await AssertProblemAsync(HttpStatusCode.Conflict, "settings_conflict", await PutAsync("/permissions/overall", Value(), version));
    }

    [Fact]
    public async Task 引き継がない設定を保存でき_権限の確認は実際に見えるものと一致する()
    {
        await StartAsync("U1",
            new SaveConfig(ConfigType.Menu, "m", new Core.Menus.MenuConfig(null, 0, "販売", "", "#2F7D5B", "#FFFFFF", "builtin:folder", Core.Menus.MenuLinkType.Page, "/sales"), 0),
            new SaveConfig(ConfigType.Permissions, "Screen:*", new PermissionsConfig([new(Managers, Right.View, Effect.Allow)], true), 0));
        Assert.Single((await _client.GetJsonAsync("/api/menus/root")).GetProperty("items").EnumerateArray());

        Assert.Equal(HttpStatusCode.OK, (await PutAsync("/permissions/Menu:m", new { entries = Array.Empty<object>(), inherits = false }, 0)).StatusCode);

        Assert.False((await _client.GetJsonAsync($"{Admin}/permissions/Menu:m")).GetProperty("value").GetProperty("inherits").GetBoolean());
        Assert.Empty((await _client.GetJsonAsync("/api/menus/root")).GetProperty("items").EnumerateArray());
        var me = await (await PostAsync("/permissions/evaluate", new { userId = "u1" })).ReadJsonAsync();
        Assert.False(me.GetProperty("menus")[0].GetProperty("view").GetProperty("isAllowed").GetBoolean());
    }

    private async Task<JsonElement> LatestHistoryAsync(string type)
        => (await _client.GetJsonAsync($"{Admin}/history?type={type}")).GetProperty("items")[0];

    [Fact]
    public async Task 検索画面を戻しても昔の更新方法は使わない()
    {
        await StartAsync();
        var plan = new DataViewer.Core.Editing.UpdatePlan(
            true, new DataViewer.Core.Editing.TargetTable(null, "T"), new Dictionary<string, string> { ["ID"] = "ID" }, [], []);
        DataViewer.Core.Screens.ScreenConfig Screen(string name) => new(
            name, "/s", "c", new(DataViewer.Core.Screens.SourceMode.Table, Table: "T", KeyColumns: ["ID"]),
            [new("ID", "ID", DataViewer.Core.Screens.ColumnType.Number)],
            Edit: new(Enabled: true, Plan: plan));
        await SaveAsync(new SaveConfig(ConfigType.Screen, "s", Screen("前"), 0));
        await SaveAsync(new SaveConfig(ConfigType.Screen, "s", Screen("後"), 1));
        var items = (await _client.GetJsonAsync($"{Admin}/history?type=screen")).GetProperty("items");

        var response = await PostAsync($"/history/{items[1].GetProperty("id").GetString()}/restore", new { version = 2 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = (await Store.GetSnapshotAsync(Ct)).Find<DataViewer.Core.Screens.ScreenConfig>(ConfigType.Screen, "s")!.Value;
        Assert.Equal(("前", null), (stored.Name, stored.Edit.Plan));
    }

    [Fact]
    public async Task 以前の版に戻すと新しい版になる()
    {
        await StartAsync();
        var first = await LatestHistoryAsync("group");
        Assert.Equal("管理者", first.GetProperty("name").GetString());
        await PutAsync("/groups/managers", Group("変更後", Users("U1", "U2")), 1);

        var detail = await _client.GetJsonAsync($"{Admin}/history/{(await LatestHistoryAsync("group")).GetProperty("id").GetString()}");
        Assert.Equal("管理者", detail.GetProperty("before").GetProperty("name").GetString());
        Assert.Equal("変更後", detail.GetProperty("after").GetProperty("name").GetString());

        var response = await PostAsync($"/history/{first.GetProperty("id").GetString()}/restore", new { version = 2 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = (await Store.GetSnapshotAsync(Ct)).Find<GroupConfig>(ConfigType.Group, "managers")!;
        Assert.Equal(("管理者", 3), (stored.Value.Name, stored.Version));
    }

    [Fact]
    public async Task 削除した設定を復元できる()
    {
        await StartAsync("U1", new SaveConfig(ConfigType.Group, "free", new GroupConfig("未使用", "", []), 0));
        await _client.SendWithTokenAsync(HttpMethod.Delete, $"{Admin}/groups/free?version=1");
        var deleted = await LatestHistoryAsync("group");
        Assert.Equal("delete", deleted.GetProperty("action").GetString());

        var response = await PostAsync($"/history/{deleted.GetProperty("id").GetString()}/restore", new { version = 0 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("未使用", (await Store.GetSnapshotAsync(Ct)).Find<GroupConfig>(ConfigType.Group, "free")!.Value.Name);
    }

    private static SaveConfig Menu(string id, string? parent = null) => new(ConfigType.Menu, id,
        new MenuConfig(parent, 0, id, "", "#2F7D5B", "#FFFFFF", "builtin:folder", MenuLinkType.Page, $"/{id}"), 0);

    private static readonly PermissionsConfig DenyMe = new([new(Me, Right.View, Effect.Deny)]);

    [Fact]
    public async Task 削除したメニューを復元すると一緒に消した権限も戻る()
    {
        await StartAsync("U1", Menu("board"), new SaveConfig(ConfigType.Permissions, "Menu:board", DenyMe, 0));
        await _client.SendWithTokenAsync(HttpMethod.Delete, $"{Admin}/menus/board?version=1");

        var response = await PostAsync(
            $"/history/{(await LatestHistoryAsync("menu")).GetProperty("id").GetString()}/restore", new { version = 0 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entry = Assert.Single((await Store.GetSnapshotAsync(Ct))
            .Find<PermissionsConfig>(ConfigType.Permissions, "Menu:board")!.Value.Entries);
        Assert.Equal((Me, Effect.Deny), (entry.Subject, entry.Effect));
    }

    [Fact]
    public async Task 削除した検索画面を復元すると一緒に消した権限も戻る()
    {
        await StartAsync("U1",
            new SaveConfig(ConfigType.Connection, "c1",
                new ConnectionConfig("基幹", DatabaseProvider.Oracle, "db", null, "X", false, false, new("u", "p"), null), 0),
            new SaveConfig(ConfigType.Screen, "s1",
                new ScreenConfig("受注", "/orders", "c1", new(SourceMode.Table, Table: "T"), [new("ID", "番号", ColumnType.Number)]), 0),
            new SaveConfig(ConfigType.Permissions, "Screen:s1", DenyMe, 0));
        var before = await Store.GetSnapshotAsync(Ct);
        await SaveAsync([.. ResourceDeletion.Changes(before, new(ResourceType.Screen, "s1"), 1)]);
        Assert.Null((await Store.GetSnapshotAsync(Ct)).Find<PermissionsConfig>(ConfigType.Permissions, "Screen:s1"));

        var response = await PostAsync(
            $"/history/{(await LatestHistoryAsync("screen")).GetProperty("id").GetString()}/restore", new { version = 0 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var after = await Store.GetSnapshotAsync(Ct);
        Assert.Equal("受注", after.Find<ScreenConfig>(ConfigType.Screen, "s1")!.Value.Name);
        Assert.Single(after.Find<PermissionsConfig>(ConfigType.Permissions, "Screen:s1")!.Value.Entries);
    }

    [Fact]
    public async Task 権限を戻せないメニューは復元しない()
    {
        await StartAsync("U1", Menu("board"),
            new SaveConfig(ConfigType.Group, "temp", new GroupConfig("臨時", "", []), 0),
            new SaveConfig(ConfigType.Permissions, "Menu:board",
                new PermissionsConfig([new(new(SubjectType.Group, "temp"), Right.View, Effect.Deny)]), 0));
        await _client.SendWithTokenAsync(HttpMethod.Delete, $"{Admin}/menus/board?version=1");
        var deleted = await LatestHistoryAsync("menu");
        await _client.SendWithTokenAsync(HttpMethod.Delete, $"{Admin}/groups/temp?version=1");

        var response = await PostAsync($"/history/{deleted.GetProperty("id").GetString()}/restore", new { version = 0 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("一緒に削除した権限", await response.Content.ReadAsStringAsync(Ct));
        Assert.Null((await Store.GetSnapshotAsync(Ct)).Find<MenuConfig>(ConfigType.Menu, "board"));
    }

    [Fact]
    public async Task 削除より前に消した権限はメニューの復元で戻さない()
    {
        await StartAsync("U1", Menu("board"), new SaveConfig(ConfigType.Permissions, "Menu:board", DenyMe, 0));
        await SaveAsync(new DeleteConfig(ConfigType.Permissions, "Menu:board", 1));
        await _client.SendWithTokenAsync(HttpMethod.Delete, $"{Admin}/menus/board?version=1");

        await PostAsync($"/history/{(await LatestHistoryAsync("menu")).GetProperty("id").GetString()}/restore", new { version = 0 });

        var snapshot = await Store.GetSnapshotAsync(Ct);
        Assert.NotNull(snapshot.Find<MenuConfig>(ConfigType.Menu, "board"));
        Assert.Null(snapshot.Find<PermissionsConfig>(ConfigType.Permissions, "Menu:board"));
    }

    [Fact]
    public async Task 自分が入れなくなる復元は確認を求める()
    {
        await StartAsync("U1", new SaveConfig(ConfigType.Group, "x", new GroupConfig("X", "", []), 0));
        await SaveAsync(new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig([]), 1));
        await SaveAsync(new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig([new(Me, Effect.Allow)]), 2));
        var items = (await _client.GetJsonAsync($"{Admin}/history?type=accessRules")).GetProperty("items");

        await AssertProblemAsync(HttpStatusCode.Conflict, "self_lockout",
            await PostAsync($"/history/{items[1].GetProperty("id").GetString()}/restore", new { version = 3 }));
    }

    [Theory]
    [InlineData("h", true)]
    [InlineData("other", false)]
    public async Task 接続の復元では同じ接続先のときだけパスワードを残す(string currentHost, bool keeps)
    {
        await StartAsync();
        await SaveAsync(new SaveConfig(ConfigType.Connection, "c",
            new ConnectionConfig("人事（新）", DatabaseProvider.Oracle, currentHost, null, "d", false, false, new("r", "今の暗号"), null), 1));
        var items = (await _client.GetJsonAsync($"{Admin}/history?type=connection")).GetProperty("items");

        var response = await PostAsync($"/history/{items[1].GetProperty("id").GetString()}/restore", new { version = 2 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var restored = (await Store.GetSnapshotAsync(Ct)).Find<ConnectionConfig>(ConfigType.Connection, "c")!.Value;
        Assert.Equal(("人事", "h", keeps ? "今の暗号" : null), (restored.Name, restored.Host, restored.Read!.ProtectedPassword));
    }

    [Fact]
    public async Task 履歴は五十件ずつ返す()
    {
        await StartAsync();
        for (var i = 1; i <= 55; i++)
        {
            await SaveAsync(new SaveConfig(ConfigType.Group, "managers", new GroupConfig($"管理者{i}", "", [new UserListRule(["U1"])]), i));
        }

        var first = await _client.GetJsonAsync($"{Admin}/history?type=group");
        var second = await _client.GetJsonAsync($"{Admin}/history?type=group&skip=50");

        Assert.Equal((50, true), (first.GetProperty("items").GetArrayLength(), first.GetProperty("hasMore").GetBoolean()));
        Assert.Equal((6, false), (second.GetProperty("items").GetArrayLength(), second.GetProperty("hasMore").GetBoolean()));
        Assert.Equal("管理者55", first.GetProperty("items")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task 拒否の記録を読める()
    {
        await StartAsync();
        await _app!.Services.GetRequiredService<Server.Access.AccessLogger>().DeniedAsync("U9", "/secret", "permission_denied");

        var item = (await _client.GetJsonAsync($"{Admin}/access-log")).GetProperty("items")[0];

        Assert.Equal(("U9", "/secret", "permission_denied"),
            (item.GetProperty("userId").GetString(), item.GetProperty("path").GetString(), item.GetProperty("reason").GetString()));
    }

    [Fact]
    public async Task 管理者でない人は全ての管理APIで403になる()
    {
        await StartAsync("U2");
        await SaveAsync(new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id,
            new AccessRulesConfig([new(new Subject(SubjectType.User, "U2"), Effect.Allow)]), 1));

        var endpoints = _app!.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(x => x.RoutePattern.RawText!.StartsWith(Admin, StringComparison.Ordinal))
            .SelectMany(x => x.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods.Select(m => (Method: m, Path: x.RoutePattern.RawText!)))
            .ToList();
        Assert.True(endpoints.Count > 25, $"{endpoints.Count} 件しかありません");

        foreach (var (method, path) in endpoints)
        {
            var url = System.Text.RegularExpressions.Regex.Replace(path, @"\{[^}]+\}", "0198a000-0000-7000-8000-000000000001");
            var response = await _client.SendWithTokenAsync(new HttpMethod(method), url);

            await AssertProblemAsync(HttpStatusCode.Forbidden, "admin_required", response);
        }
    }

    [Fact]
    public async Task 引き継ぎのなかった版の権限は_引き継ぐものとして戻す()
    {
        await StartAsync();
        PermissionsConfig View(Effect effect, bool? inherits) => new([new(Managers, Right.View, effect)], inherits);
        await SaveAsync(new SaveConfig(ConfigType.Permissions, "Screen:*", View(Effect.Allow, null), 0));
        await SaveAsync(new SaveConfig(ConfigType.Permissions, "Screen:*", View(Effect.Deny, true), 1));
        var items = (await _client.GetJsonAsync($"{Admin}/history?type=permissions")).GetProperty("items");

        var response = await PostAsync($"/history/{items[1].GetProperty("id").GetString()}/restore", new { version = 2 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = (await Store.GetSnapshotAsync(Ct)).Find<PermissionsConfig>(ConfigType.Permissions, "Screen:*")!.Value;
        Assert.Equal((Effect.Allow, true), (Assert.Single(stored.Entries).Effect, stored.Inherits));
    }
}
