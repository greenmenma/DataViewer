using System.DirectoryServices;
using System.DirectoryServices.AccountManagement;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DataViewer.Server.Access;

/// <param name="Account">アカウント名（sAMAccountName）。</param>
/// <param name="Department">部署。画面では「所属名」と呼ぶ。</param>
public sealed record DirectoryUser(string Account, string? DisplayName, string? Department);

public enum DirectoryState
{
    /// <summary>調べる先がない（Windows 認証でない、Windows でない）。</summary>
    Unused,
    Found,
    Missing,

    /// <summary>つながらない、時間切れなど。いるかどうかは分からない。</summary>
    Failed,
}

/// <param name="Reason">失敗した理由。管理者だけに見せる。</param>
public sealed record DirectoryResult(DirectoryState State, DirectoryUser? User = null, string? Reason = null);

/// <summary>Active Directory から、表示名と所属名を調べる。</summary>
public interface IDirectoryUsers
{
    Task<DirectoryResult> FindAsync(string userId, CancellationToken ct);

    /// <summary>全員。一覧の値を表示名に置き換えるために使う。</summary>
    Task<IReadOnlyList<DirectoryUser>> ListAsync(CancellationToken ct);
}

/// <summary>調べる先がない。</summary>
public sealed class NoDirectoryUsers : IDirectoryUsers
{
    public Task<DirectoryResult> FindAsync(string userId, CancellationToken ct)
        => Task.FromResult(new DirectoryResult(DirectoryState.Unused));

    public Task<IReadOnlyList<DirectoryUser>> ListAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<DirectoryUser>>([]);
}

/// <summary>
/// 調べた結果を覚えておき、調べる先の不調で権限の判定を止めない。
/// 失敗・時間切れ・取り消しのどれでも例外を出さずに Failed を返す。
/// </summary>
public sealed partial class CachedDirectoryUsers(
    IDirectoryUsers inner, TimeProvider time, ILogger<CachedDirectoryUsers> logger) : IDirectoryUsers, IDisposable
{
    private const int MaxEntries = 10_000;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan FoundLifetime = TimeSpan.FromHours(1);

    // 見つからない・失敗したときも、すぐ調べ直して毎回待たせないようにする
    private static readonly TimeSpan MissingLifetime = TimeSpan.FromMinutes(5);

    private readonly Dictionary<string, (DirectoryResult Result, DateTimeOffset Until)> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _lock = new();

    // ドメイン コントローラーにつながらないとき、待っている検索でスレッドを使い切らないようにする
    private readonly SemaphoreSlim _running = new(2);

    public async Task<DirectoryResult> FindAsync(string userId, CancellationToken ct)
    {
        lock (_lock)
        {
            if (_entries.TryGetValue(userId, out var entry) && time.GetUtcNow() < entry.Until)
            {
                return entry.Result;
            }
        }

        DirectoryResult result;
        try
        {
            result = await FindLimitedAsync(userId, ct);
        }
        catch (Exception e)
        {
            var reason = e is OperationCanceledException ? "時間内に応答がありませんでした。" : e.Message;
            result = new DirectoryResult(DirectoryState.Failed, Reason: reason);
            // 呼んだ側の取り消しのときは覚えない（次の要求で調べ直す）
            if (ct.IsCancellationRequested)
            {
                return result;
            }

            LogFailed(logger, userId, e.GetType().Name, e.Message);
        }

        lock (_lock)
        {
            if (_entries.Count >= MaxEntries)
            {
                _entries.Clear();
            }

            _entries[userId] = (result, time.GetUtcNow() + (result.State == DirectoryState.Found ? FoundLifetime : MissingLifetime));
        }

        return result;
    }

    /// <summary>覚えておくのは、使う側（<see cref="ColumnDisplays"/>）で行う。</summary>
    public Task<IReadOnlyList<DirectoryUser>> ListAsync(CancellationToken ct) => inner.ListAsync(ct);

    private async Task<DirectoryResult> FindLimitedAsync(string userId, CancellationToken ct)
    {
        using var timeout = new CancellationTokenSource(Limit, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, ct);
        await _running.WaitAsync(linked.Token);
        try
        {
            return await inner.FindAsync(userId, linked.Token).WaitAsync(linked.Token);
        }
        finally
        {
            _running.Release();
        }
    }

    public void Dispose() => _running.Dispose();

    [LoggerMessage(LogLevel.Warning, "Active Directory の表示名と所属名を調べられませんでした {UserId} {Type} {Message}")]
    private static partial void LogFailed(ILogger logger, string userId, string type, string message);
}

