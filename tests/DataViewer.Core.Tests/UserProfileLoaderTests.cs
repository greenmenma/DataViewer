using DataViewer.Core.Access;
using DataViewer.Core.Queries;

namespace DataViewer.Core.Tests;

public sealed class UserProfileLoaderTests
{
    private readonly FakeExternalDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static UserSourceItem Source(string table, params (string Column, string Attribute)[] mapping)
        => new("c", $"SELECT * FROM {table} WHERE ID = :userId", mapping.ToDictionary(x => x.Column, x => x.Attribute));

    private Task<UserProfile> LoadAsync(params UserSourceItem[] items)
        => new UserProfileLoader(_database, new DateOnly(2026, 12, 22)).LoadAsync("U1", new UserSourceConfig(items), Ct);

    [Fact]
    public async Task 上の取得元の値を優先する()
    {
        _database.OnQuery = (sql, _, _) => Task.FromResult(sql.Contains("FIRST")
            ? FakeExternalDatabase.Rows(["NAME", "DEPT"], ["佐藤 健", null])
            : FakeExternalDatabase.Rows(["NAME", "DEPT"], ["別名", "営業部"]));

        var profile = await LoadAsync(
            Source("FIRST", ("name", "displayName"), ("dept", "department")),
            Source("SECOND", ("NAME", "displayName"), ("DEPT", "department")));

        Assert.Equal(("U1", "佐藤 健", "営業部", true),
            (profile.UserId, profile.DisplayName, profile.Department, profile.IsComplete));
    }

    [Fact]
    public async Task 見つからなければユーザーIDを表示名にする()
    {
        _database.OnQuery = (_, _, _) => Task.FromResult(FakeExternalDatabase.Rows(["NAME"]));

        var profile = await LoadAsync(Source("T", ("NAME", "displayName")));

        Assert.Equal(("U1", "", true), (profile.DisplayName, profile.Department, profile.IsComplete));
    }

    [Fact]
    public async Task 独自の属性と固定長の列を読める()
    {
        _database.OnQuery = (_, _, _) => Task.FromResult(FakeExternalDatabase.Rows(["RANK", "NO"], ["M1   ", 12m]));

        var profile = await LoadAsync(Source("T", ("RANK", "役職"), ("NO", "番号")));

        Assert.Equal(("M1", "12"), (profile.Attributes["役職"], profile.Attributes["番号"]));
        Assert.Equal("U1", profile.Attributes["userId"]);
    }

    [Fact]
    public async Task 取得に失敗しても残りの取得元を使う()
    {
        _database.OnQuery = (sql, _, _) => sql.Contains("BROKEN")
            ? throw new ExternalDatabaseException("停止中")
            : Task.FromResult(FakeExternalDatabase.Rows(["NAME"], ["佐藤 健"]));

        var profile = await LoadAsync(Source("BROKEN", ("NAME", "displayName")), Source("T", ("NAME", "displayName")));

        Assert.Equal(("佐藤 健", false), (profile.DisplayName, profile.IsComplete));
    }
}
