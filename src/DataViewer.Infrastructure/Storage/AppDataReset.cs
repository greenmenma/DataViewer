using Microsoft.EntityFrameworkCore;

namespace DataViewer.Infrastructure.Storage;

/// <summary>
/// すべての設定を消して、まっさらな状態に戻す（開発環境だけで使う）。
/// 暗号化の鍵や backups・exports のファイルは残す。
/// </summary>
public static class AppDataReset
{
    public static async Task ResetAsync(Func<AppDbContext> open, CancellationToken ct)
    {
        // SQL Server では一時的な失敗のときに丸ごとやり直す
        await using var probe = open();
        await probe.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = open();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.ConfigDocuments.ExecuteDeleteAsync(ct);
            await db.ConfigHistories.ExecuteDeleteAsync(ct);
            await db.IconAssets.ExecuteDeleteAsync(ct);
            await db.AccessLogs.ExecuteDeleteAsync(ct);
            await db.UserViews.ExecuteDeleteAsync(ct);
            await db.DataChangeLogs.ExecuteDeleteAsync(ct);
            // 番号を進めて、メモリに持っている設定の写しを読み直させる
            await db.ConfigRevisions.ExecuteUpdateAsync(x => x.SetProperty(r => r.Value, r => r.Value + 1), ct);
            await transaction.CommitAsync(ct);
        });
    }
}
