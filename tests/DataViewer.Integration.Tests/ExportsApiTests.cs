using System.Net;
using System.Text;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace DataViewer.Integration.Tests;

public sealed class ExportsApiTests : IDisposable
{
    private const string Url = "/api/screens/s1/exports";

    private static readonly Resource Screen = new(ResourceType.Screen, "s1");

    private readonly FakeScreenDatabase _database = new()
    {
        OnExecute = (_, _) => Task.FromResult(FakeScreenDatabase.Rows(
            ["NAME:nvarchar", "ID:int", "AREA:nvarchar"], ["a", "1", "1"], ["b,\"c\"", "2", "9"], [null, "3", null])),
    };

    private readonly FakeExternalDatabase _options = new()
    {
        OnQuery = (_, _, _) => Task.FromResult(FakeExternalDatabase.Rows(["V", "L"], ["1", "東京"])),
    };

    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-23T01:05:00Z", null));

    private TestApp _app;

    public ExportsApiTests() => _app = CreateApp("U1");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _app.Dispose();

    private TestApp CreateApp(string userId) => TestApp.SignedInAs(userId, "admin", x =>
    {
        x.AddSingleton<IScreenDatabase>(_database);
        x.AddSingleton<IExternalDatabase>(_options);
        x.AddSingleton<TimeProvider>(_time);
    });

    private string ExportsDirectory => Path.Combine(_app.DataDirectory, "exports");

    private static ScreenConfig Config(string name = "受注一覧") => new(
        name, "/orders", "c", new(SourceMode.Sql, Sql: "SELECT * FROM T", KeyColumns: ["ID"]),
        [
            new("ID", "番号", ColumnType.Number, "int"),
            new("NAME", "名前", ColumnType.Text, "nvarchar", Options: new([new("a", "エー")])),
            new("AREA", "地域", ColumnType.Text, "nvarchar", Options: new(Sql: "SELECT V, L FROM AREAS")),
            new("SECRET", "秘密", ColumnType.Text, "nvarchar"),
        ], [new("NAME", SortDirection.Asc)]);

