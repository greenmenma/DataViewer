using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;

namespace DataViewer.Core.Tests;

/// <summary>利用許可と、メニュー・検索画面の権限の判定。</summary>
public sealed class AccessEvaluatorTests
{
    private static readonly Subject Me = new(SubjectType.User, "u1");
    private static readonly Subject Staff = new(SubjectType.Group, "staff");
    private static readonly Subject Temporary = new(SubjectType.Group, "temporary");
    private static readonly Subject Broken = new(SubjectType.Group, "broken");
    private static readonly Subject Others = new(SubjectType.Group, "others");

    private static readonly Resource Orders = new(ResourceType.Screen, "orders");
    private static readonly Resource AllScreens = new(ResourceType.Screen, Resource.All);
    private static readonly Resource Parent = new(ResourceType.Menu, "parent");
    private static readonly Resource Child = new(ResourceType.Menu, "child");

    /// <summary>「販売」のフォルダーに置いた検索画面。</summary>
    private static readonly Resource Placed = new(ResourceType.Screen, "placed");

    private static AccessRule Allow(Subject x) => new(x, Effect.Allow);

    private static AccessRule Deny(Subject x) => new(x, Effect.Deny);

    /// <summary>全社員と派遣社員に所属し、「障害中」は判定できない人。</summary>
    private static UserAccess Create(
        AccessRule[] rules, (Resource Resource, PermissionEntry[] Entries)[]? permissions = null, bool isBootstrap = false)
        => new(
            new UserProfile("U1", "佐藤", "", new Dictionary<string, string?>(), true),
            [
                new("staff", Membership.Member, ""), new("temporary", Membership.Member, ""),
                new("broken", Membership.Unknown, "停止中"), new("others", Membership.NotMember, ""),
            ],
            Snapshot(rules, permissions ?? []),
            isBootstrap);

