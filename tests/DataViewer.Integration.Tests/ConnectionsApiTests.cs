using System.Net;
using System.Text.Json;
using DataViewer.Core.Queries;
using DataViewer.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DataViewer.Integration.Tests;

public sealed class ConnectionsApiTests : IDisposable
{
    private const string Url = "/api/admin/connections";
    private const string Password = "Himitsu-9f3a";

    private readonly FakeExternalDatabase _database = new();
    private readonly TestApp _app;
    private readonly HttpClient _client;

    public ConnectionsApiTests()
    {
        _app = TestApp.SignedInAs("admin", "admin", s => s.AddSingleton<IExternalDatabase>(_database));
        _client = _app.CreateClient();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _app.Dispose();

    private static Dictionary<string, object?> Value(string? password = Password) => new()
    {
        ["name"] = "販売",
        ["provider"] = "SqlServer",
        ["host"] = "db.example",
        ["port"] = null,
        ["database"] = "SALES",
        ["integratedSecurity"] = false,
        ["trustServerCertificate"] = false,
        ["read"] = new { userName = "reader", password },
        ["write"] = null,
    };

    private async Task<(string Id, int Version)> CreateAsync()
    {
        var response = await _client.SendWithTokenAsync(HttpMethod.Post, Url, new { value = Value() });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.ReadJsonAsync();
        return (json.GetProperty("id").GetString()!, json.GetProperty("version").GetInt32());
    }

    private static string[] Fields(JsonElement problem)
        => [.. problem.GetProperty("errors").EnumerateArray().Select(x => x.GetProperty("field").GetString()!)];

    [Fact]
    public async Task 応答と履歴にパスワードが出ない()
    {
        var (id, _) = await CreateAsync();

        var body = (await _client.GetJsonAsync($"{Url}/{id}")).GetRawText() + (await _client.GetJsonAsync(Url)).GetRawText();
        Assert.DoesNotContain(Password, body);
        Assert.DoesNotContain("protectedPassword", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"hasPassword\":true", body);

        await using (var db = AppDatabase.Open(_app.DataDirectory))
        {
            var history = await db.ConfigHistories.SingleAsync(Ct);
            Assert.Contains("reader", history.Json);
            Assert.DoesNotContain("protectedPassword", history.Json, StringComparison.OrdinalIgnoreCase);
        }

        SqliteConnection.ClearAllPools();
        foreach (var file in Directory.GetFiles(_app.DataDirectory, "*", SearchOption.AllDirectories))
        {
            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            Assert.DoesNotContain(Password, await reader.ReadToEndAsync(Ct));
        }
    }

    [Fact]
    public async Task パスワードを省略すると今の値を残す()
    {
        var (id, version) = await CreateAsync();
        var value = Value(password: null);
        value["name"] = "販売（新）";

        var saved = await _client.SendWithTokenAsync(HttpMethod.Put, $"{Url}/{id}", new { value, version });

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var stored = await _client.GetJsonAsync($"{Url}/{id}");
        Assert.Equal("販売（新）", stored.GetProperty("value").GetProperty("name").GetString());
        Assert.True(stored.GetProperty("value").GetProperty("read").GetProperty("hasPassword").GetBoolean());
    }

    [Theory]
    [InlineData("host", "other.example")]
    [InlineData("port", 1444)]
    [InlineData("database", "OTHER")]
    [InlineData("provider", "PostgreSql")]
    [InlineData("userName", "someone")]
    public async Task 接続先を変えたらパスワードの再入力が必要(string field, object changed)
    {
        var (id, version) = await CreateAsync();
        var value = Value(password: null);
        if (field == "userName")
        {
            value["read"] = new { userName = changed, password = (string?)null };
        }
        else
        {
            value[field] = changed;
        }

        var saved = await _client.SendWithTokenAsync(HttpMethod.Put, $"{Url}/{id}", new { value, version });
        var tested = await _client.SendWithTokenAsync(HttpMethod.Post, $"{Url}/test", new { id, value });

        Assert.Equal(HttpStatusCode.BadRequest, saved.StatusCode);
        Assert.Equal(["read.password"], Fields(await saved.ReadJsonAsync()));
        Assert.Equal(HttpStatusCode.BadRequest, tested.StatusCode);
        Assert.Empty(_database.Tests);
    }

    [Fact]
    public async Task 接続先が同じならテストに保存済みのパスワードを使う()
    {
        var (id, _) = await CreateAsync();

        var tested = await _client.SendWithTokenAsync(HttpMethod.Post, $"{Url}/test", new { id, value = Value(password: null) });

        Assert.True((await tested.ReadJsonAsync()).GetProperty("ok").GetBoolean());
        Assert.NotNull(Assert.Single(_database.Tests).Read!.ProtectedPassword);
    }

    [Fact]
    public async Task 同じ名前の接続は登録できない()
    {
        await CreateAsync();

        var response = await _client.SendWithTokenAsync(HttpMethod.Post, Url, new { value = Value() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["name"], Fields(await response.ReadJsonAsync()));
    }

    [Fact]
    public async Task 接続テストの失敗は理由を返しパスワードを含めない()
    {
        _database.OnTest = _ => throw new ExternalDatabaseException("ログインに失敗しました。");

        var response = await _client.SendWithTokenAsync(HttpMethod.Post, $"{Url}/test", new { value = Value() });

        var json = await response.ReadJsonAsync();
        Assert.False(json.GetProperty("ok").GetBoolean());
        Assert.Equal("ログインに失敗しました。", json.GetProperty("message").GetString());
        Assert.DoesNotContain(Password, json.GetRawText());
    }

    [Theory]
    [InlineData("name", "")]
    [InlineData("host", "db.example;Password=x")]
    [InlineData("host", "")]
    [InlineData("port", 70000)]
    [InlineData("database", "")]
    public async Task 入力の誤りを欄ごとに返す(string field, object value)
    {
        var body = Value();
        body[field] = value;

        var response = await _client.SendWithTokenAsync(HttpMethod.Post, Url, new { value = body });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([field], Fields(await response.ReadJsonAsync()));
    }

    [Fact]
    public async Task 削除できる()
    {
        var (id, version) = await CreateAsync();

        var response = await _client.SendWithTokenAsync(HttpMethod.Delete, $"{Url}/{id}?version={version}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"{Url}/{id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task 古い版番号では409になる()
    {
        var (id, version) = await CreateAsync();

        var response = await _client.SendWithTokenAsync(
            HttpMethod.Put, $"{Url}/{id}", new { value = Value(), version = version + 1 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("settings_conflict", (await response.ReadJsonAsync()).GetProperty("code").GetString());
    }
}
