using System.Net;
using System.Text.Json;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DataViewer.Integration.Tests;

/// <summary>管理者がいないときに、最初に開いた人が管理者になる。</summary>
public sealed class SetupApiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>サーバーの設定ファイルに管理者を書いていないアプリ。</summary>
    private static TestApp WithoutAdministrators()
        => new(("Authentication:Mode", "Development"), ("Authentication:DevelopmentUserId", "U1"),
            ("Access:BootstrapAdministrators:0", ""));

    /// <summary>同じアプリに、別の人としてログインした client。</summary>
    private static HttpClient As(TestApp app, string userId)
        => app.CreateDefaultClient(new CookieHandler($"DataViewer.DevelopmentUser={userId}"));

    private static async Task<HttpResponseMessage> ClaimAsync(HttpClient client, bool withToken = true)
    {
        var setup = await client.GetJsonAsync("/api/setup");
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/setup/administrator");
        if (withToken)
        {
            request.Headers.Add("X-CSRF-Token", setup.GetProperty("csrfToken").GetString());
        }

        return await client.SendAsync(request, Ct);
    }

    [Fact]
    public async Task 管理者がいなければ管理者になれると返す()
    {
        using var app = WithoutAdministrators();

        var setup = await As(app, "U1").GetJsonAsync("/api/setup");

        Assert.True(setup.GetProperty("canClaimAdministrator").GetBoolean());
        Assert.Equal("U1", setup.GetProperty("userId").GetString());
        Assert.False(string.IsNullOrEmpty(setup.GetProperty("csrfToken").GetString()));
    }

    [Fact]
    public async Task なった人はすぐに設定のAPIを使える()
    {
        using var app = WithoutAdministrators();
        var client = As(app, "U1");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/session", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await ClaimAsync(client)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/admin/settings/system", Ct)).StatusCode);
        Assert.True((await client.GetJsonAsync("/api/session")).GetProperty("isAdministrator").GetBoolean());
    }

    [Fact]
    public async Task 二人目は409になる()
    {
        using var app = WithoutAdministrators();
        await ClaimAsync(As(app, "U1"));
        var second = As(app, "U2");

        Assert.False((await second.GetJsonAsync("/api/setup")).GetProperty("canClaimAdministrator").GetBoolean());
        var response = await ClaimAsync(second);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("administrator_exists", (await response.ReadJsonAsync()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await second.GetAsync("/api/session", Ct)).StatusCode);
    }

    [Fact]
    public async Task 同時に押しても一人だけがなれる()
    {
        using var app = WithoutAdministrators();
        var clients = Enumerable.Range(1, 5).Select(x => As(app, $"U{x}")).ToList();
        var tokens = await Task.WhenAll(clients.Select(async x =>
            (await x.GetJsonAsync("/api/setup")).GetProperty("csrfToken").GetString()));

        var responses = await Task.WhenAll(clients.Select((x, i) =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/setup/administrator");
            request.Headers.Add("X-CSRF-Token", tokens[i]);
            return x.SendAsync(request, Ct);
        }));

        Assert.Single(responses, x => x.StatusCode == HttpStatusCode.NoContent);
        Assert.All(responses.Where(x => x.StatusCode != HttpStatusCode.NoContent),
            x => Assert.Equal(HttpStatusCode.Conflict, x.StatusCode));
    }

    [Fact]
    public async Task 設定ファイルに管理者がいればなれない()
    {
        using var app = TestApp.SignedInAs("U9", administrator: "U1");
        var client = app.CreateClient();

        Assert.False((await client.GetJsonAsync("/api/setup")).GetProperty("canClaimAdministrator").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await ClaimAsync(client)).StatusCode);
    }

    [Fact]
    public async Task だれがなったかが履歴に残る()
    {
        using var app = WithoutAdministrators();
        var client = As(app, "U1");
        await ClaimAsync(client);

        var history = await client.GetJsonAsync("/api/admin/history");

        var rows = history.GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(rows, x => x.GetProperty("type").GetString() == "accessRules" && ChangedBy(x).StartsWith("U1"));
        Assert.Contains(rows, x => x.GetProperty("type").GetString() == "permissions" && ChangedBy(x).StartsWith("U1"));
    }

    [Fact]
    public async Task 利用許可で拒否されている人はなれず_ほかの人の道もふさがない()
    {
        using var app = WithoutAdministrators();
        await app.Services.GetRequiredService<IConfigStore>().ApplyAsync(
            [new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id,
                new AccessRulesConfig([new AccessRule(new Subject(SubjectType.User, "U1"), Effect.Deny)]), 0)],
            "test", Ct);
        var denied = As(app, "U1");

        Assert.False((await denied.GetJsonAsync("/api/setup")).GetProperty("canClaimAdministrator").GetBoolean());
        var response = await ClaimAsync(denied);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("administrator_blocked", (await response.ReadJsonAsync()).GetProperty("code").GetString());
        var other = As(app, "U2");
        Assert.True((await other.GetJsonAsync("/api/setup")).GetProperty("canClaimAdministrator").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await ClaimAsync(other)).StatusCode);
    }

    [Fact]
    public async Task CSRFのトークンがなければ断る()
    {
        using var app = WithoutAdministrators();

        Assert.Equal(HttpStatusCode.BadRequest, (await ClaimAsync(As(app, "U1"), withToken: false)).StatusCode);
    }

    private static string ChangedBy(JsonElement row) => row.GetProperty("changedBy").GetString()!;

    /// <summary>開発用ログインの利用者と、サーバーが返した Cookie（CSRF など）を送る。</summary>
    private sealed class CookieHandler(string user) : DelegatingHandler
    {
        private readonly Dictionary<string, string> _cookies = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            request.Headers.Remove("Cookie");
            request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(x => $"{x.Key}={x.Value}").Prepend(user)));
            var response = await base.SendAsync(request, ct);
            if (response.Headers.TryGetValues("Set-Cookie", out var values))
            {
                foreach (var pair in values.Select(x => x.Split(';')[0].Split('=', 2)).Where(x => x.Length == 2))
                {
                    _cookies[pair[0]] = pair[1];
                }
            }

            return response;
        }
    }
}
