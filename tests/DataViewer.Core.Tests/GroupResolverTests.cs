using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;

namespace DataViewer.Core.Tests;

public sealed class GroupResolverTests
{
    private static readonly GroupRule Broken = new SqlPerUserRule("c", "SELECT 1 FROM BROKEN WHERE ID = :userId");
    private static readonly GroupRule Listed = new UserListRule(["u1"]);
    private static readonly GroupRule NotListed = new UserListRule(["U2"]);

    private readonly FakeExternalDatabase _database = new()
    {
        OnQuery = (sql, p, _) => sql switch
        {
            _ when sql.Contains("BROKEN") => throw new ExternalDatabaseException("停止中"),
            _ when sql.Contains("USER_LIST") => Task.FromResult(FakeExternalDatabase.Rows(["ID"], ["U9"], ["u1  "])),
            _ when sql.Contains("MANAGERS") && Equals(p["userId"], "U1") => Task.FromResult(FakeExternalDatabase.Rows(["X"], [1])),
            _ => Task.FromResult(new QueryResult(["X"], [])),
        },
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GroupConfig Group(params GroupRule[] rules) => new("名前", "", rules);

    private async Task<Dictionary<string, Membership>> ResolveAsync(
        Dictionary<string, GroupConfig> groups, bool isComplete = true)
    {
        var profile = new UserProfile("U1", "佐藤", "営業部",
            new Dictionary<string, string?> { ["userId"] = "U1", ["department"] = "営業部" }, isComplete);
        var result = await new GroupResolver(_database, new DateOnly(2026, 12, 22)).ResolveAsync(profile, groups, Ct);
        return result.ToDictionary(x => x.GroupId, x => x.State);
    }

    private async Task<Membership> ResolveAsync(params GroupRule[] rules)
        => (await ResolveAsync(new Dictionary<string, GroupConfig> { ["g"] = Group(rules) }))["g"];

    [Fact]
    public async Task 五つの方法それぞれで所属になる()
    {
        var result = await ResolveAsync(new Dictionary<string, GroupConfig>
        {
            ["perUser"] = Group(new SqlPerUserRule("c", "SELECT 1 FROM MANAGERS WHERE ID = :userId")),
            ["list"] = Group(new SqlListRule("c", "SELECT ID FROM USER_LIST")),
            ["attribute"] = Group(new AttributeRule(new FilterCondition("department", FilterOperator.StartsWith, ["営業"]))),
            ["user"] = Group(new UserListRule(["U1"])),
            ["nested"] = Group(new NestedGroupRule(["user"])),
            ["none"] = Group(new SqlPerUserRule("c", "SELECT 1 FROM NOBODY WHERE ID = :userId"), new SqlListRule("c", "SELECT ID FROM EMPTY"),
                new AttributeRule(new FilterCondition("department", FilterOperator.Eq, ["総務部"])), NotListed, new NestedGroupRule([])),
        });

        Assert.Equal(["attribute", "list", "nested", "perUser", "user"],
            result.Where(x => x.Value == Membership.Member).Select(x => x.Key).Order(StringComparer.Ordinal));
        Assert.Equal(Membership.NotMember, result["none"]);
    }

    [Fact]
    public async Task どれか一つに当てはまれば所属になる()
        => Assert.Equal(Membership.Member, await ResolveAsync(NotListed, Listed));

    [Fact]
    public async Task ユーザーIDの大文字小文字を区別しない()
        => Assert.Equal(Membership.Member, await ResolveAsync(new UserListRule(["  u1 "])));

    [Fact]
    public async Task 規則がなければ所属にならない()
        => Assert.Equal(Membership.NotMember, await ResolveAsync());

    [Fact]
    public async Task 空の条件では所属にならない()
        => Assert.Equal(Membership.NotMember, await ResolveAsync(new AttributeRule(new FilterGroup(FilterOp.And, []))));

    [Fact]
    public async Task 入れ子のグループをたどる()
    {
        var result = await ResolveAsync(new Dictionary<string, GroupConfig>
        {
            ["a"] = Group(new NestedGroupRule(["b"])),
            ["b"] = Group(new NestedGroupRule(["c"])),
            ["c"] = Group(Listed),
        });

        Assert.All(result.Values, x => Assert.Equal(Membership.Member, x));
    }

    [Fact]
    public async Task 問い合わせに失敗すると不明になる()
        => Assert.Equal(Membership.Unknown, await ResolveAsync(NotListed, Broken));

    [Fact]
    public async Task 失敗してもほかの規則で所属なら所属になる()
        => Assert.Equal(Membership.Member, await ResolveAsync(Broken, Listed));

    [Fact]
    public async Task 不明なグループを含む入れ子は不明になる()
    {
        var result = await ResolveAsync(new Dictionary<string, GroupConfig>
        {
            ["a"] = Group(new NestedGroupRule(["b"])),
            ["b"] = Group(Broken),
        });

        Assert.Equal(Membership.Unknown, result["a"]);
    }

    [Fact]
    public async Task 属性を取得できなければ条件は不明になる()
    {
        var group = Group(new AttributeRule(new FilterCondition("department", FilterOperator.Ne, ["営業部"])));

        var result = await ResolveAsync(new Dictionary<string, GroupConfig> { ["g"] = group }, isComplete: false);

        Assert.Equal(Membership.Unknown, result["g"]);
    }

    [Fact]
    public async Task ユーザー情報がなければ所属名を使うSQLは不明になる()
    {
        var group = Group(new SqlPerUserRule("c", "SELECT 1 FROM MANAGERS WHERE D = :department AND I = :userId"));

        var result = await ResolveAsync(new Dictionary<string, GroupConfig> { ["g"] = group }, isComplete: false);

        Assert.Equal(Membership.Unknown, result["g"]);
        Assert.Empty(_database.Queries);
    }

    [Fact]
    public async Task 検査に通らない保存済みのSQLは不明になる()
        => Assert.Equal(Membership.Unknown, await ResolveAsync(new SqlListRule("c", "SELECT 1 SHUTDOWN")));

    [Fact]
    public async Task 循環していても止まらない()
    {
        var result = await ResolveAsync(new Dictionary<string, GroupConfig>
        {
            ["a"] = Group(new NestedGroupRule(["b"])),
            ["b"] = Group(new NestedGroupRule(["a"])),
        });

        Assert.All(result.Values, x => Assert.NotEqual(Membership.Member, x));
    }

    private static List<ConfigError> Validate(params (string Id, GroupConfig Group)[] groups)
        => [.. new GroupValidator().Validate(ConfigSnapshot.Empty.With(
            groups.Select(x => new SaveConfig(ConfigType.Group, x.Id, x.Group, 0))))];

    [Fact]
    public void グループの循環は検査で見つかる()
    {
        var errors = Validate(
            ("a", new("A", "", [new NestedGroupRule(["b"])])),
            ("b", new("B", "", [new NestedGroupRule(["c"])])),
            ("c", new("C", "", [new NestedGroupRule(["a"])])));

        Assert.Contains("循環", Assert.Single(errors).Message);
    }

    [Fact]
    public void ないグループと接続と同じ名前は検査で見つかる()
    {
        Assert.Single(Validate(("a", new("A", "", [new NestedGroupRule(["ない"])]))));
        Assert.Single(Validate(("a", new("A", "", [new SqlListRule("ない", "SELECT ID FROM T")]))));
        Assert.Single(Validate(("a", new("A", "", [])), ("b", new("a", "", []))));
    }

    [Fact]
    public void 規則の入力を検査する()
    {
        static string[] Fields(params GroupRule[] rules)
            => [.. GroupValidator.ValidateInput(new GroupConfig("A", "", rules), ["department"], ConfigSnapshot.Empty).Select(x => x.Field)];

        Assert.Empty(Fields(new SqlPerUserRule("c", "SELECT 1 FROM T WHERE D = :department"), Listed));
        // パラメーターがないと、1 行でもあれば全員が所属になる
        Assert.Equal(["rules[0].sql"], Fields(new SqlPerUserRule("c", "SELECT 1 FROM T")));
        // 今日の日付だけでは、誰でも同じ結果になる
        Assert.Equal(["rules[0].sql"], Fields(new SqlPerUserRule("c", "SELECT 1 FROM T WHERE D = :today")));
        Assert.Equal(["rules[1].sql"], Fields(Listed, new SqlListRule("c", "DELETE FROM T")));
        Assert.Equal(["rules[0].sql"], Fields(new SqlListRule("c", "SELECT :other")));
        Assert.Equal(["rules[0].condition"], Fields(new AttributeRule(new FilterGroup(FilterOp.And, []))));
        Assert.Equal(["rules[0].userIds"], Fields(new UserListRule([" "])));
        Assert.Equal(["rules[0].groupIds"], Fields(new NestedGroupRule([])));
    }
}
