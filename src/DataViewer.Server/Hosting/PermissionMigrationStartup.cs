using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Settings;
using DataViewer.Infrastructure.Storage;

namespace DataViewer.Server.Hosting;

/// <summary>引き継ぎのなかった版の権限を、起動時に 1 回だけ移す。</summary>
public static class PermissionMigrationStartup
{
    private const int MaxAttempts = 3;

    public static void Run(StorageTarget target) => RunAsync(target).GetAwaiter().GetResult();

    private static async Task RunAsync(StorageTarget target)
    {
        var store = new EfConfigStore(() => AppDatabase.Open(target), TimeProvider.System, []);
        for (var attempt = 1; ; attempt++)
        {
            var changes = PermissionMigration.Changes(await store.GetSnapshotAsync(CancellationToken.None));
            if (changes.Count == 0)
            {
                return;
            }

            try
            {
                await store.ApplyAsync(changes, PermissionMigration.ChangedBy, CancellationToken.None);
                return;
            }
            catch (SettingsConflictException) when (attempt < MaxAttempts)
            {
                // IIS の再起動では新旧の処理が重なる。もう一方が先に移したかを読み直して確かめる
            }
        }
    }
}
