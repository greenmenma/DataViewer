using DataViewer.Core.Access;
using DataViewer.Core.Configuration;

namespace DataViewer.Core.Tests;

/// <summary>管理者がいないときに、最初に開いた人が管理者になる。</summary>
public sealed class FirstAdministratorTests
{
    private static readonly string AdminKey = new Resource(ResourceType.Admin, Resource.All).Key;

    private static ConfigSnapshot WithAdmin(params PermissionEntry[] entries)
        => ConfigSnapshot.Empty.With([new SaveConfig(ConfigType.Permissions, AdminKey, new PermissionsConfig(entries), 0)]);

    private static UserAccess AccessOf(string userId, ConfigSnapshot snapshot)
        => new(new UserProfile(userId, "", "", new Dictionary<string, string?>(), true), [], snapshot, isBootstrap: false);

    [Fact]
    public void 設定が空なら管理者になれる()
        => Assert.True(FirstAdministrator.IsOpen(ConfigSnapshot.Empty, hasBootstrapAdministrators: false));

    [Fact]
    public void 設定ファイルに管理者がいればなれない()
        => Assert.False(FirstAdministrator.IsOpen(ConfigSnapshot.Empty, hasBootstrapAdministrators: true));

    [Fact]
    public void 設定画面の利用をグループに許可していればなれない()
        => Assert.False(FirstAdministrator.IsOpen(
            WithAdmin(new PermissionEntry(new Subject(SubjectType.Group, "G1"), Right.View, Effect.Allow)), false));

    [Fact]
    public void 拒否だけならなれる()
        => Assert.True(FirstAdministrator.IsOpen(
            WithAdmin(new PermissionEntry(new Subject(SubjectType.User, "U2"), Right.View, Effect.Deny)), false));

    [Fact]
    public void なると本人がシステムと設定画面を許可される()
    {
        var after = ConfigSnapshot.Empty.With(FirstAdministrator.Claim(ConfigSnapshot.Empty, "U1"));

        var access = AccessOf("U1", after);

        Assert.True(access.System.IsAllowed);
        Assert.True(access.Administrator.IsAllowed);
        Assert.False(FirstAdministrator.IsOpen(after, false));
        Assert.False(AccessOf("U2", after).Administrator.IsAllowed);
    }

    [Fact]
    public void 既にある利用許可と権限を残す()
    {
        var other = new Subject(SubjectType.User, "U2");
        var before = ConfigSnapshot.Empty.With(
        [
            new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig([new(other, Effect.Allow)]), 0),
            new SaveConfig(ConfigType.Permissions, AdminKey,
                new PermissionsConfig([new(other, Right.View, Effect.Deny)]), 0),
        ]);

        var changes = FirstAdministrator.Claim(before, "U1");

        Assert.All(changes, x => Assert.Equal(1, x.ExpectedVersion));
        var after = before.With(changes);
        Assert.Contains(after.Find<AccessRulesConfig>(ConfigType.AccessRules, AccessRulesConfig.Id)!.Value.Rules,
            x => x.Subject == other);
        Assert.Contains(after.Find<PermissionsConfig>(ConfigType.Permissions, AdminKey)!.Value.Entries,
            x => x.Subject == other && x.Effect == Effect.Deny);
        Assert.True(AccessOf("U1", after).Administrator.IsAllowed);
    }
}
