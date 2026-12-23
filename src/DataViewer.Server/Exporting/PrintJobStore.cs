using System.Collections.Concurrent;
using System.Security.Cryptography;
using DataViewer.Server.Api;

namespace DataViewer.Server.Exporting;

/// <summary>印刷の内容を、作った本人だけが 10 分の間開けるよう、メモリに預かる。再起動したら消えてよい。</summary>
public sealed class PrintJobStore(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>本人ごとに預かる数。1 件で数十 MB になりうるため、新しいものだけを残す。</summary>
    public const int MaxPerUser = 3;

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    private long _sequence;

    /// <returns>開くときに使う番号（推測できない値）。</returns>
    public string Add(string userId, PrintJob job)
    {
        Sweep();
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        _entries[id] = new(userId, job, time.GetUtcNow() + Lifetime, Interlocked.Increment(ref _sequence));
        var old = _entries.Where(x => string.Equals(x.Value.UserId, userId, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.Value.Sequence)
            .Skip(MaxPerUser);
        foreach (var (oldId, _) in old)
        {
            _entries.TryRemove(oldId, out _);
        }

        return id;
    }

    /// <summary>本人の番号で、期限内なら返す（再読み込みできるよう、何度でも開ける）。</summary>
    public PrintJob? Find(string userId, string jobId)
        => _entries.TryGetValue(jobId, out var entry)
            && string.Equals(entry.UserId, userId, StringComparison.OrdinalIgnoreCase)
            && entry.Expires > time.GetUtcNow()
                ? entry.Job
                : null;

    private void Sweep()
    {
        var now = time.GetUtcNow();
        foreach (var (id, entry) in _entries)
        {
            if (entry.Expires <= now)
            {
                _entries.TryRemove(id, out _);
            }
        }
    }

    private sealed record Entry(string UserId, PrintJob Job, DateTimeOffset Expires, long Sequence);
}
