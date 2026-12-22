using DataViewer.Core.Identity;

namespace DataViewer.Server.Authentication;

public interface ICurrentUser
{
    /// <summary>変換後のユーザー ID。</summary>
    /// <exception cref="InvalidOperationException">ログインしていない。</exception>
    string UserId { get; }
}

public sealed class CurrentUser(IHttpContextAccessor accessor, AuthenticationSettings settings) : ICurrentUser
{
    public string UserId
    {
        get
        {
            var user = accessor.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated != true)
            {
                throw new InvalidOperationException("ログインしていません。");
            }

            var raw = settings is { Mode: AuthenticationMode.EntraId, EntraId: { } entraId }
                ? user.FindFirst(entraId.UserIdClaim)?.Value
                : user.Identity.Name;
            return UserIdNormalizer.Normalize(raw ?? "", settings.UserIdRule);
        }
    }
}
