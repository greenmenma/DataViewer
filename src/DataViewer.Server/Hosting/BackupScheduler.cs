using DataViewer.Infrastructure.Storage;

namespace DataViewer.Server.Hosting;

/// <summary>起動の 1 分後と、その後 1 時間ごとに、その日のバックアップがなければ作り、古い世代を消す。</summary>
public sealed class BackupScheduler(
    StorageTarget target, BackupOptions options, TimeProvider time, ILogger<BackupScheduler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Enabled)
        {
            logger.LogInformation("自動バックアップは無効です（Backup:Enabled）。");
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), time, stoppingToken);
            using var timer = new PeriodicTimer(TimeSpan.FromHours(1), time);
            do
            {
                await RunOnceAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // アプリの停止
        }
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
            if (await SqliteBackup.CreateAsync(target, today, ct))
            {
                logger.LogInformation("バックアップを作りました：{Day}", today);
            }

            SqliteBackup.Prune(target.DataDirectory, options.Generations);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // アプリは止めず、次の回にもう一度試す（裏の処理の例外は、既定ではアプリ全体を止める）
            logger.LogError(ex, "バックアップを作れませんでした。1 時間後にもう一度試します。");
        }
    }
}
