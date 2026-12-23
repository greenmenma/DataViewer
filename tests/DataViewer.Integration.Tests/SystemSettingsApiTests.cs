using System.Net;
using System.Net.Http.Json;
using System.Text;

namespace DataViewer.Integration.Tests;

public class SystemSettingsApiTests
{
    private const string Path = "/api/admin/settings/system";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static object Body(string systemName, int version = 0)
        => new { value = new { systemName, showConfidential = false, confidentialText = "社外秘" }, version };

    private static TestApp CreateApp() => TestApp.SignedInAs("U1001", administrator: "U1001");

    [Theory]
    [InlineData("/api/admin/settings/system", "PUT")]
    [InlineData("/api/admin/connections", "POST")]
    [InlineData("/api/admin/menus", "POST")]
    [InlineData("/api/admin/access-rules", "PUT")]
    public async Task 設定の中身がない保存は500でなく400になる(string path, string method)
    {
        using var app = CreateApp();
        var client = app.CreateClient();

        var response = await client.SendWithTokenAsync(new HttpMethod(method), path, new { value = (object?)null, version = 0 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CSRFトークンなしの保存は400になる()
    {
        using var app = CreateApp();
        var client = app.CreateClient();

        var response = await client.PutAsJsonAsync(Path, Body("変更後"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("csrf_invalid", (await response.ReadJsonAsync()).GetProperty("code").GetString());
        var current = await client.GetJsonAsync(Path);
        Assert.Equal("データビュアー", current.GetProperty("value").GetProperty("systemName").GetString());
        Assert.Equal(0, current.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task システム名を保存すると次のセッションに反映される()
    {
        using var app = CreateApp();
        var client = app.CreateClient();

        var response = await client.PutWithTokenAsync(Path, Body(" 受注ビューアー "));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, (await response.ReadJsonAsync()).GetProperty("version").GetInt32());
        var session = await client.GetJsonAsync("/api/session");
        Assert.Equal("受注ビューアー", session.GetProperty("systemName").GetString());
        Assert.False(session.GetProperty("showConfidential").GetBoolean());
        Assert.Equal("社外秘", session.GetProperty("confidentialText").GetString());
    }

    [Fact]
    public async Task 古い版での保存は409になる()
    {
        using var app = CreateApp();
        var client = app.CreateClient();
        await client.PutWithTokenAsync(Path, Body("先に保存"));

        var response = await client.PutWithTokenAsync(Path, Body("後から保存"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("settings_conflict", (await response.ReadJsonAsync()).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("", HttpStatusCode.BadRequest)]
    [InlineData("  　", HttpStatusCode.BadRequest)]
    [InlineData("100", HttpStatusCode.OK)]
    [InlineData("101", HttpStatusCode.BadRequest)]
    public async Task システム名は1文字から100文字まで(string input, HttpStatusCode expected)
    {
        using var app = CreateApp();
        var name = int.TryParse(input, out var length) ? new string('あ', length) : input;

        Assert.Equal(expected, (await app.CreateClient().PutWithTokenAsync(Path, Body(name))).StatusCode);
    }

    [Theory]
    [InlineData("infinite", 100, 30, HttpStatusCode.OK)]
    [InlineData("page", 10, 1, HttpStatusCode.OK)]
    [InlineData("page", 500, 300, HttpStatusCode.OK)]
    [InlineData("page", 9, 30, HttpStatusCode.BadRequest)]
    [InlineData("page", 501, 30, HttpStatusCode.BadRequest)]
    [InlineData("page", 100, 0, HttpStatusCode.BadRequest)]
    [InlineData("page", 100, 301, HttpStatusCode.BadRequest)]
    public async Task 新しい検索画面の既定は検索画面と同じ範囲で保存できる(string mode, int pageSize, int timeout, HttpStatusCode expected)
    {
        using var app = CreateApp();
        var client = app.CreateClient();
        var body = new
        {
            value = new { systemName = "名前", showConfidential = false, confidentialText = "", defaultPagingMode = mode, defaultPageSize = pageSize, defaultTimeoutSeconds = timeout },
            version = 0,
        };

        Assert.Equal(expected, (await client.PutWithTokenAsync(Path, body)).StatusCode);
        if (expected == HttpStatusCode.OK)
        {
            var value = (await client.GetJsonAsync(Path)).GetProperty("value");
            Assert.Equal((mode, pageSize, timeout), (value.GetProperty("defaultPagingMode").GetString(), value.GetProperty("defaultPageSize").GetInt32(), value.GetProperty("defaultTimeoutSeconds").GetInt32()));
        }
    }

    [Fact]
    public async Task 新しい検索画面の既定は前からの設定では一覧を続きで読み30秒にする()
    {
        using var app = CreateApp();

        var value = (await app.CreateClient().GetJsonAsync(Path)).GetProperty("value");

        Assert.Equal(("infinite", 100, 30), (value.GetProperty("defaultPagingMode").GetString(), value.GetProperty("defaultPageSize").GetInt32(), value.GetProperty("defaultTimeoutSeconds").GetInt32()));
    }

    [Theory]
    [InlineData(true, HttpStatusCode.BadRequest)]
    [InlineData(false, HttpStatusCode.OK)]
    public async Task 機密表示の文字は表示するときだけ必須(bool showConfidential, HttpStatusCode expected)
    {
        using var app = CreateApp();
        var body = new { value = new { systemName = "名前", showConfidential, confidentialText = " " }, version = 0 };

        Assert.Equal(expected, (await app.CreateClient().PutWithTokenAsync(Path, body)).StatusCode);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "value": { "systemName": null }, "version": 0 }""")]
    [InlineData("""{ "value": { "systemName": "名前", "confidentialText": null }, "version": 0 }""")]
    [InlineData("""{ "value": { "systemName": "名前" }, "version": -1 }""")]
    [InlineData("これはJSONではない")]
    public async Task 形の合わない本文は400になる(string json)
    {
        using var app = CreateApp();
        var client = app.CreateClient();
        var token = (await client.GetJsonAsync("/api/session")).GetProperty("csrfToken").GetString();
        var request = new HttpRequestMessage(HttpMethod.Put, Path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-CSRF-Token", token);

        var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task URLの大文字小文字が変わっても保存できる()
    {
        using var app = TestApp.SignedInAs("U1001", administrator: "U1001", pathBase: "/DataViewer");
        var client = app.CreateClient();

        var response = await client.PutWithTokenAsync(
            "/DataViewer" + Path, Body("変更後"), sessionPath: "/dataviewer/api/session");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task 印刷の上限とCSVの数式対策を保存して読める()
    {
        using var app = CreateApp();
        var client = app.CreateClient();
        var body = new { value = new { systemName = "受注", showConfidential = false, confidentialText = "", printLimit = 12_000, csvFormulaGuard = true }, version = 0 };

        var response = await client.PutWithTokenAsync(Path, body);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var value = (await client.GetJsonAsync(Path)).GetProperty("value");
        Assert.Equal(12_000, value.GetProperty("printLimit").GetInt32());
        Assert.True(value.GetProperty("csvFormulaGuard").GetBoolean());
    }

    [Theory]
    [InlineData(99, HttpStatusCode.BadRequest)]
    [InlineData(100, HttpStatusCode.OK)]
    [InlineData(20_000, HttpStatusCode.OK)]
    [InlineData(20_001, HttpStatusCode.BadRequest)]
    public async Task 印刷の上限が範囲の外なら保存しない(int printLimit, HttpStatusCode expected)
    {
        using var app = CreateApp();
        var body = new { value = new { systemName = "受注", showConfidential = false, confidentialText = "", printLimit }, version = 0 };

        var response = await app.CreateClient().PutWithTokenAsync(Path, body);

        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.BadRequest)
        {
            Assert.Contains("印刷の上限は 100〜20,000 行で入力してください。", await response.Content.ReadAsStringAsync(Ct));
        }
    }

    [Fact]
    public async Task 前の段階の設定は既定値で読む()
    {
        using var app = CreateApp();
        var client = app.CreateClient();
        Assert.Equal(5_000, (await client.GetJsonAsync(Path)).GetProperty("value").GetProperty("printLimit").GetInt32());

        // 段階 5 までの画面が送る形（新しい項目がない）でも保存でき、既定値になる
        await client.PutWithTokenAsync(Path, Body("前の形"));

        var value = (await client.GetJsonAsync(Path)).GetProperty("value");
        Assert.Equal(5_000, value.GetProperty("printLimit").GetInt32());
        Assert.False(value.GetProperty("csvFormulaGuard").GetBoolean());
    }

    [Fact]
    public async Task セッションの応答に印刷の上限を返す()
    {
        using var app = CreateApp();
        var client = app.CreateClient();
        await client.PutWithTokenAsync(
            Path, new { value = new { systemName = "受注", showConfidential = false, confidentialText = "", printLimit = 300 }, version = 0 });

        Assert.Equal(300, (await client.GetJsonAsync("/api/session")).GetProperty("printLimit").GetInt32());
    }
}
