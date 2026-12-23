using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace DataViewer.Server.Exporting;

/// <summary>受け取りを待つ出力ファイル。</summary>
public sealed record StoredExport(string Path, string FileName, string ContentType);

/// <summary>
/// 書き終えた出力ファイルを、作った本人だけが 10 分の間に 1 回受け取れるよう預かる。
/// 一覧はメモリに持ち、再起動したら一時ファイルごと消す。
/// </summary>
public sealed class ExportStore(string directory, TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>本人ごとに同時に出力できる数。1 件が外部 DB の接続を最長 10 分使うため。</summary>
    public const int MaxRunningPerUser = 2;

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    private readonly Dictionary<string, int> _running = new(StringComparer.OrdinalIgnoreCase);

    public string Directory { get; } = directory;

    /// <summary>出力を始めてよければ数に入れる。終わったら必ず End を呼ぶ。</summary>
    public bool TryBegin(string userId)
    {
        lock (_running)
        {
            var count = _running.GetValueOrDefault(userId);
            if (count >= MaxRunningPerUser)
            {
                return false;
            }

            _running[userId] = count + 1;
            return true;
        }
    }

    public void End(string userId)
    {
        lock (_running)
        {
            if (_running.TryGetValue(userId, out var count))
            {
                if (count <= 1)
                {
                    _running.Remove(userId);
                }
                else
                {
                    _running[userId] = count - 1;
                }
            }
        }
    }

    /// <summary>新しい一時ファイルの場所。</summary>
    public string NewPath()
    {
        System.IO.Directory.CreateDirectory(Directory);
        return Path.Combine(Directory, $"{Guid.NewGuid():N}.tmp");
    }

    /// <returns>受け取りに使う番号（推測できない値）。</returns>
    public string Add(string userId, string path, string fileName, string contentType)
    {
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        _entries[id] = new(userId, new(path, fileName, contentType), time.GetUtcNow() + Lifetime);
        return id;
    }

    /// <summary>本人の番号で、期限内なら取り出して一覧から外す（ファイルは呼ぶ側が読み終えたら消す）。</summary>
    public StoredExport? Take(string userId, string exportId)
    {
        if (!_entries.TryGetValue(exportId, out var entry) || !string.Equals(entry.UserId, userId, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (entry.Expires <= time.GetUtcNow())
        {
            Remove(exportId);
            return null;
        }

        return _entries.TryRemove(exportId, out var taken) ? taken.Export : null;
    }

    /// <summary>
    /// 期限を過ぎたものを消す。一覧にないファイル（取り消しの直後にほかが開いていて消せなかったものなど）も、
    /// 最後に書いてから「出力の制限時間 + 受け取りの期限」より古ければ消す。それより新しいものは書いている途中かもしれない。
    /// </summary>
    public void Sweep()
    {
        var now = time.GetUtcNow();
        foreach (var (id, entry) in _entries)
        {
            if (entry.Expires <= now)
            {
                Remove(id);
            }
        }

        if (!System.IO.Directory.Exists(Directory))
        {
            return;
        }

        var registered = _entries.Values.Select(x => x.Export.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in System.IO.Directory.EnumerateFiles(Directory))
        {
            if (!registered.Contains(file) && File.GetLastWriteTimeUtc(file) <= (now - OrphanAge).UtcDateTime)
            {
                Delete(file);
            }
        }
    }

    /// <summary>一覧にないファイルを消すまでの時間。出力の制限時間（10 分）と受け取りの期限を足した長さ。</summary>
    private static readonly TimeSpan OrphanAge = TimeSpan.FromMinutes(10) + Lifetime;

    /// <summary>前回の起動で残った一時ファイルをすべて消す。</summary>
    public void Clear()
    {
        if (!System.IO.Directory.Exists(Directory))
        {
            return;
        }

        foreach (var file in System.IO.Directory.EnumerateFiles(Directory))
        {
            Delete(file);
        }
    }

    /// <summary>消せなくても（ほかが開いているなど）止めない。残ったファイルは、古くなってから Sweep が消す。</summary>
    public static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void Remove(string id)
    {
        if (_entries.TryRemove(id, out var entry))
        {
            Delete(entry.Export.Path);
        }
    }

    private sealed record Entry(string UserId, StoredExport Export, DateTimeOffset Expires);
}

/// <summary>起動時に前回の一時ファイルを消し、その後は 1 分ごとに期限切れを消す。</summary>
public sealed class ExportSweeper(ExportStore store, TimeProvider time, ILogger<ExportSweeper> logger) : BackgroundService
{
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        store.Clear();
        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    store.Sweep();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // 裏の処理の例外は、既定ではアプリ全体を止めるため、記録して次の回に任せる（フォルダーを消された、権限がないなど）
                    logger.LogError(ex, "出力の一時ファイルを片付けられませんでした。1 分後にもう一度試します。");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 終了
        }
    }
}
