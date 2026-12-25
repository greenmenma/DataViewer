using System.Net;
using System.Text.Json;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using Microsoft.Extensions.DependencyInjection;

namespace DataViewer.Integration.Tests;

public sealed class ScreensApiTests : IDisposable
{
    private const string Url = "/api/screens/s1";

    private static readonly object ByName = new { column = "NAME", direction = "asc" };

    private static readonly Resource Screen = new(ResourceType.Screen, "s1");

    private readonly FakeScreenDatabase _database = new()
    {
        OnExecute = (_, _) => Task.FromResult(FakeScreenDatabase.Rows(
            ["NAME:nvarchar", "ID:int"], ["あ", "1"], ["い", "2"], ["う", "3"])),
    };

    private readonly FakeExternalDatabase _options = new()
    {
        OnQuery = (_, _, _) => Task.FromResult(FakeExternalDatabase.Rows(["V", "L"], ["1", "東京"], ["2", null])),
    };

    private readonly TestApp _app;

    public ScreensApiTests() => _app = CreateApp("U1");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _app.Dispose();

    private TestApp CreateApp(string userId) => TestApp.SignedInAs(userId, "admin", x =>
    {
        x.AddSingleton<IScreenDatabase>(_database);
        x.AddSingleton<IExternalDatabase>(_options);
    });

    private static ScreenConfig Config() => new(
        "受注一覧", "/orders", "c", new(SourceMode.Sql, Sql: "SELECT * FROM SECRET_TABLE", KeyColumns: ["ID"]),
        [
            new("ID", "番号", ColumnType.Number, "int", Aggregate: Aggregate.Sum),
            new("NAME", "名前", ColumnType.Text, "nvarchar", FilterExpression: "t.INNER_NAME", Options: new([new("a", "A")])),
            new("AREA", "地域", ColumnType.Text, "nvarchar", Sortable: false, Options: new(Sql: "SELECT V, L FROM AREAS")),
        ], [new("NAME", SortDirection.Asc)], ShowTotals: true);

    private static Task SaveAsync(TestApp app, params ConfigChange[] changes)
        => app.Services.GetRequiredService<IConfigStore>().ApplyAsync(changes, "admin", Ct);

