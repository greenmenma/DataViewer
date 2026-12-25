using System.Net;
using System.Text.Json;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using Microsoft.Extensions.DependencyInjection;

namespace DataViewer.Integration.Tests;

public sealed class AdminScreensApiTests : IDisposable
{
    private const string Url = "/api/admin/screens";

    private readonly FakeScreenDatabase _database = new()
    {
        OnExecute = (_, _) => Task.FromResult(FakeScreenDatabase.Rows(["ID:bigint", "NAME:nvarchar"], ["1", "あ"], ["2", new string('長', 900)])),
    };

    private readonly FakeExternalDatabase _external = new();

    private readonly TestApp _app;

    public AdminScreensApiTests() => _app = CreateApp("admin");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _app.Dispose();

    private TestApp CreateApp(string userId) => TestApp.SignedInAs(userId, "admin", x =>
    {
        x.AddSingleton<IScreenDatabase>(_database);
        x.AddSingleton<IExternalDatabase>(_external);
    });

    private static object Screen(
        string path = "/orders", string sql = "SELECT ID, NAME FROM T", object[]? restrictions = null, object? options = null, string? expression = null)
        => new
        {
            name = " 受注一覧 ",
            path,
            connectionId = "c",
            source = new { mode = "sql", sql, keyColumns = new[] { "ID" } },
            columns = new object[]
            {
                new { name = "ID", label = "番号", type = "number", dbType = "int", filterExpression = expression is null ? null : "t.ID" },
                new { name = "NAME", label = "名前", type = "text", options, filterExpression = expression },
            },
            restrictions = restrictions ?? [],
        };