/// <summary>
/// Windows 認証のとき、Active Directory のアカウント名（sAMAccountName）で表示名と部署を調べる。
/// ドメインにつながらないときと、ドメインにいないアカウントのときは、この PC のアカウントで調べる。
/// 時間切れや同時の数の制限は <see cref="CachedDirectoryUsers"/> が受け持つ。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class ActiveDirectoryUsers(TimeProvider time, ILogger<ActiveDirectoryUsers> logger) : IDirectoryUsers
{
    private static readonly TimeSpan DomainRetry = TimeSpan.FromMinutes(10);

    private DateTimeOffset _domainFailedUntil = DateTimeOffset.MinValue;

    private volatile string _domainFailure = "";

    public Task<DirectoryResult> FindAsync(string userId, CancellationToken ct)
        // ドメインの検索は待ち合わせの取り消しができないため、別のスレッドで動かす
        => Task.Run(() => Find(userId), CancellationToken.None);

    public Task<IReadOnlyList<DirectoryUser>> ListAsync(CancellationToken ct) => Task.Run(List, CancellationToken.None);

    private DirectoryResult Find(string userId)
    {
        // ドメイン付きで来ても（変換の決まりでドメインを残した場合）、アカウント名だけで探す
        var account = userId.Split('\\')[^1];
        var isDomainSearched = false;
        if (time.GetUtcNow() >= _domainFailedUntil)
        {
            try
            {
                if (FindIn(ContextType.Domain, account) is { } user)
                {
                    return new(DirectoryState.Found, user);
                }

                isDomainSearched = true;
            }
            catch (Exception e) when (e is PrincipalException or COMException or UnauthorizedAccessException
                or System.DirectoryServices.ActiveDirectory.ActiveDirectoryObjectNotFoundException)
            {
                // ドメインに参加していない、またはドメイン コントローラーにつながらない。しばらくはドメインを飛ばす
                _domainFailure = e.Message;
                _domainFailedUntil = time.GetUtcNow() + DomainRetry;
                LogDomainUnavailable(logger, e.Message);
            }
        }

        if (FindIn(ContextType.Machine, account) is { } local)
        {
            return new(DirectoryState.Found, local);
        }

        // ドメインを調べていないのに「いない」とすると、所属名で決める拒否が外れてしまう
        return isDomainSearched
            ? new(DirectoryState.Missing)
            : new(DirectoryState.Failed, Reason: $"ドメインにつながりません。{_domainFailure}");
    }

    private static DirectoryUser? FindIn(ContextType type, string account)
    {
        using var context = new PrincipalContext(type);
        using var user = UserPrincipal.FindByIdentity(context, IdentityType.SamAccountName, account);
        if (user is null)
        {
            return null;
        }

        // 部署は UserPrincipal の項目にないため、元のオブジェクトから読む。PC のアカウントには部署がない
        var department = type == ContextType.Domain && user.GetUnderlyingObject() is DirectoryEntry entry
            ? entry.Properties["department"].Value as string
            : null;
        return new DirectoryUser(account, FirstOf(user.DisplayName, user.Name), FirstOf(department));
    }

    private static IReadOnlyList<DirectoryUser> List()
    {
        using var root = new DirectoryEntry();
        // PageSize を決めないと、サーバーの上限（ふつう 1,000 人）で打ち切られる
        using var searcher = new DirectorySearcher(
            root, "(&(objectCategory=person)(objectClass=user))", ["sAMAccountName", "displayName", "name", "department"])
        {
            PageSize = 1_000,
        };
        using var found = searcher.FindAll();
        var users = new List<DirectoryUser>();
        foreach (SearchResult item in found)
        {
            string? Read(string name) => item.Properties[name] is { Count: > 0 } values ? values[0] as string : null;
            if (Read("sAMAccountName") is { } account)
            {
                users.Add(new DirectoryUser(account, FirstOf(Read("displayName"), Read("name")), FirstOf(Read("department"))));
            }
        }

        return users;
    }

    private static string? FirstOf(params string?[] values) => values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();

    [LoggerMessage(LogLevel.Information, "ドメインにつながらないため、この PC のアカウントで表示名を調べます {Message}")]
    private static partial void LogDomainUnavailable(ILogger logger, string message);
}
