using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;
using DataViewer.Core.Settings;

namespace DataViewer.Server.Access;

public interface IUserAccessService
{
    /// <summary>判定結果を返す。同じ人の結果はしばらく保持する。</summary>
    Task<UserAccess> GetAsync(string userId, CancellationToken ct);

    /// <summary>指定した設定で判定する。結果は保持しない。</summary>
    Task<UserAccess> EvaluateFreshAsync(string userId, ConfigSnapshot snapshot, CancellationToken ct);

    /// <summary>保持している結果を破棄する。</summary>
    void Clear();
}

public sealed class UserAccessService(
    IConfigStore store, IExternalDatabase database, BootstrapAdministrators administrators, TimeProvider time,
    IDirectoryUsers? directory = null)
    : IUserAccessService
{
    private const int MaxEntries = 10_000;

    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    // 問い合わせに失敗した結果は、復旧後すぐに戻るよう短くする
    private static readonly TimeSpan IncompleteLifetime = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan AdministratorWait = TimeSpan.FromSeconds(1);

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _lock = new();

    public async Task<UserAccess> GetAsync(string userId, CancellationToken ct)
    {
        // 判定には十秒の時間切れがあるため、ブラウザーが要求を打ち切っても結果を待ってから終える。
        // 打ち切りで例外にすると、VS のデバッグではそのたびに止まってしまう
        var snapshot = await store.GetSnapshotAsync(CancellationToken.None);
        var entry = GetEntry(userId, snapshot);
        if (!administrators.Contains(userId) || entry.Work.IsCompleted)
        {
            return await entry.Work;
        }

        // 設定ファイルの管理者は、外部 DB の応答を待たずに設定画面を開けるようにする
        var wait = entry.StartedAt + AdministratorWait - time.GetUtcNow();
        try
        {
            return await entry.Work.WaitAsync(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, time);
        }
        catch (TimeoutException)
        {
            var groups = snapshot.All<GroupConfig>(ConfigType.Group).Keys
                .Select(x => new GroupMembership(x, Membership.Unknown, "問い合わせ中"));
            var profile = UserProfileLoader.Combine(userId, []) with
            {
                IsComplete = false,
                Unavailable = [UserAttributes.DisplayName, UserAttributes.Department],
            };
            return new UserAccess(profile, [.. groups], snapshot, isBootstrap: true);
        }
    }

    public async Task<UserAccess> EvaluateFreshAsync(string userId, ConfigSnapshot snapshot, CancellationToken ct)
    {
        using var timeout = new CancellationTokenSource(Limit, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, ct);
        var sources = snapshot.Find<UserSourceConfig>(ConfigType.UserSource, UserSourceConfig.Id)?.Value ?? UserSourceConfig.Empty;
        // 保存する前の接続でも、その接続先に問い合わせて判定する
        var target = database.With(snapshot);
        var today = snapshot.GetToday(time);
        var profile = await new UserProfileLoader(target, today).LoadAsync(userId, sources, linked.Token);
        if (directory is not null && !linked.IsCancellationRequested
            && (IsMissing(profile, UserAttributes.DisplayName) || IsMissing(profile, UserAttributes.Department)))
        {
            profile = WithDirectory(profile, await directory.FindAsync(userId, linked.Token), snapshot);
        }

        var groups = await new GroupResolver(target, today).ResolveAsync(
            profile, snapshot.All<GroupConfig>(ConfigType.Group).ToDictionary(x => x.Key, x => x.Value.Value), linked.Token);
        ct.ThrowIfCancellationRequested();
        return new UserAccess(profile, groups, snapshot, administrators.Contains(userId));
    }

    private static bool IsMissing(UserProfile profile, string name) => string.IsNullOrEmpty(profile.Attributes.GetValueOrDefault(name));

    /// <summary>Active Directory の表示名と所属名を、表示とグループの条件に使う。</summary>
    private static UserProfile WithDirectory(UserProfile profile, DirectoryResult found, ConfigSnapshot snapshot)
    {
        if (found.State == DirectoryState.Failed)
        {
            // 条件に使っているのに分からないときは、「当てはまらない」ではなく「判定できない」とする（拒否が外れないように）
            return profile with
            {
                IsComplete = profile.IsComplete && !UsesDirectory(snapshot),
                DirectoryNote = found.Reason,
                Unavailable = [.. new[] { UserAttributes.DisplayName, UserAttributes.Department }.Where(x => IsMissing(profile, x))],
            };
        }

        if (found.User is not { } user)
        {
            return found.State == DirectoryState.Missing
                ? profile with { DirectoryNote = "このユーザー ID のアカウントが見つかりません。" }
                : profile;
        }

        var attributes = new Dictionary<string, string?>(profile.Attributes, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in new[] { (UserAttributes.DisplayName, user.DisplayName), (UserAttributes.Department, user.Department) })
        {
            if (string.IsNullOrEmpty(attributes.GetValueOrDefault(name)) && !string.IsNullOrEmpty(value))
            {
                attributes[name] = value;
            }
        }

        return profile with
        {
            DisplayName = attributes.GetValueOrDefault(UserAttributes.DisplayName) is { Length: > 0 } shown ? shown : profile.UserId,
            Department = attributes.GetValueOrDefault(UserAttributes.Department) ?? "",
            Attributes = attributes,
        };
    }

    /// <summary>グループの条件が、表示名か所属名を使っているか。</summary>
    private static bool UsesDirectory(ConfigSnapshot snapshot)
    {
        string[] names = [UserAttributes.DisplayName, UserAttributes.Department];
        bool InSql(string? sql) => names.Any(x => sql?.Contains(":" + x, StringComparison.OrdinalIgnoreCase) == true);
        return snapshot.All<GroupConfig>(ConfigType.Group).Values.SelectMany(x => x.Value.Rules).Any(x => x switch
        {
            AttributeRule rule => FilterValidator.ColumnsOf(rule.Condition).Any(c => names.Contains(c, StringComparer.OrdinalIgnoreCase)),
            SqlPerUserRule rule => InSql(rule.Sql),
            SqlListRule rule => InSql(rule.Sql),
            _ => false,
        });
    }

    public void Clear()
    {
        lock (_lock)
        {
            _entries.Clear();
        }
    }

    private Entry GetEntry(string userId, ConfigSnapshot snapshot)
    {
        lock (_lock)
        {
            var now = time.GetUtcNow();
            if (_entries.TryGetValue(userId, out var current)
                && current.Revision == snapshot.Revision && !current.IsExpired(now))
            {
                return current;
            }

            if (_entries.Count >= MaxEntries)
            {
                _entries.Clear();
            }

            // 1 つの要求が中止されても、まとめて待っているほかの要求のために続ける
            var work = Task.Run(() => EvaluateFreshAsync(userId, snapshot, CancellationToken.None));
            return _entries[userId] = new Entry(snapshot.Revision, now, work);
        }
    }

    private sealed record Entry(long Revision, DateTimeOffset StartedAt, Task<UserAccess> Work)
    {
        public bool IsExpired(DateTimeOffset now)
        {
            if (!Work.IsCompleted)
            {
                return false;
            }

            if (!Work.IsCompletedSuccessfully)
            {
                return true;
            }

            var isComplete = Work.Result.Profile is { IsComplete: true, Unavailable.Count: 0 }
                && Work.Result.Groups.All(x => x.State != Membership.Unknown);
            return now >= StartedAt + (isComplete ? Lifetime : IncompleteLifetime);
        }
    }
}
