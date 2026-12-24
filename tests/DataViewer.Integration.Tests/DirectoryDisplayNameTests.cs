using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Identity;
using DataViewer.Infrastructure.Storage;
using DataViewer.Server.Access;
using Microsoft.Extensions.Time.Testing;

namespace DataViewer.Integration.Tests;

/// <summary>表示名は、ユーザー情報の設定で取れなければ、Windows（Active Directory）の表示名を使う。</summary>
public sealed class DirectoryDisplayNameTests : IDisposable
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

    public DirectoryDisplayNameTests()
    {
        AppDatabase.Migrate(_temp.Path);
        _store = new EfConfigStore(() => AppDatabase.Open(_temp.Path), _time, []);
        _service = new UserAccessService(_store, _database, new BootstrapAdministrators([], new UserIdRule()), _time, _directory);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task ユーザー情報の設定がなければWindowsの表示名を使う()
    {
        _directory.Names["U1"] = "青木 花子";

        var access = await _service.GetAsync("U1", Ct);

        Assert.Equal("青木 花子", access.Profile.DisplayName);
        // 権限の判定（グループの条件の :displayName）には使わない
        Assert.False(access.Profile.Attributes.ContainsKey(UserAttributes.DisplayName));
    }

    [Fact]
    public async Task ユーザー情報の設定で表示名を取れればそちらを使う()
    {
        _directory.Names["U1"] = "青木 花子";
        await _store.ApplyAsync(
            [new SaveConfig(ConfigType.UserSource, UserSourceConfig.Id, new UserSourceConfig([new("c", "SELECT NAME FROM T WHERE ID = :userId",
                new Dictionary<string, string> { ["NAME"] = "displayName" })]), 0)],
            "admin", Ct);

        var access = await _service.GetAsync("U1", Ct);

        Assert.Equal("佐藤 健", access.Profile.DisplayName);
        Assert.Empty(_directory.Asked);
    }

    [Fact]
    public async Task 表示名が見つからなければユーザーIDのまま()
    {
        var access = await _service.GetAsync("U1", Ct);

        Assert.Equal("U1", access.Profile.DisplayName);
        Assert.Equal(["U1"], _directory.Asked);
    }

    private sealed class FakeDirectory : IDirectoryDisplayNames
    {
        public Dictionary<string, string> Names { get; } = [];

        public List<string> Asked { get; } = [];

        public Task<string?> FindAsync(string userId, CancellationToken ct)
        {
            Asked.Add(userId);
            return Task.FromResult(Names.GetValueOrDefault(userId));
        }
    }
}
