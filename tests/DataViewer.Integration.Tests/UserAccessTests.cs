using System.Net;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Identity;
using DataViewer.Core.Queries;
using DataViewer.Infrastructure.Storage;
using DataViewer.Server.Access;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace DataViewer.Integration.Tests;

public sealed class UserAccessTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-22T09:00:00+09:00", null));
    private readonly FakeExternalDatabase _database = new()
    {
        OnQuery = (_, _, _) => Task.FromResult(FakeExternalDatabase.Rows(["NAME", "DEPT"], ["佐藤 健", "営業部"])),
    };

    private readonly EfConfigStore _store;
    private readonly UserAccessService _service;

    public UserAccessTests()
    {
        AppDatabase.Migrate(_temp.Path);
        _store = new EfConfigStore(() => AppDatabase.Open(_temp.Path), _time, []);
        _service = new UserAccessService(_store, _database, new BootstrapAdministrators(["ADMIN"], new UserIdRule()), _time);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _temp.Dispose();

    /// <summary>氏名を取得し、U1 の利用を許可する設定。</summary>
    private static ConfigChange[] Setup(int version = 0) =>
    [
        new SaveConfig(ConfigType.UserSource, UserSourceConfig.Id, new UserSourceConfig([new("c", "SELECT NAME, DEPT FROM T WHERE ID = :userId",
            new Dictionary<string, string> { ["NAME"] = "displayName", ["DEPT"] = "department" })]), version),
        new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id,
            new AccessRulesConfig([new(new Subject(SubjectType.User, "U1"), Effect.Allow)]), version),
    ];

    [Fact]
    public async Task 二回目は問い合わせない()
    {
        await _store.ApplyAsync(Setup(), "admin", Ct);

        var first = await _service.GetAsync("U1", Ct);
        await _service.GetAsync("u1", Ct);

        Assert.Equal(("佐藤 健", "営業部", true), (first.Profile.DisplayName, first.Profile.Department, first.System.IsAllowed));
        Assert.Single(_database.Queries);
    }

    [Fact]
    public async Task 十分たつと問い合わせ直す()
    {
        await _store.ApplyAsync(Setup(), "admin", Ct);
        await _service.GetAsync("U1", Ct);

        _time.Advance(TimeSpan.FromMinutes(9));
        await _service.GetAsync("U1", Ct);
        Assert.Single(_database.Queries);

        _time.Advance(TimeSpan.FromMinutes(2));
        await _service.GetAsync("U1", Ct);
        Assert.Equal(2, _database.Queries.Count);
    }

    [Fact]
    public async Task 失敗した結果は三十秒で問い合わせ直す()
    {
        await _store.ApplyAsync(Setup(), "admin", Ct);
        var normal = _database.OnQuery;
        _database.OnQuery = (_, _, _) => throw new ExternalDatabaseException("停止中");
        Assert.Equal("U1", (await _service.GetAsync("U1", Ct)).Profile.DisplayName);
        _database.OnQuery = normal;

        _time.Advance(TimeSpan.FromSeconds(29));
        Assert.Equal("U1", (await _service.GetAsync("U1", Ct)).Profile.DisplayName);

        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal("佐藤 健", (await _service.GetAsync("U1", Ct)).Profile.DisplayName);
    }

    [Fact]
    public async Task 設定を保存するとすぐ反映する()
    {
        await _store.ApplyAsync(Setup(), "admin", Ct);
        Assert.True((await _service.GetAsync("U1", Ct)).System.IsAllowed);

        await _store.ApplyAsync(
            [new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig([]), 1)], "admin", Ct);

        Assert.False((await _service.GetAsync("U1", Ct)).System.IsAllowed);
    }

    [Fact]
    public async Task すぐに反映を押すと問い合わせ直す()
    {
        await _store.ApplyAsync(Setup(), "admin", Ct);
        await _service.GetAsync("U1", Ct);

        _service.Clear();
        await _service.GetAsync("U1", Ct);

        Assert.Equal(2, _database.Queries.Count);
    }

    [Fact]
    public async Task 同時の要求は一回にまとめ_打ち切られた要求も例外を出さずに結果を待つ()
    {
        await _store.ApplyAsync(Setup(), "admin", Ct);
        var answer = new TaskCompletionSource<QueryResult>();
        _database.OnQuery = (_, _, ct) => answer.Task.WaitAsync(ct);
        using var aborted = new CancellationTokenSource();

        var first = _service.GetAsync("U1", aborted.Token);
        var second = _service.GetAsync("U1", Ct);
        await aborted.CancelAsync();
        answer.SetResult(FakeExternalDatabase.Rows(["NAME", "DEPT"], ["佐藤 健", "営業部"]));

        // 判定には十秒の時間切れがあるため、打ち切られても待ってから終える（VS のデバッグが毎回止まらないように）
        Assert.Equal("佐藤 健", (await first).Profile.DisplayName);
        Assert.Equal("佐藤 健", (await second).Profile.DisplayName);
        Assert.Single(_database.Queries);
    }

    [Fact]
    public async Task 応答がなければ十秒で打ち切る()
    {
        await _store.ApplyAsync(Setup(), "admin", Ct);
        _database.OnQuery = async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        };

        var pending = _service.GetAsync("U1", Ct);
        while (_database.Queries.IsEmpty)
        {
            await Task.Delay(5, Ct);
        }

        _time.Advance(TimeSpan.FromSeconds(10));

        var access = await pending.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.True(access.System.IsAllowed);
        Assert.False(access.Profile.IsComplete);
    }

    [Fact(Timeout = 10_000)]
    public async Task 外部DBが応答しなくても管理者は入れる()
    {
        var database = new FakeExternalDatabase
        {
            OnQuery = async (_, _, ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                throw new InvalidOperationException();
            },
        };
        using var app = TestApp.SignedInAs("admin", "admin", s => s.AddSingleton<IExternalDatabase>(database));
        var client = app.CreateClient();
        await app.Services.GetRequiredService<IConfigStore>().ApplyAsync(
            [new SaveConfig(ConfigType.Connection, "c", new ConnectionConfig("c", DatabaseProvider.Oracle, "h", null, "d", false, false, null, null), 0), .. Setup()],
            "admin", TestContext.Current.CancellationToken);

        var session = await client.GetJsonAsync("/api/session");

        Assert.Equal("ADMIN", session.GetProperty("displayName").GetString());
        Assert.True(session.GetProperty("isAdministrator").GetBoolean());
    }

    [Fact]
    public async Task セッションに表示名と所属名が入る()
    {
        using var app = TestApp.SignedInAs("U1", "admin", s => s.AddSingleton<IExternalDatabase>(_database));
        var client = app.CreateClient();
        await app.Services.GetRequiredService<IConfigStore>().ApplyAsync(
            [new SaveConfig(ConfigType.Connection, "c", new ConnectionConfig("c", DatabaseProvider.Oracle, "h", null, "d", false, false, null, null), 0), .. Setup()],
            "admin", Ct);

        var session = await client.GetJsonAsync("/api/session");

        Assert.Equal("佐藤 健", session.GetProperty("displayName").GetString());
        Assert.Equal("営業部", session.GetProperty("department").GetString());
        Assert.False(session.GetProperty("isAdministrator").GetBoolean());
    }

    [Fact]
    public async Task 拒否したアクセスは一度だけ記録する()
    {
        using var app = TestApp.SignedInAs("U9", "admin");
        var client = app.CreateClient();

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/session", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/session", Ct)).StatusCode);

        await using var db = AppDatabase.Open(app.DataDirectory);
        var log = await db.AccessLogs.SingleAsync(Ct);
        Assert.Equal(("U9", "/api/session", "system_access_denied"), (log.UserId, log.Path, log.Reason));
    }
}
