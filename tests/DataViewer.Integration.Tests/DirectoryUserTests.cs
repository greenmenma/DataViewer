using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Filtering;
using DataViewer.Core.Identity;
using DataViewer.Infrastructure.Storage;
using DataViewer.Server.Access;
using Microsoft.Extensions.Time.Testing;

namespace DataViewer.Integration.Tests;

/// <summary>表示名と所属名は、ユーザー情報の設定で取れなければ、Active Directory の値を使う。</summary>
public sealed class DirectoryUserTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-24T09:00:00+09:00", null));
    private readonly FakeExternalDatabase _database = new()
    {
        OnQuery = (_, _, _) => Task.FromResult(FakeExternalDatabase.Rows(["NAME"], ["佐藤 健"])),
    };

    private readonly FakeDirectory _directory = new();
    private readonly EfConfigStore _store;
    private readonly UserAccessService _service;

    public DirectoryUserTests()
    {
        AppDatabase.Migrate(_temp.Path);
        _store = new EfConfigStore(() => AppDatabase.Open(_temp.Path), _time, []);
        _service = new UserAccessService(_store, _database, new BootstrapAdministrators([], new UserIdRule()), _time, _directory);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task ユーザー情報の設定がなければActiveDirectoryの値を使う()
    {
        _directory.Users["U1"] = new("U1", "青木 花子", "営業部");

        var access = await _service.GetAsync("U1", Ct);

        Assert.Equal("青木 花子", access.Profile.DisplayName);
        Assert.Equal("営業部", access.Profile.Department);
        // グループの条件でも使える
        Assert.Equal("営業部", access.Profile.Attributes[UserAttributes.Department]);
    }

    [Fact]
    public async Task ユーザー情報の設定で表示名を取れればそちらを使う()
    {
        _directory.Users["U1"] = new("U1", "青木 花子", "営業部");
        await _store.ApplyAsync(
            [new SaveConfig(ConfigType.UserSource, UserSourceConfig.Id, new UserSourceConfig([new("c", "SELECT NAME FROM T WHERE ID = :userId",
                new Dictionary<string, string> { ["NAME"] = "displayName" })]), 0)],
            "admin", Ct);

        var access = await _service.GetAsync("U1", Ct);

        Assert.Equal("佐藤 健", access.Profile.DisplayName);
        // 設定で取れない所属名は、Active Directory の値で補う
        Assert.Equal("営業部", access.Profile.Department);
    }

    [Fact]
    public async Task 表示名が見つからなければユーザーIDのまま()
    {
        var access = await _service.GetAsync("U1", Ct);

        Assert.Equal("U1", access.Profile.DisplayName);
        Assert.Equal(["U1"], _directory.Asked);
        // 「いない」と分かったときは、取得の失敗とはしない
        Assert.Empty(access.Profile.Unavailable);
    }

    [Fact]
    public async Task 所属名を条件に使うグループは_調べられないときに判定できないとする()
    {
        _directory.Failure = "停止中";
        await _store.ApplyAsync(
            [new SaveConfig(ConfigType.Group, "sales", new GroupConfig("営業", "",
                [new AttributeRule(new FilterCondition(UserAttributes.Department, FilterOperator.Eq, ["営業部"]))]), 0)], "admin", Ct);

        var failed = await _service.GetAsync("U1", Ct);
        Assert.Equal(Membership.Unknown, Assert.Single(failed.Groups).State);
        Assert.Equal("停止中", failed.Profile.DirectoryNote);
        Assert.Equal([UserAttributes.DisplayName, UserAttributes.Department], failed.Profile.Unavailable);

        _directory.Failure = null;
        _directory.Users["U1"] = new("U1", "青木 花子", "営業部");
        _service.Clear();
        Assert.Equal(Membership.Member, Assert.Single((await _service.GetAsync("U1", Ct)).Groups).State);
    }

    private sealed class FakeDirectory : IDirectoryUsers
    {
        public Dictionary<string, DirectoryUser> Users { get; } = [];

        public List<string> Asked { get; } = [];

        public string? Failure { get; set; }

        public Task<DirectoryResult> FindAsync(string userId, CancellationToken ct)
        {
            Asked.Add(userId);
            return Task.FromResult(Failure is not null ? new DirectoryResult(DirectoryState.Failed, Reason: Failure)
                : Users.TryGetValue(userId, out var user) ? new(DirectoryState.Found, user) : new(DirectoryState.Missing));
        }

        public Task<IReadOnlyList<DirectoryUser>> ListAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<DirectoryUser>>([.. Users.Values]);
    }
}
