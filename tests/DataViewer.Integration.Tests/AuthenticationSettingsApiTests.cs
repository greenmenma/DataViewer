using System.Net;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DataViewer.Integration.Tests;

public sealed class AuthenticationSettingsApiTests : IDisposable
{
    private const string Path = "/api/admin/settings/authentication";

    private static readonly string TenantId = Guid.NewGuid().ToString();
    private static readonly string ClientId = Guid.NewGuid().ToString();

    private readonly List<TestApp> _apps = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        foreach (var app in _apps)
        {
            app.Dispose();
        }
    }

    private HttpClient Start(string userId = "admin", Func<HttpRequestMessage, HttpResponseMessage>? metadata = null)
    {
        var app = TestApp.SignedInAs(userId, "admin", services =>
        {
            if (metadata is not null)
            {
                services.AddHttpClient("entra-metadata").ConfigurePrimaryHttpMessageHandler(() => new FakeHandler(metadata));
            }
        });
        _apps.Add(app);
        return app.CreateClient();
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Uri> Requested { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requested.Add(request.RequestUri!);
            return Task.FromResult(respond(request));
        }
    }

    private static object EntraId(string tenantId, string clientId)
        => new { mode = "entraId", userIdRule = new { stripDomain = false, stripUpnSuffix = true, casing = "upper" }, entraId = new { tenantId, clientId, userIdClaim = "oid" } };

    [Fact]
    public async Task 保存した値を返し再起動までは動いている方式も返す()
    {
        var client = Start();

        var saved = await client.PutWithTokenAsync(Path, new { value = EntraId(TenantId, ClientId), version = 0 });
        var after = await client.GetJsonAsync(Path);

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(("entraId", TenantId, 1), (
            after.GetProperty("value").GetProperty("mode").GetString(),
            after.GetProperty("value").GetProperty("entraId").GetProperty("tenantId").GetString(),
            after.GetProperty("version").GetInt32()));
        Assert.Equal("development", after.GetProperty("running").GetProperty("mode").GetString());
        // 設定ファイルで決まった項目を画面で示せるよう、動いている変換規則も返す
        Assert.Equal("upper", after.GetProperty("running").GetProperty("userIdRule").GetProperty("casing").GetString());
        Assert.False(after.GetProperty("clientSecretConfigured").GetBoolean());
    }

    [Fact]
    public async Task 本人を指定した設定と合わなくなる変換規則は確認を求める()
    {
        var client = Start();
        await _apps[^1].Services.GetRequiredService<IConfigStore>().ApplyAsync([new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id,
            new AccessRulesConfig([new(new Subject(SubjectType.User, "U9"), Effect.Deny)]), 0)], "admin", Ct);
        object Windows(string casing) => new { value = new { mode = "windows", userIdRule = new { stripDomain = true, stripUpnSuffix = false, casing } }, version = 0 };

        var lower = await client.PutWithTokenAsync(Path, Windows("lower"));
        var same = await client.PutWithTokenAsync(Path, Windows("upper"));
        var confirmed = await client.PutWithTokenAsync(Path + "?confirmed=true", new { value = new { mode = "windows", userIdRule = new { stripDomain = true, stripUpnSuffix = false, casing = "lower" } }, version = 1 });

        Assert.Equal(HttpStatusCode.Conflict, lower.StatusCode);
        var problem = await lower.ReadJsonAsync();
        Assert.Equal("user_ids_changed", problem.GetProperty("code").GetString());
        Assert.Equal("本人を指定した許可・拒否のユーザー ID 1 件が、新しい規則で変換したログイン後の ID と合わなくなります（U9 → u9）。合わない拒否は効かなくなります。保存した後、「メニュー」（全体と、それぞれの権限）と「グループ」で ID を直してください。",
            problem.GetProperty("detail").GetString());
        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
    }

    [Fact]
    public async Task 保存していなければWindows認証の既定を返す()
    {
        var value = (await Start().GetJsonAsync(Path)).GetProperty("value");

        Assert.Equal(("windows", true, "upper"), (
            value.GetProperty("mode").GetString(),
            value.GetProperty("userIdRule").GetProperty("stripDomain").GetBoolean(),
            value.GetProperty("userIdRule").GetProperty("casing").GetString()));
    }

    [Fact]
    public async Task 開発用ログインは保存できない()
    {
        var response = await Start().PutWithTokenAsync(Path, new { value = new { mode = "development", userIdRule = new { } }, version = 0 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("開発用ログインは画面からは選べません。", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "c", "entraId.tenantId")]
    [InlineData("a/b", "c", "entraId.tenantId")]
    [InlineData("example.onmicrosoft.com", "", "entraId.clientId")]
    [InlineData("example.onmicrosoft.com", "not-guid", "entraId.clientId")]
    public async Task EntraIdではテナントIDとクライアントIDが要る(string tenantId, string clientId, string field)
    {
        var response = await Start().PutWithTokenAsync(Path, new { value = EntraId(tenantId, clientId == "c" ? ClientId : clientId), version = 0 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.ReadJsonAsync()).GetProperty("errors");
        Assert.Contains(errors.EnumerateArray(), x => x.GetProperty("field").GetString() == field);
    }

    [Fact]
    public async Task 設定ファイルで決まっている項目を示す()
    {
        var overridden = (await Start().GetJsonAsync(Path)).GetProperty("overridden");

        Assert.Equal(["mode"], overridden.EnumerateArray().Select(x => x.GetString()));
    }

    [Theory]
    [InlineData(@"EXAMPLE\u1001", true, false, "upper", "U1001")]
    [InlineData("u1001@example.co.jp", false, true, "keep", "u1001")]
    public async Task IDの変換を試せる(string sample, bool stripDomain, bool stripUpnSuffix, string casing, string expected)
    {
        var response = await Start().SendWithTokenAsync(HttpMethod.Post, Path + "/convert",
            new { sample, rule = new { stripDomain, stripUpnSuffix, casing } });

        Assert.Equal(expected, (await response.ReadJsonAsync()).GetProperty("userId").GetString());
    }

    [Fact]
    public async Task IDの部分がなければ理由を返す()
    {
        var response = await Start().SendWithTokenAsync(HttpMethod.Post, Path + "/convert",
            new { sample = @"EXAMPLE\", rule = new { stripDomain = true, stripUpnSuffix = false, casing = "upper" } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task テナントが見つかればokを返す()
    {
        Uri? requested = null;
        var client = Start(metadata: request =>
        {
            requested = request.RequestUri;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
        });

        var result = await (await client.SendWithTokenAsync(HttpMethod.Post, Path + "/check", new { tenantId = TenantId })).ReadJsonAsync();

        Assert.True(result.GetProperty("ok").GetBoolean());
        Assert.Equal($"https://login.microsoftonline.com/{TenantId}/v2.0/.well-known/openid-configuration", requested?.ToString());
    }

    [Fact]
    public async Task テナントが見つからなければ理由を返す()
    {
        var client = Start(metadata: _ => new HttpResponseMessage(HttpStatusCode.BadRequest));

        var result = await (await client.SendWithTokenAsync(HttpMethod.Post, Path + "/check", new { tenantId = TenantId })).ReadJsonAsync();

        Assert.Equal((false, "テナントが見つかりません。テナント ID を確かめてください。"),
            (result.GetProperty("ok").GetBoolean(), result.GetProperty("message").GetString()));
    }

    [Fact]
    public async Task つながらなければ理由を返す()
    {
        var client = Start(metadata: _ => throw new HttpRequestException("接続できない"));

        var result = await (await client.SendWithTokenAsync(HttpMethod.Post, Path + "/check", new { tenantId = TenantId })).ReadJsonAsync();

        Assert.Equal("Microsoft のサインインの場所に接続できません。サーバーからインターネットに出られるかを確かめてください。",
            result.GetProperty("message").GetString());
    }

    [Fact]
    public async Task 管理者でなければ使えない()
    {
        var app = TestApp.SignedInAs("U1", "admin");
        _apps.Add(app);
        await app.Services.GetRequiredService<IConfigStore>().ApplyAsync(
            [new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig([new(new Subject(SubjectType.User, "U1"), Effect.Allow)]), 0)],
            "admin", Ct);

        var response = await app.CreateClient().GetAsync(Path, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
