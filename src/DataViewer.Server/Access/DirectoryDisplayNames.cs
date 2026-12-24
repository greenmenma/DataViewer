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
/// 調べた表示名を覚えておき、調べる先の不調で権限の判定を止めない。
/// 表示名は無くても困らない情報なので、失敗・時間切れ・取り消しのどれでも例外を出さずに null を返す。
/// </summary>
public sealed partial class CachedDirectoryDisplayNames(
    IDirectoryDisplayNames inner, TimeProvider time, ILogger<CachedDirectoryDisplayNames> logger) : IDirectoryDisplayNames, IDisposable
{
    private const int MaxEntries = 10_000;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan FoundLifetime = TimeSpan.FromHours(1);

    // 見つからない・失敗したときも、すぐ調べ直して毎回待たせないようにする
    private static readonly TimeSpan MissingLifetime = TimeSpan.FromMinutes(5);

    private readonly Dictionary<string, (string? Name, DateTimeOffset Until)> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _lock = new();

    // ドメイン コントローラーにつながらないとき、待っている検索でスレッドを使い切らないようにする
    private readonly SemaphoreSlim _running = new(2);

    public async Task<string?> FindAsync(string userId, CancellationToken ct)
    {
        lock (_lock)
        {
            if (_entries.TryGetValue(userId, out var entry) && time.GetUtcNow() < entry.Until)
            {
                return entry.Name;
            }
        }

        string? name;
        try
        {
            name = await FindLimitedAsync(userId, ct);
        }
        catch (Exception e)
        {
            // 呼んだ側の取り消しのときは覚えない（次の要求で調べ直す）
            if (ct.IsCancellationRequested)
            {
                return null;
            }

            LogFailed(logger, userId, e.GetType().Name, e.Message);
            name = null;
        }

        lock (_lock)
        {
            if (_entries.Count >= MaxEntries)
            {
                _entries.Clear();
            }

            _entries[userId] = (name, time.GetUtcNow() + (name is null ? MissingLifetime : FoundLifetime));
        }

        return name;
    }

    private async Task<string?> FindLimitedAsync(string userId, CancellationToken ct)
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

    [LoggerMessage(LogLevel.Warning, "Windows の表示名を調べられませんでした {UserId} {Type} {Message}")]
    private static partial void LogFailed(ILogger logger, string userId, string type, string message);
}

/// <summary>
/// Windows 認証のとき、Active Directory のアカウント名（sAMAccountName）で表示名を調べる。
/// ドメインに参加していない PC（ドメインにつながらない）ときだけ、その PC のアカウントで調べる。
/// 時間切れや同時の数の制限は <see cref="CachedDirectoryDisplayNames"/> が受け持つ。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class ActiveDirectoryDisplayNames(TimeProvider time, ILogger<ActiveDirectoryDisplayNames> logger)
    : IDirectoryDisplayNames
{
    private static readonly TimeSpan DomainRetry = TimeSpan.FromMinutes(10);

    private DateTimeOffset _domainFailedUntil = DateTimeOffset.MinValue;

    public Task<string?> FindAsync(string userId, CancellationToken ct)
        // ドメインの検索は待ち合わせの取り消しができないため、別のスレッドで動かす
        => Task.Run(() => Find(userId), CancellationToken.None);

    private string? Find(string userId)
    {
        // ドメイン付きで来ても（変換の決まりでドメインを残した場合）、アカウント名だけで探す
        var account = userId.Split('\\')[^1];
        if (time.GetUtcNow() >= _domainFailedUntil)
        {
            try
            {
                return FindIn(ContextType.Domain, account);
            }
            catch (Exception e) when (e is PrincipalServerDownException or PrincipalOperationException
                or System.DirectoryServices.ActiveDirectory.ActiveDirectoryObjectNotFoundException)
            {
                // ドメインに参加していない、またはドメイン コントローラーにつながらない。しばらくはドメインを飛ばす
                _domainFailedUntil = time.GetUtcNow() + DomainRetry;
                LogDomainUnavailable(logger, e.Message);
            }
        }

        return FindIn(ContextType.Machine, account);
    }

    private static string? FindIn(ContextType type, string account)
    {
        using var context = new PrincipalContext(type);
        using var user = UserPrincipal.FindByIdentity(context, IdentityType.SamAccountName, account);
        return string.IsNullOrWhiteSpace(user?.DisplayName) ? null : user.DisplayName;
    }

    [LoggerMessage(LogLevel.Information, "ドメインにつながらないため、この PC のアカウントで表示名を調べます {Message}")]
    private static partial void LogDomainUnavailable(ILogger logger, string message);
}
