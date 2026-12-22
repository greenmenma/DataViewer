using DataViewer.Core.Access;
using DataViewer.Core.Identity;

namespace DataViewer.Server.Access;

/// <summary>
/// サーバーの設定 Access:BootstrapAdministrators に書いた人だけを、管理者として許可する。
/// グループによる許可は段階 2 で追加する。
/// </summary>
public sealed class BootstrapAdminAccessEvaluator : IAccessEvaluator
{
    private readonly HashSet<string> _administrators;

    public BootstrapAdminAccessEvaluator(IConfiguration configuration, AuthenticationSettings authentication)
    {
        // ログイン名と同じ規則で変換し、ドメイン付きで書かれていても一致させる
        _administrators = (configuration.GetSection("Access:BootstrapAdministrators").Get<string[]>() ?? [])
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => UserIdNormalizer.Normalize(x, authentication.UserIdRule))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public ValueTask<AccessDecision> EvaluateAsync(string userId, CancellationToken ct)
    {
        var isAdministrator = _administrators.Contains(userId);
        return new(new AccessDecision(isAdministrator, isAdministrator));
    }
}
