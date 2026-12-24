using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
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
    IDirectoryDisplayNames? directory = null)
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
            return new UserAccess(
                UserProfileLoader.Combine(userId, []) with { IsComplete = false }, [.. groups], snapshot, isBootstrap: true);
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
        if (string.IsNullOrEmpty(profile.Attributes.GetValueOrDefault(UserAttributes.DisplayName))
            && directory is not null && !linked.IsCancellationRequested
            && await directory.FindAsync(userId, linked.Token) is { } name)
        {
            // ユーザー情報の設定で取れなければ、Windows の表示名を表示にだけ使う。
            // グループの条件の :displayName には入れず、権限の判定が設定だけで決まるようにする
            profile = profile with { DisplayName = name };
        }

        var groups = await new GroupResolver(target, today).ResolveAsync(
            profile, snapshot.All<GroupConfig>(ConfigType.Group).ToDictionary(x => x.Key, x => x.Value.Value), linked.Token);
        ct.ThrowIfCancellationRequested();
        return new UserAccess(profile, groups, snapshot, administrators.Contains(userId));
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

            var isComplete = Work.Result.Profile.IsComplete && Work.Result.Groups.All(x => x.State != Membership.Unknown);
            return now >= StartedAt + (isComplete ? Lifetime : IncompleteLifetime);
        }
    }
}