    /// <summary>U1 と U2 に閲覧を許可した検索画面を用意する。</summary>
    private static Task SetUpAsync(TestApp app, bool canView = true)
    {
        Subject[] users = [new(SubjectType.User, "U1"), new(SubjectType.User, "U2")];
        return SaveAsync(app,
            new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig([.. users.Select(x => new AccessRule(x, Effect.Allow))]), 0),
            new SaveConfig(ConfigType.Connection, "c", new ConnectionConfig("基幹DB", DatabaseProvider.SqlServer, "db-host", null, "D", false, false, new("reader", null), null), 0),
            new SaveConfig(ConfigType.Screen, "s1", Config(), 0),
            new SaveConfig(ConfigType.Permissions, Screen.Key,
                new PermissionsConfig([.. users.SelectMany(x => new PermissionEntry[]
                {
                    new(x, Right.View, canView ? Effect.Allow : Effect.Deny), new(x, Right.Export, Effect.Allow),
                })]), 0));
    }

    private static object Rows(int limit = 2, string? after = null, object? filter = null, object[]? sort = null, string[]? columns = null, int offset = 0)
        => new { filter, sort = sort ?? [ByName], columns = columns ?? ["NAME"], offset, limit, after };

    private static object When(string column, string op, params string[] values) => new { kind = "condition", column, @operator = op, values };

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
        => (await response.ReadJsonAsync()).GetProperty("code").GetString();

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body)
        => client.SendWithTokenAsync(HttpMethod.Post, $"{Url}/{path}", body);

    [Fact]
    public async Task 閲覧できない人には定義も行も返さない()
    {
        await SetUpAsync(_app, canView: false);
        var client = _app.CreateClient();

        foreach (var response in new[]
        {
            await client.GetAsync(Url, Ct), await client.GetAsync($"{Url}/options/AREA", Ct), await PostAsync(client, "rows", Rows()),
            await PostAsync(client, "count", new { }), await PostAsync(client, "totals", new { }),
        })
        {
            Assert.Equal((HttpStatusCode.Forbidden, "permission_denied"), (response.StatusCode, await CodeAsync(response)));
        }

        Assert.Empty(_database.Statements);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/screens/none", Ct)).StatusCode);
    }

    [Fact]
    public async Task 応答にSQLと接続の情報を含めない()
    {
        await SetUpAsync(_app);

        var screen = await _app.CreateClient().GetJsonAsync(Url);

        var text = screen.GetRawText();
        Assert.All(["SECRET_TABLE", "INNER_NAME", "AREAS", "db-host", "reader", "nvarchar", "基幹DB"], x => Assert.DoesNotContain(x, text));
        Assert.Equal(["ID", "NAME", "AREA"], screen.GetProperty("columns").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
        Assert.Equal("remote", screen.GetProperty("columns")[2].GetProperty("options").GetString());
        Assert.Equal("A", screen.GetProperty("columns")[1].GetProperty("options")[0].GetProperty("label").GetString());
        Assert.Equal(["view", "export"], screen.GetProperty("rights").EnumerateArray().Select(x => x.GetString()));
        Assert.True(screen.GetProperty("hasKey").GetBoolean());
        Assert.Equal("NAME", screen.GetProperty("initialSort")[0].GetProperty("column").GetString());
    }

    [Fact]
    public async Task 値を見せる文字に置き換える対応を_返した行の分だけ付ける()
    {
        await SetUpAsync(_app);
        var config = Config();
        await SaveAsync(_app, new SaveConfig(ConfigType.Screen, "s1", config with
        {
            Columns =
            [
                config.Columns[0] with { Display = new(DisplaySource.Sql, null, "SELECT ID, NAME FROM CUSTOMERS") },
                config.Columns[1] with { Link = new("https://example.co.jp/{ID}") },
                config.Columns[2] with { Link = new("https://example.co.jp/{AREA}") },
            ],
            Restrictions = [new("g", ["AREA"])],
        }, 1), new SaveConfig(ConfigType.Group, "g", new GroupConfig("制限", "", [new UserListRule(["U1"])]), 0));
        _options.OnQuery = (_, _, _) => Task.FromResult(FakeExternalDatabase.Rows(["V", "L"], ["1", "東京商店"], ["2", "大阪商店"], ["9", "ほかの客"]));
        var client = _app.CreateClient();

        var screen = await client.GetJsonAsync(Url);
        Assert.False(screen.GetProperty("searchOnOpen").GetBoolean());
        Assert.Equal("https://example.co.jp/{ID}", screen.GetProperty("columns")[1].GetProperty("link").GetProperty("url").GetString());
        Assert.DoesNotContain("CUSTOMERS", screen.GetRawText());

        _database.OnExecute = (_, _) => Task.FromResult(FakeScreenDatabase.Rows(["ID:int", "NAME:nvarchar"], ["1", "あ"], ["2", "い"], ["3", "う"]));
        var rows = await (await PostAsync(client, "rows", Rows(columns: ["ID", "NAME"]))).ReadJsonAsync();

        var labels = rows.GetProperty("labels").GetProperty("ID").EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetString());
        Assert.Equal(new Dictionary<string, string?> { ["1"] = "東京商店", ["2"] = "大阪商店" }, labels);
        // 値そのものは変えない
        Assert.Equal("1", rows.GetProperty("rows")[0][0].GetString());
    }

    [Theory]
    [InlineData(ColumnType.Boolean, "true", "false")]
    [InlineData(ColumnType.Date, "2026-04-01T00:00:00", "2026-04-02T00:00:00")]
    public async Task 書き方の違う日付とはいいいえも_見せる文字に置き換える(ColumnType type, string first, string second)
    {
        await SetUpAsync(_app);
        var config = Config();
        await SaveAsync(_app, new SaveConfig(ConfigType.Screen, "s1", config with
        {
            Columns = [config.Columns[0] with { Type = type, Aggregate = null, Display = new(DisplaySource.Sql, null, "SELECT A, B FROM M") }, .. config.Columns.Skip(1)],
        }, 1));
        object[] keys = type == ColumnType.Boolean ? [true, false] : [new DateTime(2026, 4, 1), new DateTime(2026, 4, 2)];
        _options.OnQuery = (_, _, _) => Task.FromResult(FakeExternalDatabase.Rows(["V", "L"], [keys[0], "甲"], [keys[1], "乙"]));
        _database.OnExecute = (_, _) => Task.FromResult(FakeScreenDatabase.Rows(["ID:x"], [first], [second]));

        var rows = await (await PostAsync(_app.CreateClient(), "rows", Rows(sort: [], columns: ["ID"]))).ReadJsonAsync();

        var labels = rows.GetProperty("labels").GetProperty("ID");
        Assert.Equal(("甲", "乙"), (labels.GetProperty(first).GetString(), labels.GetProperty(second).GetString()));
    }

    [Theory]
    [InlineData("SELECT ID, NAME FROM CUSTOMERS", 1)]
    [InlineData("SELECT ID, NAME FROM CUSTOMERS WHERE OWNER = :userId", 2)]
    public async Task 置き換えの対応は_本人の情報を使うSQLのときだけ_人ごとに読む(string sql, int expected)
    {
        var count = 0;
        _options.OnQuery = (_, _, _) =>
        {
            Interlocked.Increment(ref count);
            return Task.FromResult(FakeExternalDatabase.Rows(["V", "L"], ["1", "東京商店"]));
        };
        var column = Config().Columns[0] with { Display = new(DisplaySource.Sql, null, sql) };
        var displays = _app.Services.GetRequiredService<Server.Access.ColumnDisplays>();

        foreach (var user in new[] { "U1", "U2" })
        {
            var view = ScreenViewBuilder.Unrestricted(Config(), DatabaseProvider.SqlServer,
                new UserProfile(user, user, "", new Dictionary<string, string?>(), true), new DateOnly(2026, 12, 25));
            Assert.Equal("東京商店", (await displays.FindAsync(view, column, Ct))!["1"]);
        }

        Assert.Equal(expected, count);
    }

    [Fact]
    public async Task 本人の所属名を取得できないとき_それを使う画面は空の結果ではなく理由を返す()
    {
        using var app = TestApp.SignedInAs("U1", "admin", x =>
        {
            x.AddSingleton<IScreenDatabase>(_database);
            x.AddSingleton<IExternalDatabase>(_options);
            x.AddSingleton<Server.Access.IDirectoryUsers>(new FailedDirectory());
        });
        await SetUpAsync(app);
        await SaveAsync(app, new SaveConfig(ConfigType.Screen, "s1", Config() with { Restrictions = [new("g", RowFilterSql: "DEPT <> :department")] }, 1),
            new SaveConfig(ConfigType.Group, "g", new GroupConfig("制限", "", [new UserListRule(["U1"])]), 0));

        var response = await PostAsync(app.CreateClient(), "rows", Rows());

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var problem = await response.ReadJsonAsync();
        Assert.Equal("external_unavailable", problem.GetProperty("code").GetString());
        Assert.Contains("所属名", problem.GetProperty("detail").GetString());
        Assert.Empty(_database.Statements);
    }

    private sealed class FailedDirectory : Server.Access.IDirectoryUsers
    {
        public Task<Server.Access.DirectoryResult> FindAsync(string userId, CancellationToken ct)
            => Task.FromResult(new Server.Access.DirectoryResult(Server.Access.DirectoryState.Failed, Reason: "停止中"));

        public Task<IReadOnlyList<Server.Access.DirectoryUser>> ListAsync(CancellationToken ct)
            => Task.FromResult<IReadOnlyList<Server.Access.DirectoryUser>>([]);
    }

    [Fact]
    public async Task 一行多く取って続きの有無を決め_並べ替えだけの列は返さない()
    {
        await SetUpAsync(_app);
        var client = _app.CreateClient();

        var first = await (await PostAsync(client, "rows", Rows())).ReadJsonAsync();

        Assert.Equal("[[\"あ\"],[\"い\"]]", JsonSerializer.Serialize(first.GetProperty("rows"), JavaScriptOptions));
        Assert.True(first.GetProperty("hasMore").GetBoolean());
        Assert.Equal("3", _database.Statements.Last().Parameters.Single(x => x.Name == "l").Value);

        await PostAsync(client, "rows", Rows(after: first.GetProperty("nextAfter").GetString(), offset: 2));

        var next = _database.Statements.Last();
        Assert.Equal(["い", "2", "0"], next.Parameters.Where(x => x.Name is "k0" or "k1" or "o").Select(x => x.Value));

        var all = await (await PostAsync(client, "rows", Rows(limit: 3))).ReadJsonAsync();
        Assert.False(all.GetProperty("hasMore").GetBoolean());
        Assert.Equal(JsonValueKind.Null, all.GetProperty("nextAfter").ValueKind);
    }

    private static readonly JsonSerializerOptions JavaScriptOptions = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Fact]
    public async Task 行の応答にDBの時間を示し_画面側の処理時間と分けて測れる()
    {
        await SetUpAsync(_app);
        _database.OnExecute = async (_, ct) =>
        {
            await Task.Delay(60, ct);
            return FakeScreenDatabase.Rows(["NAME:nvarchar"], ["あ"]);
        };

        var response = await PostAsync(_app.CreateClient(), "rows", Rows());

        var timing = Assert.Single(response.Headers.GetValues("Server-Timing"));
        var match = System.Text.RegularExpressions.Regex.Match(timing, @"^db;dur=(\d+)$");
        Assert.True(match.Success, timing);
        Assert.InRange(int.Parse(match.Groups[1].Value), 50, 5_000);
    }

    [Fact]
    public async Task キーが空の行からは位置を返さず行番号で続ける()
    {
        await SetUpAsync(_app);
        _database.OnExecute = (_, _) => Task.FromResult(FakeScreenDatabase.Rows(["NAME:nvarchar", "ID:int"], ["あ", null], ["い", "2"]));

        var body = await (await PostAsync(_app.CreateClient(), "rows", Rows(limit: 1))).ReadJsonAsync();

        Assert.True(body.GetProperty("hasMore").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("nextAfter").ValueKind);
    }

    [Fact]
    public async Task ほかの人や別の条件の位置は使えない()
    {
        await SetUpAsync(_app);
        var client = _app.CreateClient();
        var after = (await (await PostAsync(client, "rows", Rows())).ReadJsonAsync()).GetProperty("nextAfter").GetString()!;
        Assert.DoesNotContain("い", after);

        foreach (var body in new[]
        {
            Rows(after: "x"), Rows(after: after, filter: When("ID", "eq", "1")),
            Rows(after: after, sort: [new { column = "NAME", direction = "desc" }]),
        })
        {
            var response = await PostAsync(client, "rows", body);
            Assert.Equal((HttpStatusCode.BadRequest, "cursor_invalid"), (response.StatusCode, await CodeAsync(response)));
        }

        var cursor = _app.Services.GetRequiredService<DataViewer.Server.Api.ScreenCursor>();
        var position = new CursorPosition([new("い", "nvarchar")]);
        var text = cursor.Protect("U1", "s1", "h", position);
        Assert.Equal(position.Values, cursor.Unprotect("u1", "s1", "h", text)!.Values);
        Assert.Null(cursor.Unprotect("U2", "s1", "h", text));
        Assert.Null(cursor.Unprotect("U1", "s2", "h", text));

        // 定義が変わったら、同じ条件でも使えない
        await SaveAsync(_app, new SaveConfig(ConfigType.Screen, "s1", Config() with { Name = "変更後" }, 1));
        Assert.Equal("cursor_invalid", await CodeAsync(await PostAsync(client, "rows", Rows(after: after))));
    }

    [Fact]
    public async Task 知らない列を使うと画面の変更として知らせる()
    {
        await SetUpAsync(_app);
        var client = _app.CreateClient();

        foreach (var body in new[]
        {
            Rows(columns: ["SECRET"]), Rows(sort: [new { column = "SECRET", direction = "asc" }]),
            Rows(sort: [new { column = "AREA", direction = "asc" }]), Rows(filter: When("SECRET", "isNull")),
        })
        {
            var response = await PostAsync(client, "rows", body);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            var text = await response.Content.ReadAsStringAsync(Ct);
            Assert.Contains("screen_changed", text);
            Assert.DoesNotContain("SECRET", text);
        }

        Assert.Equal("screen_changed", await CodeAsync(await PostAsync(client, "count", new { filter = When("SECRET", "isNull") })));
        Assert.Empty(_database.Statements);
    }

    [Fact]
    public async Task 形の合わない要求は入力エラーになる()
    {
        await SetUpAsync(_app);
        var client = _app.CreateClient();

        foreach (var body in new[]
        {
            Rows(limit: 0), Rows(limit: 1001), Rows(offset: -1), Rows(columns: []), Rows(columns: ["ID", "ID"]),
            Rows(sort: [ByName, ByName]), Rows(filter: When("ID", "eq", "abc")),
        })
        {
            var response = await PostAsync(client, "rows", body);
            Assert.Equal((HttpStatusCode.BadRequest, "validation_failed"), (response.StatusCode, await CodeAsync(response)));
        }

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, "rows", new { columns = new[] { "ID" }, limit = 1 })).StatusCode);
    }

    [Fact]
    public async Task 件数と合計を返す()
    {
        await SetUpAsync(_app);
        var client = _app.CreateClient();
        _database.OnExecute = (x, _) => Task.FromResult(FakeScreenDatabase.Rows(["ID:int"], ["12345678901234"]));

        Assert.Equal(12345678901234, (await (await PostAsync(client, "count", new { })).ReadJsonAsync()).GetProperty("count").GetInt64());
        var totals = (await (await PostAsync(client, "totals", new { })).ReadJsonAsync()).GetProperty("totals");
        Assert.Equal("{\"ID\":\"12345678901234\"}", totals.GetRawText());
    }

    [Fact]
    public async Task SQLの選択肢を返す()
    {
        await SetUpAsync(_app);
        var client = _app.CreateClient();

        Assert.Equal("""[{"value":"1","label":"東京"},{"value":"2","label":"2"}]""",
            JsonSerializer.Serialize(await client.GetJsonAsync($"{Url}/options/AREA"), JavaScriptOptions));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/options/NAME", Ct)).StatusCode);

        _options.OnQuery = (_, _, _) => throw new ExternalDatabaseException("DB からの応答：AREAS がない");
        var response = await client.GetAsync($"{Url}/options/AREA", Ct);
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.DoesNotContain("AREAS", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task 時間切れと接続不可とSQLの誤りを区別する()
    {
        await SetUpAsync(_app);
        var client = _app.CreateClient();
        foreach (var (error, status, code) in new (Exception, HttpStatusCode, string)[]
        {
            (new QueryTimeoutException("基幹DB"), HttpStatusCode.GatewayTimeout, "query_timeout"),
            (new ExternalDatabaseException("reader でログインできません"), HttpStatusCode.BadGateway, "external_unavailable"),
            (new QueryFailedException("SECRET_TABLE がありません"), HttpStatusCode.InternalServerError, "query_failed"),
        })
        {
            _database.OnExecute = (_, _) => throw error;
            var response = await PostAsync(client, "rows", Rows());
            var problem = await response.ReadJsonAsync();
            Assert.Equal((status, code), (response.StatusCode, problem.GetProperty("code").GetString()));
            var detail = problem.GetProperty("detail").GetString()!;
            Assert.DoesNotContain("SECRET_TABLE", detail);
            Assert.DoesNotContain("reader", detail);
            Assert.Contains(code == "query_failed" ? "問い合わせ番号" : "基幹DB", detail);
        }
    }

    [Fact]
    public async Task 接続が切れたら問い合わせを取り消す()
    {
        await SetUpAsync(_app);
        var client = _app.CreateClient();
        var started = new TaskCompletionSource();
        var canceled = new TaskCompletionSource();
        _database.OnExecute = async (_, ct) =>
        {
            ct.Register(canceled.SetResult);
            started.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        };
        var token = (await client.GetJsonAsync("/api/session")).GetProperty("csrfToken").GetString();
        using var source = new CancellationTokenSource();
        var request = new HttpRequestMessage(HttpMethod.Post, $"{Url}/rows")
        {
            Content = System.Net.Http.Json.JsonContent.Create(Rows()), Headers = { { "X-CSRF-Token", token } },
        };

        var sending = client.SendAsync(request, source.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        await source.CancelAsync();

        await canceled.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending);
    }

    /// <summary>U1 に、番号と地域の列を見せない。</summary>
    private async Task RestrictAsync(params string[] hidden)
    {
        await SetUpAsync(_app);
        await SaveAsync(_app,
            new SaveConfig(ConfigType.Group, "g", new GroupConfig("社外", "", [new UserListRule(["U1"])]), 0),
            new SaveConfig(ConfigType.Screen, "s1", Config() with
            {
                InitialSort = [new("ID", SortDirection.Desc), new("NAME", SortDirection.Asc)],
                Restrictions = [new("g", hidden, RowFilterSql: "OWNER = :userId")],
            }, 1));
    }

    [Fact]
    public async Task 行の制限がある人の選択肢は_見られる行にある値だけにする()
    {
        await RestrictAsync();
        _database.OnExecute = (_, _) => Task.FromResult(FakeScreenDatabase.Rows(["AREA:nvarchar"], ["1"]));
        var client = _app.CreateClient();

        Assert.Equal("""[{"value":"1","label":"東京"}]""",
            JsonSerializer.Serialize(await client.GetJsonAsync($"{Url}/options/AREA"), JavaScriptOptions));

        var statement = Assert.Single(_database.Statements);
        Assert.Contains("SELECT DISTINCT", statement.Text);
        Assert.Contains("OWNER = ", statement.Text);
        Assert.Equal(["1", "2"], statement.Parameters.Where(x => x.Name.StartsWith('p')).Select(x => x.Value));
    }

    [Fact]
    public async Task 行の制限がある人も_絞り込みに使わない列の選択肢を取れる()
    {
        await SetUpAsync(_app);
        var config = Config();
        await SaveAsync(_app,
            new SaveConfig(ConfigType.Group, "g", new GroupConfig("社外", "", [new UserListRule(["U1"])]), 0),
            new SaveConfig(ConfigType.Screen, "s1", config with
            {
                Columns = [config.Columns[0], config.Columns[1], config.Columns[2] with { Filterable = false }],
                Restrictions = [new("g", [], RowFilterSql: "OWNER = :userId")],
            }, 1));
        _database.OnExecute = (_, _) => Task.FromResult(FakeScreenDatabase.Rows(["AREA:nvarchar"], ["1"]));

        var response = await _app.CreateClient().GetAsync($"{Url}/options/AREA", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""[{"value":"1","label":"東京"}]""", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task 行の制限がない人の選択肢は_一覧を調べずに返す()
    {
        await SetUpAsync(_app);

        await _app.CreateClient().GetJsonAsync($"{Url}/options/AREA");

        Assert.Empty(_database.Statements);
    }

    [Fact]
    public async Task 隠した列を指定しても値を得られず_存在しない列と同じ応答になる()
    {
        await RestrictAsync("ID", "AREA");
        var client = _app.CreateClient();

        var screen = await client.GetJsonAsync(Url);
        Assert.Equal("NAME", Assert.Single(screen.GetProperty("columns").EnumerateArray()).GetProperty("name").GetString());
        Assert.Equal("NAME", Assert.Single(screen.GetProperty("initialSort").EnumerateArray()).GetProperty("column").GetString());

        foreach (var name in new[] { "ID", "なし" })
        {
            foreach (var body in new[]
            {
                Rows(columns: [name]), Rows(sort: [new { column = name, direction = "asc" }]), Rows(filter: When(name, "isNull")),
            })
            {
                var response = await PostAsync(client, "rows", body);
                Assert.Equal((HttpStatusCode.Conflict, "screen_changed"), (response.StatusCode, await CodeAsync(response)));
            }

            Assert.Equal("screen_changed", await CodeAsync(await PostAsync(client, "totals", new { filter = When(name, "isNull") })));
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/options/AREA", Ct)).StatusCode);
        Assert.Equal("{}", (await (await PostAsync(client, "totals", new { })).ReadJsonAsync()).GetProperty("totals").GetRawText());
        Assert.Empty(_database.Statements);
    }

    [Fact]
    public async Task 隠したキーの値が続きの位置から読めない()
    {
        await RestrictAsync("ID");
        _database.OnExecute = (_, _) => Task.FromResult(FakeScreenDatabase.Rows(["NAME:nvarchar", "ID:int"], ["あ", "987654"], ["い", "2"]));

        var body = await (await PostAsync(_app.CreateClient(), "rows", Rows(limit: 1))).ReadJsonAsync();

        Assert.NotNull(body.GetProperty("nextAfter").GetString());
        Assert.DoesNotContain("987654", body.GetRawText());
        Assert.Contains("(OWNER = @userId", Assert.Single(_database.Statements).Text);
    }

    [Fact]
    public async Task すべての列が隠れる人には見せない()
    {
        await RestrictAsync("ID", "NAME", "AREA");

        var response = await _app.CreateClient().GetAsync(Url, Ct);

        Assert.Equal((HttpStatusCode.Forbidden, "permission_denied"), (response.StatusCode, await CodeAsync(response)));
    }
}
