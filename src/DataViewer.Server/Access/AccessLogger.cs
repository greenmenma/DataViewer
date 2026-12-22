using System.Globalization;
using DataViewer.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace DataViewer.Server.Access;

/// <summary>拒否したアクセスを DB に残す。同じ内容は 10 分に 1 回だけとし、90 日で消す。</summary>
public sealed partial class AccessLogger(Func<AppDbContext> open, TimeProvider time, ILogger<AccessLogger> logger)
{
    private const int MaxPathLength = 500;

    // URL を変えながら大量に送られても、DB を埋め尽くさないようにする
    private const int MaxPerWindow = 1_000;

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan Retention = TimeSpan.FromDays(90);

    private readonly HashSet<(string, string, string)> _recent = [];
    private readonly Lock _lock = new();
    private DateTimeOffset _windowStart;
    private DateTimeOffset _cleanedAt;

    public async Task DeniedAsync(string userId, string path, string reason)
    {
        path = path.Length > MaxPathLength ? path[..MaxPathLength] : path;
        var now = time.GetUtcNow();
        bool cleans;
        lock (_lock)
        {
            if (now - _windowStart >= Window)
            {
                _windowStart = now;
                _recent.Clear();
            }

            if (_recent.Count >= MaxPerWindow || !_recent.Add((userId.ToUpperInvariant(), path, reason)))
            {
                return;
            }

            cleans = now - _cleanedAt >= TimeSpan.FromDays(1);
            if (cleans)
            {
                _cleanedAt = now;
            }
        }

        LogDenied(userId, path, reason);
        try
        {
            await using var db = open();
            db.AccessLogs.Add(new AccessLogEntity
            {
                Id = Guid.CreateVersion7(now),
                UserId = userId,
                Path = path,
                Reason = reason,
                At = Format(now),
            });
            await db.SaveChangesAsync();
            if (cleans)
            {
                var limit = Format(now - Retention);
                await db.AccessLogs.Where(x => string.Compare(x.At, limit) < 0).ExecuteDeleteAsync();
            }
        }
        catch (Exception ex) when (ex is DbUpdateException or System.Data.Common.DbException)
        {
            // 記録できなくても、拒否の応答は返す
            LogFailed(ex);
        }
    }

    private static string Format(DateTimeOffset value)
        => value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    [LoggerMessage(LogLevel.Warning, "利用を拒否しました。ユーザー: {UserId}、URL: {Path}、理由: {Reason}")]
    private partial void LogDenied(string userId, string path, string reason);

    [LoggerMessage(LogLevel.Error, "拒否したアクセスを記録できませんでした。")]
    private partial void LogFailed(Exception exception);
}
