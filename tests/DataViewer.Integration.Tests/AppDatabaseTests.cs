using DataViewer.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace DataViewer.Integration.Tests;

/// <summary>DB の更新中に強制終了され、更新中の印が残った場合の動き。</summary>
public sealed class AppDatabaseTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private void LeaveLock()
    {
        using var db = AppDatabase.Open(_temp.Path);
        db.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS "__EFMigrationsLock" ("Id" INTEGER NOT NULL PRIMARY KEY, "Timestamp" TEXT NOT NULL);
            INSERT INTO "__EFMigrationsLock" ("Id", "Timestamp") VALUES (1, '2026-01-01 00:00:00');
            """);
    }

    [Fact(Timeout = 10_000)]
    public async Task 更新がなければ印が残っていても起動できる()
    {
        AppDatabase.Migrate(_temp.Path);
        LeaveLock();

        await Task.Run(() => AppDatabase.Migrate(_temp.Path), TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = 10_000)]
    public async Task 更新が必要なのに印が残っていれば対処を示して止まる()
    {
        LeaveLock();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Task.Run(
            () => AppDatabase.Migrate(_temp.Path, TimeSpan.FromSeconds(1)), TestContext.Current.CancellationToken));

        Assert.Contains(_temp.Path, ex.Message);
        Assert.Contains("__EFMigrationsLock", ex.Message);
    }
}
