using DataViewer.Core.Configuration;
using DataViewer.Core.Settings;
using DataViewer.Infrastructure.Storage;
using Microsoft.Data.Sqlite;

namespace DataViewer.Integration.Tests;

public sealed class SqliteBackupTests : IDisposable
{
    private static readonly DateOnly Day = new(2026, 12, 23);

    private readonly TempDirectory _temp = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private StorageTarget Target => StorageTarget.Sqlite(_temp.Path);

    public void Dispose() => _temp.Dispose();

    private EfConfigStore CreateStore()
    {
        AppDatabase.Migrate(_temp.Path);
        Directory.CreateDirectory(Path.Combine(_temp.Path, "keys"));
        File.WriteAllText(Path.Combine(_temp.Path, "keys", "key-1.xml"), "<key />");
        return new EfConfigStore(() => AppDatabase.Open(_temp.Path), TimeProvider.System, []);
    }

    private string BackupOf(DateOnly day) => Path.Combine(_temp.Path, "backups", day.ToString("yyyyMMdd", null));

    [Fact]
    public async Task その日のバックアップを作る()
    {
        await CreateStore().ApplyAsync(
            [new SaveConfig(ConfigType.AppSetting, "system", new SystemSettings("写す名前"), 0)], "U1", Ct);

        Assert.True(await SqliteBackup.CreateAsync(Target, Day, Ct));

        var copy = new EfConfigStore(() => AppDatabase.Open(BackupOf(Day)), TimeProvider.System, []);
        var stored = (await copy.GetSnapshotAsync(Ct)).Find<SystemSettings>(ConfigType.AppSetting, "system");
        Assert.Equal("写す名前", stored?.Value.SystemName);
        Assert.Equal("<key />", File.ReadAllText(Path.Combine(BackupOf(Day), "keys", "key-1.xml")));
    }

    [Fact]
    public async Task 同じ日には2回作らない()
    {
        CreateStore();
        await SqliteBackup.CreateAsync(Target, Day, Ct);

        Assert.False(await SqliteBackup.CreateAsync(Target, Day, Ct));
    }

    [Fact]
    public void 古い世代を消す()
    {
        var root = Path.Combine(_temp.Path, "backups");
        for (var i = 0; i < 15; i++)
        {
            Directory.CreateDirectory(BackupOf(Day.AddDays(-i)));
        }

        var oldTemp = Directory.CreateDirectory(Path.Combine(root, "20261201.tmp"));
        oldTemp.CreationTimeUtc = oldTemp.LastWriteTimeUtc = DateTime.UtcNow.AddDays(-2);
        Directory.CreateDirectory(Path.Combine(root, "20261222.tmp"));
        Directory.CreateDirectory(Path.Combine(root, "手で置いた"));

        SqliteBackup.Prune(_temp.Path, 14);

        Assert.False(Directory.Exists(BackupOf(Day.AddDays(-14))));
        Assert.True(Directory.Exists(BackupOf(Day.AddDays(-13))));
        Assert.False(Directory.Exists(oldTemp.FullName));
        Assert.True(Directory.Exists(Path.Combine(root, "20261222.tmp")));
        Assert.True(Directory.Exists(Path.Combine(root, "手で置いた")));
        Assert.Equal(14, SqliteBackup.List(_temp.Path).Count);
    }

    [Fact]
    public async Task 一覧は新しい順に返す()
    {
        CreateStore();
        await SqliteBackup.CreateAsync(Target, Day.AddDays(-1), Ct);
        await SqliteBackup.CreateAsync(Target, Day, Ct);

        var list = SqliteBackup.List(_temp.Path);

        Assert.Equal(["20261223", "20261222"], list.Select(x => x.Name));
        Assert.All(list, x => Assert.True(x.SizeBytes > 0));
    }

    [Fact]
    public async Task 書き込み中でも壊れない写しになる()
    {
        var store = CreateStore();
        using var stop = new CancellationTokenSource();
        var writer = Task.Run(async () =>
        {
            for (var version = 0; !stop.IsCancellationRequested; version++)
            {
                await store.ApplyAsync(
                    [new SaveConfig(ConfigType.AppSetting, "system", new SystemSettings($"名前{version}"), version)], "U1", Ct);
            }
        }, Ct);
        await Task.Delay(100, Ct);

        await SqliteBackup.CreateAsync(Target, Day, Ct);
        await stop.CancelAsync();
        await writer;

        await using var connection = new SqliteConnection($"Data Source={Path.Combine(BackupOf(Day), AppDatabase.FileName)};Pooling=False");
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check";
        Assert.Equal("ok", await command.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public async Task SqlServerでは鍵だけを写す()
    {
        CreateStore();

        await SqliteBackup.CreateAsync(new StorageTarget(StorageProvider.SqlServer, _temp.Path, "Server=x"), Day, Ct);

        Assert.True(File.Exists(Path.Combine(BackupOf(Day), "keys", "key-1.xml")));
        Assert.False(File.Exists(Path.Combine(BackupOf(Day), AppDatabase.FileName)));
    }
}