    private Task SetUpAsync(params ConfigChange[] others)
        => _app.Services.GetRequiredService<IConfigStore>().ApplyAsync(
            [
                new SaveConfig(ConfigType.Connection, "c", new ConnectionConfig("基幹DB", DatabaseProvider.SqlServer, "h", null, "D", false, false, new("reader", null), null), 0),
                new SaveConfig(ConfigType.Group, "g", new GroupConfig("派遣社員", "", []), 0),
                .. others,
            ], "admin", Ct);

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null)
        => _app.CreateClient().SendWithTokenAsync(method, Url + path, body);

    private static async Task<(string?, string?)> ErrorAsync(HttpResponseMessage response)
    {
        var body = await response.ReadJsonAsync();
        return (body.GetProperty("code").GetString(), body.TryGetProperty("errors", out var x) ? x[0].GetProperty("field").GetString() : null);
    }

    [Fact]
    public async Task 管理者でなければ試し実行も表の一覧も使えない()
    {
        await SetUpAsync(new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id,
            new AccessRulesConfig([new(new(SubjectType.User, "U1"), Effect.Allow)]), 0));
        await using var app = TestApp.SignedInAs("U1", "admin", x => x.AddSingleton<IScreenDatabase>(_database));
        await app.Services.GetRequiredService<IConfigStore>().ApplyAsync(
            [new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig([new(new(SubjectType.User, "U1"), Effect.Allow)]), 0)], "admin", Ct);
        var client = app.CreateClient();

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendWithTokenAsync(HttpMethod.Post, $"{Url}/preview", Screen())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/connections/c/tables", Ct)).StatusCode);
        Assert.Empty(_database.Statements);
    }

    [Fact]
    public async Task 列がまだなくても試し実行でき_行の制限は適用しない()
    {
        await SetUpAsync();
        var body = new
        {
            name = "", path = "", connectionId = "c", source = new { mode = "sql", sql = "SELECT ID FROM T WHERE A = :userId AND {{filter}}", keyColumns = new[] { "OLD" } },
            restrictions = new[] { new { groupId = "g", rowFilterSql = "SECRET = 1" } },
        };

        var preview = await (await SendAsync(HttpMethod.Post, "/preview", body)).ReadJsonAsync();

        Assert.Equal("number", preview.GetProperty("columns")[0].GetProperty("type").GetString());
        Assert.Equal(2, preview.GetProperty("rows").GetArrayLength());
        Assert.True(preview.GetProperty("rows")[1][1].GetString()!.Length <= 201);
        var statement = _database.Statements.Single();
        Assert.Equal(statement.Text, preview.GetProperty("sql").GetString());
        Assert.DoesNotContain("SECRET", statement.Text);
        Assert.Equal("ADMIN", statement.Parameters.Single(x => x.Name == "userId").Value);
        Assert.Equal("50", statement.Parameters.Single(x => x.Name == "l").Value);
    }

    [Theory]
    [InlineData("DELETE FROM T", "source.sql")]
    [InlineData("SELECT 1; SELECT 2", "source.sql")]
    public async Task 参照だけでないSQLは試し実行しない(string sql, string field)
    {
        await SetUpAsync();

        Assert.Equal(("validation_failed", field), await ErrorAsync(await SendAsync(HttpMethod.Post, "/preview", Screen(sql: sql))));
        Assert.Empty(_database.Statements);
    }

    [Fact]
    public async Task 誤ったSQLは理由を示して保存しない()
    {
        await SetUpAsync();
        _database.OnExecute = (_, _) => throw new QueryFailedException("列名 'NAMEE' が無効です。");

        var response = await SendAsync(HttpMethod.Post, "", new { value = Screen() });

        var body = await response.ReadJsonAsync();
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("source.sql", body.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Contains("NAMEE", body.GetProperty("errors")[0].GetProperty("message").GetString());
        Assert.Empty((await _app.CreateClient().GetJsonAsync(Url)).EnumerateArray());
    }

    [Fact]
    public async Task 行の条件や選択肢や内側の列名の誤りも_欄を示す()
    {
        await SetUpAsync();
        _database.OnExecute = (x, _) => x.Text.Contains("BAD")
            ? throw new QueryFailedException("BAD は無効です。")
            : Task.FromResult(FakeScreenDatabase.Rows(["ID:bigint", "NAME:nvarchar"]));
        _external.OnQuery = (x, _, _) => x.Contains("BAD") ? throw new ExternalDatabaseException("BAD は無効です。") : Task.FromResult(new QueryResult(["V"], []));

        async Task<string?> FieldAsync(object screen) => (await ErrorAsync(await SendAsync(HttpMethod.Post, "", new { value = screen }))).Item2;

        Assert.Equal("restrictions[0].rowFilterSql", await FieldAsync(Screen(restrictions: [new { groupId = "g", rowFilterSql = "BAD = 1" }])));
        Assert.Equal("columns[1].options", await FieldAsync(Screen(options: new { sql = "SELECT BAD FROM A" })));
        Assert.Equal("columns[1].filterExpression", await FieldAsync(Screen(sql: "SELECT ID, NAME FROM T t WHERE {{filter}}", expression: "t.BAD")));
    }

    [Fact]
    public async Task 接続できないときと時間切れのときは_確認してから保存できる()
    {
        await SetUpAsync();
        foreach (var (error, i) in new Exception[] { new ExternalDatabaseException("応答なし"), new QueryTimeoutException("基幹DB") }.Select((x, i) => (x, i)))
        {
            _database.OnExecute = (_, _) => throw error;
            var body = new { value = Screen($"/orders{i}") };

            var response = await SendAsync(HttpMethod.Post, "", body);
            Assert.Equal((HttpStatusCode.Conflict, "definition_unchecked"), (response.StatusCode, (await ErrorAsync(response)).Item1));

            Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, "?unchecked=true", body)).StatusCode);
        }
    }

    [Fact]
    public async Task 保存すると名前とURLを整え_DBの型を最新にする()
    {
        await SetUpAsync();

        var saved = await (await SendAsync(HttpMethod.Post, "", new { value = Screen("/orders/") })).ReadJsonAsync();

        var value = saved.GetProperty("value");
        Assert.Equal(("受注一覧", "/orders"), (value.GetProperty("name").GetString(), value.GetProperty("path").GetString()));
        Assert.Equal(["bigint", "nvarchar"], value.GetProperty("columns").EnumerateArray().Select(x => x.GetProperty("dbType").GetString()));
        var id = saved.GetProperty("id").GetString();
        var stale = await SendAsync(HttpMethod.Put, $"/{id}", new { value = Screen(), version = 0 });
        Assert.Equal((HttpStatusCode.Conflict, "settings_conflict"), (stale.StatusCode, (await ErrorAsync(stale)).Item1));
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Put, $"/{id}", new { value = Screen(), version = 1 })).StatusCode);
    }

    [Fact]
    public async Task メニューから開く画面は削除できず_外すと権限も一緒に消える()
    {
        await SetUpAsync();
        var id = (await (await SendAsync(HttpMethod.Post, "", new { value = Screen() })).ReadJsonAsync()).GetProperty("id").GetString()!;
        var store = _app.Services.GetRequiredService<IConfigStore>();
        await store.ApplyAsync(
        [
            new SaveConfig(ConfigType.Menu, "m", new MenuConfig(null, 0, "販売", "", "#000000", "#FFFFFF", "builtin:folder", MenuLinkType.Screen, id), 0),
            new SaveConfig(ConfigType.Permissions, $"Screen:{id}", new PermissionsConfig([new(new(SubjectType.User, "U1"), Right.View, Effect.Allow)]), 0),
        ], "admin", Ct);

        var used = await SendAsync(HttpMethod.Delete, $"/{id}?version=1");
        Assert.Equal(HttpStatusCode.Conflict, used.StatusCode);
        Assert.Contains("メニュー「販売」", (await used.ReadJsonAsync()).GetProperty("detail").GetString());

        await store.ApplyAsync([new DeleteConfig(ConfigType.Menu, "m", 1)], "admin", Ct);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/{id}?version=1")).StatusCode);
        Assert.Null((await store.GetSnapshotAsync(Ct)).Find<PermissionsConfig>(ConfigType.Permissions, $"Screen:{id}"));
    }

    [Fact]
    public async Task 表の一覧は_文字を含むものだけを探す()
    {
        await SetUpAsync();
        _external.OnQuery = (_, _, _) => Task.FromResult(FakeExternalDatabase.Rows(["S", "N", "V"], ["dbo", "受注", 0], ["dbo", "V_受注", 1m]));

        var tables = await _app.CreateClient().GetJsonAsync("/api/admin/connections/c/tables?search=" + Uri.EscapeDataString(" 受注_ "));

        Assert.Equal("%受注!_%", _external.Queries.Single().Parameters["search"]);
        Assert.Equal([false, true], tables.EnumerateArray().Select(x => x.GetProperty("isView").GetBoolean()));
        Assert.Equal("dbo", tables[0].GetProperty("schema").GetString());
    }

    /// <summary>ID と NAME が表 T の列で、ID が主キーだと DB が答えるようにする。</summary>
    private void DescribeAsTable(string nameTable = "T")
    {
        _database.OnDescribe = _ =>
        [
            new("ID", "int", false, true, BaseTable: "T", BaseColumn: "ID"),
            new("NAME", "nvarchar", true, false, BaseTable: nameTable, BaseColumn: "NAME"),
        ];
        _external.OnQuery = (sql, _, _) => Task.FromResult(sql.Contains("sys.columns", StringComparison.Ordinal)
            ? FakeExternalDatabase.Rows(["name", "generated", "key"], ["ID", 0, 1], ["NAME", 0, null])
            : new QueryResult([], []));
    }

    private static object EditableScreen(object? plan = null, bool enabled = true)
        => new
        {
            name = "受注一覧", path = "/orders", connectionId = "c",
            source = new { mode = "sql", sql = "SELECT ID, NAME FROM T", keyColumns = new[] { "ID" } },
            columns = new object[] { new { name = "ID", label = "番号", type = "number" }, new { name = "NAME", label = "名前", type = "text" } },
            edit = new { enabled, allowDelete = true, plan },
        };

    [Fact]
    public async Task 判定で更新方法と生成したSQLを返す()
    {
        await SetUpAsync();
        DescribeAsTable();

        var result = await (await SendAsync(HttpMethod.Post, "/update-plan", EditableScreen())).ReadJsonAsync();

        var plan = result.GetProperty("plan");
        Assert.True(plan.GetProperty("canEdit").GetBoolean());
        Assert.Equal("T", plan.GetProperty("table").GetProperty("name").GetString());
        Assert.Equal(["ID"], plan.GetProperty("readOnlyColumns").EnumerateArray().Select(x => x.GetString()));
        var sql = result.GetProperty("sql").EnumerateArray().Select(x => x.GetString()!).ToList();
        Assert.Equal(2, sql.Count);
        Assert.StartsWith("UPDATE [T] SET [NAME] = @v0", sql[0]);
        Assert.StartsWith("DELETE FROM [T]", sql[1]);
        // 管理者の SQL は包まずに、実行しないで列の情報だけを読む
        Assert.Equal("SELECT ID, NAME FROM T\n", Assert.Single(_database.Statements).Text);
    }

    [Fact]
    public async Task 判定できなければ理由を返す()
    {
        await SetUpAsync();
        DescribeAsTable(nameTable: "U");

        var plan = (await (await SendAsync(HttpMethod.Post, "/update-plan", EditableScreen())).ReadJsonAsync()).GetProperty("plan");

        Assert.False(plan.GetProperty("canEdit").GetBoolean());
        Assert.Contains("複数の表", plan.GetProperty("reasons")[0].GetString());
    }

    [Fact]
    public async Task 保存時の確認で判定を最新にし_画面から送られた判定は使わない()
    {
        await SetUpAsync();
        DescribeAsTable();
        var forged = new { canEdit = true, table = new { name = "SECRET" }, columnMap = new { ID = "ID", NAME = "PASSWORD" }, readOnlyColumns = Array.Empty<string>(), reasons = Array.Empty<string>() };

        var saved = await (await SendAsync(HttpMethod.Post, "", new { value = EditableScreen(forged) })).ReadJsonAsync();

        var plan = saved.GetProperty("value").GetProperty("edit").GetProperty("plan");
        Assert.Equal("T", plan.GetProperty("table").GetProperty("name").GetString());
        Assert.Equal("NAME", plan.GetProperty("columnMap").GetProperty("NAME").GetString());

        // 判定できない定義では、編集を許可して保存できない
        DescribeAsTable(nameTable: "U");
        var id = saved.GetProperty("id").GetString();
        var rejected = await SendAsync(HttpMethod.Put, $"/{id}", new { value = EditableScreen(), version = 1 });
        Assert.Equal((HttpStatusCode.BadRequest, "edit.mode"), (rejected.StatusCode, (await ErrorAsync(rejected)).Item2));

        // 編集を許可しなければ、判定は残さない
        var disabled = await (await SendAsync(HttpMethod.Put, $"/{id}", new { value = EditableScreen(forged, enabled: false), version = 1 })).ReadJsonAsync();
        Assert.Equal(JsonValueKind.Null, disabled.GetProperty("value").GetProperty("edit").GetProperty("plan").ValueKind);
    }

    [Fact]
    public async Task 確かめない保存では判定を残さない()
    {
        await SetUpAsync();
        var forged = new { canEdit = true, table = new { name = "SECRET" }, columnMap = new { ID = "ID" }, readOnlyColumns = Array.Empty<string>(), reasons = Array.Empty<string>() };

        var saved = await (await SendAsync(HttpMethod.Post, "?unchecked=true", new { value = EditableScreen(forged) })).ReadJsonAsync();

        Assert.Equal(JsonValueKind.Null, saved.GetProperty("value").GetProperty("edit").GetProperty("plan").ValueKind);
    }

    [Fact]
    public async Task 検索画面とメニューのボタンを一度に作り_名前を変えるとボタンも変わる()
    {
        await SetUpAsync(new SaveConfig(ConfigType.Menu, "f", new MenuConfig(null, 0, "販売", "", "#000000", "#FFFFFF", "builtin:folder", MenuLinkType.Page, "/sales"), 0));

        var outside = await SendAsync(HttpMethod.Post, "?place=true&parentId=f", new { value = Screen() });
        Assert.Equal((HttpStatusCode.BadRequest, "path"), (outside.StatusCode, (await ErrorAsync(outside)).Item2));

        var saved = await (await SendAsync(HttpMethod.Post, "?place=true&parentId=f", new { value = Screen("/sales/orders") })).ReadJsonAsync();
        var menuId = saved.GetProperty("menuId").GetString()!;
        var id = saved.GetProperty("id").GetString();
        var store = _app.Services.GetRequiredService<IConfigStore>();
        async Task<MenuConfig> MenuAsync() => (await store.GetSnapshotAsync(Ct)).Find<MenuConfig>(ConfigType.Menu, menuId)!.Value;
        var menu = await MenuAsync();
        Assert.Equal(("f", "受注一覧", MenuLinkType.Screen, id), (menu.ParentId, menu.Name, menu.LinkType, menu.Target));
        Assert.False(saved.GetProperty("value").GetProperty("searchOnOpen").GetBoolean());

        var value = JsonSerializer.SerializeToNode(Screen("/sales/orders"))!;
        value["name"] = "受注の検索";
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Put, $"/{id}", new { value, version = 1 })).StatusCode);
        Assert.Equal("受注の検索", (await MenuAsync()).Name);

        // 親の部分は、検索画面からは変えられない
        value["path"] = "/other/orders";
        var moved = await SendAsync(HttpMethod.Put, $"/{id}", new { value, version = 2 });
        Assert.Equal((HttpStatusCode.BadRequest, "path"), (moved.StatusCode, (await ErrorAsync(moved)).Item2));
    }

    [Fact]
    public async Task 試し実行でDBのコメントを返し_読めなくても結果は見せる()
    {
        await SetUpAsync();
        _database.OnExecute = (_, _) => Task.FromResult(new ScreenResult(
            [
                new("ID", "int", false, true, BaseTable: "T", BaseColumn: "ID"),
                new("NAME", "nvarchar", true, false, BaseTable: "T", BaseColumn: "CUSTOMER_NAME"),
            ], []));
        _external.OnQuery = (_, _, _) => Task.FromResult(FakeExternalDatabase.Rows(["C", "T"], ["CUSTOMER_NAME", " 得意先名\r\n正式な名前"]));

        var columns = (await (await SendAsync(HttpMethod.Post, "/preview", Screen())).ReadJsonAsync()).GetProperty("columns");
        Assert.Equal([null, "得意先名"], columns.EnumerateArray().Select(x => x.GetProperty("comment").GetString()));

        _external.OnQuery = (_, _, _) => throw new ExternalDatabaseException("権限がありません");
        var response = await SendAsync(HttpMethod.Post, "/preview", Screen());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task 表示の置き換えとリンクの誤りも_欄を示す()
    {
        await SetUpAsync();
        _external.OnQuery = (x, _, _) => x.Contains("BAD") ? throw new ExternalDatabaseException("BAD は無効です。") : Task.FromResult(new QueryResult(["V", "L"], []));
        async Task<string?> FieldAsync(object patch)
        {
            var value = JsonSerializer.SerializeToNode(Screen())!;
            foreach (var (name, node) in JsonSerializer.SerializeToNode(patch)!.AsObject())
            {
                value["columns"]![1]![name] = node?.DeepClone();
            }

            return (await ErrorAsync(await SendAsync(HttpMethod.Post, "", new { value }))).Item2;
        }

        Assert.Equal("columns[1].display", await FieldAsync(new { display = new { source = "sql", sql = "SELECT BAD, NAME FROM M" } }));
        Assert.Equal("columns[1].display", await FieldAsync(new { display = new { source = "sql", sql = "DELETE FROM M" } }));
        Assert.Equal("columns[1].link", await FieldAsync(new { link = new { url = "javascript:alert(1)" } }));
        Assert.Equal("columns[1].link", await FieldAsync(new { link = new { url = "https://example.co.jp/{NONE}" } }));
    }
}
