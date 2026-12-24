using DataViewer.Core.Identity;

namespace DataViewer.Server.Access;

/// <summary>
/// サーバーの設定 Access:BootstrapAdministrators に書いた管理者。
/// 外部 DB の障害や、利用許可の誤設定のときも設定画面に入れる。
/// </summary>
public sealed class BootstrapAdministrators(IEnumerable<string> userIds, UserIdRule rule)
{
    // ログイン名と同じ規則で変換し、ドメイン付きで書かれていても一致させる
    private readonly HashSet<string> _userIds = userIds
        .Where(x => !string.IsNullOrWhiteSpace(x))
        .Select(x => UserIdNormalizer.Normalize(x, rule))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public bool Contains(string userId) => _userIds.Contains(userId);

    /// <summary>設定ファイルに管理者を 1 人も書いていない。</summary>
    public bool IsEmpty => _userIds.Count == 0;

    public static BootstrapAdministrators Create(IServiceProvider services)
        => new(
            services.GetRequiredService<IConfiguration>().GetSection("Access:BootstrapAdministrators").Get<string[]>() ?? [],
            services.GetRequiredService<AuthenticationSettings>().UserIdRule);
}
