using DataViewer.Core.Configuration;

namespace DataViewer.Core.Access;

/// <summary>
/// 管理者が 1 人もいないときに、最初に開いた人が管理者になる。
/// 導入した直後に、サーバーの設定ファイルを書かなくても設定を始められるようにする。
/// </summary>
public static class FirstAdministrator
{
    private static readonly string AdminKey = new Resource(ResourceType.Admin, Resource.All).Key;

    /// <summary>
    /// 管理者になれる状態か。設定ファイルに管理者がいる、または設定画面の利用を
    /// だれか（本人またはグループ）に許可していれば、なれない。
    /// </summary>
    public static bool IsOpen(ConfigSnapshot snapshot, bool hasBootstrapAdministrators)
        => !hasBootstrapAdministrators
            && !(snapshot.Find<PermissionsConfig>(ConfigType.Permissions, AdminKey)?.Value.Entries ?? [])
                .Any(x => x.Effect == Effect.Allow);

    /// <summary>
    /// 本人にシステムの利用と設定画面の利用を許可する変更。既にある設定は残す。
    /// 版を確かめて保存するため、同時に 2 人がなろうとしても 1 人だけが保存できる。
    /// </summary>
    public static IReadOnlyList<ConfigChange> Claim(ConfigSnapshot snapshot, string userId)
    {
        var me = new Subject(SubjectType.User, userId);
        var rules = snapshot.Find<AccessRulesConfig>(ConfigType.AccessRules, AccessRulesConfig.Id);
        var permissions = snapshot.Find<PermissionsConfig>(ConfigType.Permissions, AdminKey);
        return
        [
            new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id,
                new AccessRulesConfig([.. rules?.Value.Rules ?? [], new AccessRule(me, Effect.Allow)]),
                rules?.Version ?? 0),
            new SaveConfig(ConfigType.Permissions, AdminKey,
                new PermissionsConfig([.. permissions?.Value.Entries ?? [], new PermissionEntry(me, Right.View, Effect.Allow)], Inherits: true),
                permissions?.Version ?? 0),
        ];
    }
}