    /// <summary>U1 と U2 に閲覧を、U1 にだけ出力を許可した検索画面を用意する。U1 には SECRET を見せず、自分の行だけを見せる。</summary>
    private static Task SetUpAsync(TestApp app, string name = "受注一覧")
    {
        Subject[] users = [new(SubjectType.User, "U1"), new(SubjectType.User, "U2")];
        return app.Services.GetRequiredService<IConfigStore>().ApplyAsync(
        [
            new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig([.. users.Select(x => new AccessRule(x, Effect.Allow))]), 0),
            new SaveConfig(ConfigType.Connection, "c", new ConnectionConfig("基幹DB", DatabaseProvider.SqlServer, "h", null, "D", false, false, new("r", null), null), 0),
            new SaveConfig(ConfigType.Group, "g", new GroupConfig("社外", "", [new UserListRule(["U1"])]), 0),
            new SaveConfig(ConfigType.Screen, "s1", Config(name) with { Restrictions = [new("g", ["SECRET"], RowFilterSql: "OWNER = :userId")] }, 0),
            new SaveConfig(ConfigType.Permissions, Screen.Key, new PermissionsConfig(
            [
                .. users.Select(x => new PermissionEntry(x, Right.View, Effect.Allow)),
                new(users[0], Right.Export, Effect.Allow),
            ]), 0),
        ], "admin", Ct);
    }

    private Task SetUpAsync(string name = "受注一覧") => SetUpAsync(_app, name);

    private static object Body(string format = "csv", string[]? columns = null, object? filter = null, string encoding = "utf8Bom")
        => new { filter, sort = new[] { new { column = "ID", direction = "desc" } }, columns = columns ?? ["NAME", "ID", "AREA"], format, encoding };

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, object body) => client.SendWithTokenAsync(HttpMethod.Post, Url, body);

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
        => (await response.ReadJsonAsync()).GetProperty("code").GetString();

    private static async Task<(System.Text.Json.JsonElement Json, string Id)> ExportAsync(HttpClient client, object? body = null)
    {
        var response = await PostAsync(client, body ?? Body());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.ReadJsonAsync();
        return (json, json.GetProperty("exportId").GetString()!);
    }

    [Fact]
    public async Task 条件と並び順と列のとおりに全件を出力する()
    {
        await SetUpAsync();
        var client = _app.CreateClient();

        var response = await PostAsync(client, Body(filter: new { kind = "condition", column = "ID", @operator = "gte", values = new[] { "1" } }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.ReadJsonAsync();
        Assert.Equal(3, json.GetProperty("rows").GetInt32());
        var statement = _database.Statements.Single();
        Assert.Contains("ORDER BY", statement.Text);
        Assert.DoesNotContain("FETCH", statement.Text);
        Assert.Contains("OWNER = ", statement.Text);
        Assert.Contains(statement.Parameters, x => x.Value == "1");

        var file = await client.GetAsync($"/api/exports/{json.GetProperty("exportId").GetString()}", Ct);
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal("text/csv", file.Content.Headers.ContentType!.MediaType);
        var bytes = await file.Content.ReadAsByteArrayAsync(Ct);
        Assert.Equal("名前,番号,地域\r\nエー,1,東京\r\n\"b,\"\"c\"\"\",2,9\r\n,3,\r\n", Encoding.UTF8.GetString(bytes.AsSpan(3)));
    }

    [Fact]
    public async Task Excelで出力する()
    {
        await SetUpAsync();
        var client = _app.CreateClient();

        var (_, id) = await ExportAsync(client, Body("xlsx"));

        var file = await client.GetAsync($"/api/exports/{id}", Ct);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file.Content.Headers.ContentType!.MediaType);
        var bytes = await file.Content.ReadAsByteArrayAsync(Ct);
        Assert.Equal("PK"u8.ToArray(), bytes.Take(2));
    }

    [Fact]
    public async Task 出力の権限がなければ断る()
    {
        using var other = CreateApp("U2");
        await SetUpAsync(other);

        var response = await PostAsync(other.CreateClient(), Body());

        Assert.Equal((HttpStatusCode.Forbidden, "permission_denied"), (response.StatusCode, await CodeAsync(response)));
        Assert.Empty(_database.Statements);
    }

    [Fact]
    public async Task 見せない列は出せない()
    {
        await SetUpAsync();

        var response = await PostAsync(_app.CreateClient(), Body(columns: ["NAME", "SECRET"]));

        Assert.Equal((HttpStatusCode.Conflict, "screen_changed"), (response.StatusCode, await CodeAsync(response)));
        Assert.Empty(_database.Statements);
    }

    [Fact]
    public async Task 列の指定が正しくなければ断る()
    {
        await SetUpAsync();
        var client = _app.CreateClient();

        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(client, Body(columns: []))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(client, Body(columns: ["ID", "ID"]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(client, Body(format: "pdf"))).StatusCode);
    }

    [Fact]
    public async Task 選択肢の列は表示名で出し_取れなければ値のまま出す()
    {
        await SetUpAsync();
        _options.OnQuery = (_, _, _) => throw new ExternalDatabaseException("接続できません");
        var client = _app.CreateClient();

        var (_, id) = await ExportAsync(client);

        var text = Encoding.UTF8.GetString((await client.GetByteArrayAsync($"/api/exports/{id}", Ct)).AsSpan(3));
        // 固定の選択肢は表示名、DB から取れなかった選択肢は値のまま
        Assert.StartsWith("名前,番号,地域\r\nエー,1,1\r\n", text);
    }

    [Fact]
    public async Task 他人の番号では受け取れない()
    {
        await SetUpAsync();
        var (_, id) = await ExportAsync(_app.CreateClient());

        // 番号を知っていても、作った本人でなければ開けない（ログインする人はアプリごとに決まるため、預かりで確かめる）
        var store = _app.Services.GetRequiredService<DataViewer.Server.Exporting.ExportStore>();
        Assert.Null(store.Take("U2", id));
        Assert.Equal(HttpStatusCode.OK, (await _app.CreateClient().GetAsync($"/api/exports/{id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task 一度受け取ったら消える()
    {
        await SetUpAsync();
        var client = _app.CreateClient();
        var (_, id) = await ExportAsync(client);

        (await client.GetAsync($"/api/exports/{id}", Ct)).Dispose();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/exports/{id}", Ct)).StatusCode);
        Assert.Empty(Directory.GetFiles(ExportsDirectory));
    }

    [Fact]
    public async Task 十分を過ぎたら受け取れずファイルも消える()
    {
        await SetUpAsync();
        var client = _app.CreateClient();
        var (_, id) = await ExportAsync(client);
        Assert.Single(Directory.GetFiles(ExportsDirectory));

        _time.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
        _app.Services.GetRequiredService<DataViewer.Server.Exporting.ExportStore>().Sweep();

        Assert.Empty(Directory.GetFiles(ExportsDirectory));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/exports/{id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task 書く途中で失敗したら一時ファイルを残さない()
    {
        await SetUpAsync();
        _database.OnStream = async (_, onRow, ct) =>
        {
            await onRow(["a", "1", "1"], ct);
            throw new ExternalDatabaseException("切れました");
        };

        var response = await PostAsync(_app.CreateClient(), Body());

        Assert.Equal((HttpStatusCode.BadGateway, "external_unavailable"), (response.StatusCode, await CodeAsync(response)));
        Assert.Empty(Directory.GetFiles(ExportsDirectory));
    }

    [Fact]
    public async Task 時間切れなら理由を返す()
    {
        await SetUpAsync();
        _database.OnStream = (_, _, _) => throw new QueryTimeoutException("基幹DB");

        var response = await PostAsync(_app.CreateClient(), Body());

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        Assert.Contains("出力が 10 分以内に終わりませんでした。条件を絞ってください。", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task 出力の制限時間はサーバーの設定で短くできる()
    {
        // App Service は、応答のない要求を約 230 秒で切るため
        _app.Dispose();
        _app = new TestApp(
            ("Authentication:Mode", "Development"),
            ("Authentication:DevelopmentUserId", "U1"),
            ("Access:BootstrapAdministrators:0", "admin"),
            ("Export:LimitSeconds", "200"))
        {
            ReplaceServices = x =>
            {
                x.AddSingleton<IScreenDatabase>(_database);
                x.AddSingleton<IExternalDatabase>(_options);
                x.AddSingleton<TimeProvider>(_time);
            },
        };
        await SetUpAsync();
        _database.OnStream = (_, _, _) => throw new QueryTimeoutException("基幹DB");

        var response = await PostAsync(_app.CreateClient(), Body());

        Assert.Equal(TimeSpan.FromSeconds(200), _database.StreamLimit);
        Assert.Contains("出力が 200 秒以内に終わりませんでした。条件を絞ってください。", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task SQLが失敗したら出力に合う文言で理由を返す()
    {
        await SetUpAsync();
        _database.OnStream = (_, _, _) => throw new QueryFailedException("ORA-00942");

        var response = await PostAsync(_app.CreateClient(), Body());

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("出力できませんでした。管理者に問い合わせ番号", text);
        Assert.DoesNotContain("検索できませんでした", text);
    }

    [Fact]
    public async Task 同じ人が同時に出力できるのは2件までで終われば次を出力できる()
    {
        await SetUpAsync();
        var running = 0;
        var release = new TaskCompletionSource();
        _database.OnStream = async (_, onRow, ct) =>
        {
            Interlocked.Increment(ref running);
            await release.Task.WaitAsync(ct);
            await onRow(["a", "1", "1"], ct);
            return [];
        };
        var client = _app.CreateClient();
        var first = PostAsync(client, Body());
        var second = PostAsync(client, Body());
        // PC が混んでいると始まるまでに時間がかかるため、長めに待つ
        for (var i = 0; i < 1500 && Volatile.Read(ref running) < 2; i++)
        {
            await Task.Delay(20, Ct);
        }

        Assert.Equal(2, Volatile.Read(ref running));
        var third = await PostAsync(client, Body());

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.Contains("出力は同時に 2 件までです。今の出力が終わってから、もう一度出力してください。", await third.Content.ReadAsStringAsync(Ct));
        release.SetResult();
        Assert.Equal(HttpStatusCode.OK, (await first).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await second).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, Body())).StatusCode);
    }

    [Fact]
    public async Task 要求が切れたらDBの読み出しも取り消す()
    {
        await SetUpAsync();
        var started = new TaskCompletionSource();
        var canceled = new TaskCompletionSource();
        _database.OnStream = async (_, onRow, ct) =>
        {
            await onRow(["a", "1", "1"], ct);
            started.SetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
                canceled.SetResult();
                throw;
            }

            return [];
        };
        var client = _app.CreateClient();
        var session = await client.GetJsonAsync("/api/session");
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var request = new HttpRequestMessage(HttpMethod.Post, Url) { Content = System.Net.Http.Json.JsonContent.Create(Body()) };
        request.Headers.Add("X-CSRF-Token", session.GetProperty("csrfToken").GetString());

        var sending = client.SendAsync(request, source.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending);
        await canceled.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        // 消し終わるまで少し待つ
        for (var i = 0; i < 50 && Directory.GetFiles(ExportsDirectory).Length > 0; i++)
        {
            await Task.Delay(100, Ct);
        }

        Assert.Empty(Directory.GetFiles(ExportsDirectory));
    }

    [Fact]
    public async Task Excelの上限を超えたら理由を返す()
    {
        await SetUpAsync();
        _database.OnStream = (_, _, _) => throw new DataViewer.Core.Exporting.ExportLimitException("Excel の 1 シートに入る 1,048,575 行を超えています。CSV で出力するか、条件を絞ってください。");

        var response = await PostAsync(_app.CreateClient(), Body("xlsx"));

        Assert.Equal((HttpStatusCode.BadRequest, "export_limit"), (response.StatusCode, await CodeAsync(response)));
        Assert.Contains("1,048,575 行を超えています", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task 日本語のファイル名を送る()
    {
        await SetUpAsync("受注/一覧:2026");
        var client = _app.CreateClient();

        var (json, id) = await ExportAsync(client);

        // 地域（既定は東京）の時刻を使う
        Assert.Equal("受注_一覧_2026_20261223_1005.csv", json.GetProperty("fileName").GetString());
        var file = await client.GetAsync($"/api/exports/{id}", Ct);
        var disposition = file.Content.Headers.ContentDisposition!;
        Assert.Equal("attachment", disposition.DispositionType);
        Assert.Equal("受注_一覧_2026_20261223_1005.csv", disposition.FileNameStar);
    }

    [Fact]
    public async Task 起動時に前回の一時ファイルを消す()
    {
        Directory.CreateDirectory(ExportsDirectory);
        var left = Path.Combine(ExportsDirectory, "前回.tmp");
        await File.WriteAllTextAsync(left, "x", Ct);

        await SetUpAsync();
        (await _app.CreateClient().GetAsync("/api/session", Ct)).Dispose();

        Assert.False(File.Exists(left));
    }

    [Fact]
    public async Task 一覧にない古い一時ファイルも掃除で消し書きかけのファイルは残す()
    {
        await SetUpAsync();
        (await _app.CreateClient().GetAsync("/api/session", Ct)).Dispose();
        Directory.CreateDirectory(ExportsDirectory);
        // 取り消しの直後に消せなかったファイル（一覧に登録する前）と、ほかの人が書いている途中のファイル
        var orphan = Path.Combine(ExportsDirectory, "取り消し.tmp");
        var writing = Path.Combine(ExportsDirectory, "書きかけ.tmp");
        await File.WriteAllTextAsync(orphan, "x", Ct);
        await File.WriteAllTextAsync(writing, "x", Ct);
        File.SetLastWriteTimeUtc(orphan, _time.GetUtcNow().UtcDateTime - TimeSpan.FromMinutes(21));
        File.SetLastWriteTimeUtc(writing, _time.GetUtcNow().UtcDateTime - TimeSpan.FromMinutes(5));

        _app.Services.GetRequiredService<DataViewer.Server.Exporting.ExportStore>().Sweep();

        Assert.False(File.Exists(orphan));
        Assert.True(File.Exists(writing));
    }

    [Fact]
    public async Task 十万行を出力してもメモリが増え続けない()
    {
        await SetUpAsync();
        var growth = 0L;
        _database.OnStream = async (_, onRow, ct) =>
        {
            var start = GC.GetTotalMemory(true);
            for (var i = 0; i < 100_000; i++)
            {
                await onRow([$"品名{i}の説明", i.ToString(System.Globalization.CultureInfo.InvariantCulture), "1"], ct);
                if (i == 90_000)
                {
                    growth = GC.GetTotalMemory(true) - start;
                }
            }

            return [];
        };

        var (json, _) = await ExportAsync(_app.CreateClient(), Body("xlsx"));

        Assert.Equal(100_000, json.GetProperty("rows").GetInt32());
        Assert.InRange(growth, long.MinValue, 32L * 1024 * 1024);
    }

    [Fact]
    public async Task 表示を置き換える列は_置き換えた文字で出力する()
    {
        await SetUpAsync();
        var config = Config();
        await _app.Services.GetRequiredService<IConfigStore>().ApplyAsync(
            [new SaveConfig(ConfigType.Screen, "s1", config with
            {
                Columns = [config.Columns[0] with { Display = new(DisplaySource.Sql, null, "SELECT ID, NAME FROM CUSTOMERS") }, .. config.Columns.Skip(1)],
            }, 1)], "admin", Ct);
        _options.OnQuery = (sql, _, _) => Task.FromResult(sql.Contains("CUSTOMERS", StringComparison.Ordinal)
            ? FakeExternalDatabase.Rows(["V", "L"], ["1", "東京商店"], ["2", "大阪商店"])
            : FakeExternalDatabase.Rows(["V", "L"], ["1", "東京"]));
        _database.OnExecute = (_, _) => Task.FromResult(FakeScreenDatabase.Rows(["ID:int", "AREA:nvarchar"], ["1", "1"], ["2", "9"], ["3", null]));
        var client = _app.CreateClient();

        var (_, id) = await ExportAsync(client, Body(columns: ["ID", "AREA"]));

        var bytes = await (await client.GetAsync($"/api/exports/{id}", Ct)).Content.ReadAsByteArrayAsync(Ct);
        // 対応のない値は、そのまま出す
        Assert.Equal("番号,地域\r\n東京商店,東京\r\n大阪商店,9\r\n3,\r\n", Encoding.UTF8.GetString(bytes.AsSpan(3)));
    }
}