    private static ConfigSnapshot Snapshot(AccessRule[] rules, (Resource Resource, PermissionEntry[] Entries)[] permissions)
    {
        var changes = new List<ConfigChange>
        {
            new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig(rules), 0),
            new SaveConfig(ConfigType.Menu, "parent", new MenuConfig(null, 0, "販売", "", "", "", "", MenuLinkType.Page, "/sales"), 0),
            new SaveConfig(ConfigType.Menu, "child", new MenuConfig("parent", 0, "受注", "", "", "", "", MenuLinkType.Page, "/sales/orders"), 0),
            new SaveConfig(ConfigType.Menu, "link", new MenuConfig("parent", 1, "一覧", "", "", "", "", MenuLinkType.Screen, "placed"), 0),
        };
        changes.AddRange(new[] { ("staff", "全社員"), ("temporary", "派遣社員"), ("broken", "障害中"), ("others", "他部署") }
            .Select(x => new SaveConfig(ConfigType.Group, x.Item1, new GroupConfig(x.Item2, "", []), 0)));
        changes.AddRange(permissions.Select(x =>
            new SaveConfig(ConfigType.Permissions, x.Resource.Key, new PermissionsConfig(x.Entries, true), 0)));
        return ConfigSnapshot.Empty.With(changes);
    }

    private static UserAccess WithPermissions(params (Resource, PermissionEntry[])[] permissions)
        => Create([Allow(Me)], permissions);

    private static PermissionEntry Entry(Subject subject, Effect effect, Right right = Right.View) => new(subject, right, effect);

    [Fact]
    public void 設定ファイルの管理者は拒否されていても利用できる()
    {
        var access = Create([Deny(Me)], isBootstrap: true);

        Assert.True(access.System.IsAllowed);
        Assert.True(access.Administrator.IsAllowed);
    }

    [Fact]
    public void 拒否は許可より優先する()
    {
        Assert.False(Create([Allow(Me), Deny(Temporary)]).System.IsAllowed);
        Assert.False(Create([Deny(Me), Allow(Staff)]).System.IsAllowed);
        Assert.True(Create([Allow(Staff), Deny(Others)]).System.IsAllowed);
    }

    [Fact]
    public void 拒否に使うグループが不明なら利用を拒否する()
        => Assert.False(Create([Allow(Me), Deny(Broken)]).System.IsAllowed);

    [Fact]
    public void 許可に使うグループが不明でもほかで許可されていれば利用できる()
    {
        Assert.True(Create([Allow(Broken), Allow(Staff)]).System.IsAllowed);
        Assert.False(Create([Allow(Broken)]).System.IsAllowed);
    }

    [Fact]
    public void 何も設定がなければ利用を拒否する()
    {
        var access = Create([]);

        Assert.False(access.System.IsAllowed);
        Assert.False(access.Administrator.IsAllowed);
    }

    [Fact]
    public void 詳細設計7_5の三つの例がそのとおりになる()
    {
        var staffOnAll = (AllScreens, new[] { Entry(Staff, Effect.Allow) });

        Assert.True(WithPermissions(staffOnAll).Can(Orders, Right.View).IsAllowed);
        Assert.False(WithPermissions(staffOnAll, (Orders, [Entry(Temporary, Effect.Deny)])).Can(Orders, Right.View).IsAllowed);
        Assert.True(WithPermissions(staffOnAll, (Orders, [Entry(Temporary, Effect.Deny), Entry(Me, Effect.Allow)]))
            .Can(Orders, Right.View).IsAllowed);
    }

    [Fact]
    public void 本人への設定はグループより優先する()
        => Assert.False(WithPermissions((Orders, [Entry(Me, Effect.Deny), Entry(Staff, Effect.Allow)])).Can(Orders, Right.View).IsAllowed);

    [Fact]
    public void 同じ段階で重なれば拒否する()
        => Assert.False(WithPermissions((Orders, [Entry(Staff, Effect.Allow), Entry(Temporary, Effect.Deny)])).Can(Orders, Right.View).IsAllowed);

    [Fact]
    public void 近い階層の設定が上の階層より優先する()
    {
        var access = WithPermissions((Parent, [Entry(Me, Effect.Deny)]), (Child, [Entry(Staff, Effect.Allow)]));

        Assert.False(access.Can(Parent, Right.View).IsAllowed);
        Assert.True(access.Can(Child, Right.View).IsAllowed);
    }

    [Fact]
    public void 未設定なら上をたどり最後は拒否する()
    {
        Assert.True(WithPermissions((Parent, [Entry(Staff, Effect.Allow)])).Can(Child, Right.View).IsAllowed);
        Assert.True(WithPermissions((Resource.Overall, [Entry(Staff, Effect.Allow)])).Can(Child, Right.View).IsAllowed);
        Assert.False(WithPermissions((Child, [Entry(Others, Effect.Allow)])).Can(Child, Right.View).IsAllowed);
    }

    [Fact]
    public void 検索画面は置いてあるフォルダーと全体の設定を引き継ぐ()
    {
        Assert.True(WithPermissions((Parent, [Entry(Staff, Effect.Allow)])).Can(Placed, Right.View).IsAllowed);
        Assert.True(WithPermissions((Parent, [Entry(Staff, Effect.Allow), Entry(Staff, Effect.Allow, Right.Export)])).Can(Placed, Right.Export).IsAllowed);
        // 近いほうが優先
        Assert.False(WithPermissions((Resource.Overall, [Entry(Staff, Effect.Allow)]), (Parent, [Entry(Staff, Effect.Deny)])).Can(Placed, Right.View).IsAllowed);
        Assert.True(WithPermissions((Parent, [Entry(Staff, Effect.Deny)]), (Placed, [Entry(Staff, Effect.Allow)])).Can(Placed, Right.View).IsAllowed);
        // メニューに置いていない検索画面は、全体だけを引き継ぐ
        Assert.False(WithPermissions((Parent, [Entry(Staff, Effect.Allow)])).Can(Orders, Right.View).IsAllowed);
    }

    [Fact]
    public void 引き継がない対象はそこの設定だけで決める()
    {
        UserAccess Stopped(params PermissionEntry[] entries) => new(
            WithPermissions().Profile, WithPermissions().Groups,
            Snapshot([Allow(Me)], [(Resource.Overall, [Entry(Staff, Effect.Allow)])]).With(
                [new SaveConfig(ConfigType.Permissions, Parent.Key, new PermissionsConfig(entries, Inherits: false), 0)]), false);

        Assert.False(Stopped().Can(Parent, Right.View).IsAllowed);
        // 下にも、止めたところまでしか引き継がない
        Assert.False(Stopped().Can(Placed, Right.View).IsAllowed);
        Assert.True(Stopped(Entry(Staff, Effect.Allow)).Can(Placed, Right.View).IsAllowed);
    }

    [Fact]
    public void 見られるものがあるフォルダーはたどり着けるように出す()
    {
        MenuNode Node(UserAccess access, string id) => access.CanSee(Tree.Find(id)!) ? Tree.Find(id)! : null!;

        var onlyScreen = WithPermissions((Placed, [Entry(Me, Effect.Allow)]));
        Assert.NotNull(Node(onlyScreen, "parent"));
        Assert.NotNull(Node(onlyScreen, "link"));
        Assert.Null(Node(onlyScreen, "child"));
        // 拒否したフォルダーは、下に許可があっても出さない
        Assert.Null(Node(WithPermissions((Parent, [Entry(Me, Effect.Deny)]), (Placed, [Entry(Me, Effect.Allow)])), "parent"));
        Assert.Null(Node(WithPermissions(), "parent"));
        // 「全体」の拒否は、個別に許可した画面までの道をふさがない
        var overall = (Resource.Overall, new[] { Entry(Me, Effect.Deny) });
        Assert.NotNull(Node(WithPermissions(overall, (Placed, [Entry(Me, Effect.Allow)])), "parent"));
        Assert.Null(Node(WithPermissions(overall), "parent"));
    }

    private static MenuTree Tree => new(Snapshot([], []));

    [Fact]
    public void 閲覧が拒否ならほかの権限も拒否する()
    {
        var edit = Entry(Me, Effect.Allow, Right.Edit);

        Assert.False(WithPermissions((Orders, [edit])).Can(Orders, Right.Edit).IsAllowed);
        Assert.True(WithPermissions((Orders, [edit, Entry(Staff, Effect.Allow)])).Can(Orders, Right.Edit).IsAllowed);
        Assert.False(WithPermissions((Orders, [Entry(Staff, Effect.Allow)])).Can(Orders, Right.Edit).IsAllowed);
    }

    [Fact]
    public void 拒否に使うグループが不明ならその階層で拒否する()
    {
        var staffOnAll = (AllScreens, new[] { Entry(Staff, Effect.Allow) });

        Assert.False(WithPermissions(staffOnAll, (Orders, [Entry(Broken, Effect.Deny)])).Can(Orders, Right.View).IsAllowed);
        // 許可に使うグループが不明なら、設定がないものとして上をたどる
        Assert.True(WithPermissions(staffOnAll, (Orders, [Entry(Broken, Effect.Allow)])).Can(Orders, Right.View).IsAllowed);
    }

    [Fact]
    public void 設定画面の利用を許可した人は管理者になる()
    {
        var admin = (new Resource(ResourceType.Admin, Resource.All), new[] { Entry(Staff, Effect.Allow) });

        Assert.True(WithPermissions(admin).Administrator.IsAllowed);
        // システムを利用できない人は、設定画面も使えない
        Assert.False(Create([Deny(Me)], [admin]).Administrator.IsAllowed);
    }

    [Fact]
    public void 理由にどの設定で決まったかが出る()
    {
        var access = WithPermissions((Parent, [Entry(Temporary, Effect.Deny)]));

        Assert.Equal("メニュー「販売」で、グループ「派遣社員」に拒否が設定されているため", access.Can(Child, Right.View).Reason);
        Assert.Equal("本人に許可が設定されているため", access.System.Reason);
        Assert.Contains("設定がない", access.Can(Orders, Right.View).Reason);
        Assert.Contains("障害中", Create([Allow(Me), Deny(Broken)]).System.Reason);
    }
}
