using System.DirectoryServices.AccountManagement;
using System.Runtime.Versioning;

namespace DataViewer.Server.Access;

/// <summary>ログインした人の表示名を、ユーザー情報の設定とは別に調べる。</summary>
public interface IDirectoryDisplayNames
{
    /// <returns>見つからなければ null。</returns>
    Task<string?> FindAsync(string userId, CancellationToken ct);
}

/// <summary>調べる先がない（Windows 認証でない、Windows でない）。</summary>
public sealed class NoDirectoryDisplayNames : IDirectoryDisplayNames
{
    public Task<string?> FindAsync(string userId, CancellationToken ct) => Task.FromResult<string?>(null);
}

/// <summary>
/// Windows 認証のとき、Active Directory（ドメインに参加していなければ、その PC のアカウント）の表示名を調べる。
/// ドメイン コントローラーにつながらないときも、画面が止まらないよう短い時間で諦める。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class ActiveDirectoryDisplayNames(ILogger<ActiveDirectoryDisplayNames> logger) : IDirectoryDisplayNames
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    public async Task<string?> FindAsync(string userId, CancellationToken ct)
    {
        try
        {
            return await Task.Run(() => Find(userId), CancellationToken.None).WaitAsync(Limit, ct);
        }
        catch (TimeoutException)
        {
            LogTimeout(logger, userId);
            return null;
        }
    }

    private string? Find(string userId)
    {
        foreach (var type in new[] { ContextType.Domain, ContextType.Machine })
        {
            try
            {
                using var context = new PrincipalContext(type);
                using var user = UserPrincipal.FindByIdentity(context, userId);
                if (!string.IsNullOrWhiteSpace(user?.DisplayName))
                {
                    return user.DisplayName;
                }
            }
            catch (Exception e) when (e is PrincipalException or System.DirectoryServices.DirectoryServicesCOMException
                or InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                // ドメインに参加していない PC では Domain が失敗するので、その PC のアカウントで探し直す
                LogFailed(logger, type, userId, e.Message);
            }
        }

        return null;
    }

    [LoggerMessage(LogLevel.Warning, "Windows の表示名を時間内に調べられませんでした {UserId}")]
    private static partial void LogTimeout(ILogger logger, string userId);

    [LoggerMessage(LogLevel.Debug, "Windows の表示名を調べられませんでした（{Type}） {UserId} {Message}")]
    private static partial void LogFailed(ILogger logger, ContextType type, string userId, string message);
}
