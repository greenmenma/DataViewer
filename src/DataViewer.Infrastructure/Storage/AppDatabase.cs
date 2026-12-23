using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DataViewer.Infrastructure.Storage;

/// <summary>アプリ専用 DB（SQLite）の場所と初期化。</summary>
public static class AppDatabase
{
    public const string FileName = "dataviewer.db";

    public static void Configure(DbContextOptionsBuilder builder, string dataDirectory)
        => builder.UseSqlite(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(dataDirectory, FileName),
            // ほかの処理が書き込み中のときに待つ秒数
            DefaultTimeout = 5,
        }.ConnectionString);

    /// <summary>SQLite の DB を作成し、最新の構造に更新する。</summary>
    /// <param name="lockTimeout">更新が終わるのを待つ上限。省略時は 60 秒。</param>
    public static void Migrate(string dataDirectory, TimeSpan? lockTimeout = null)
        => Migrate(StorageTarget.Sqlite(dataDirectory), lockTimeout);

    /// <summary>DB を作成し、最新の構造に更新する。</summary>
    /// <param name="lockTimeout">更新が終わるのを待つ上限。省略時は 60 秒。</param>
    public static void Migrate(StorageTarget target, TimeSpan? lockTimeout = null)
    {
        using var db = Open(target);
        // 更新中に強制終了されると「更新中」の印が残り、次の更新は印が消えるまで待ち続ける。
        // 更新がないときは印を見に行かず、あるときも待つ時間に上限を設ける
        if (db.Database.GetPendingMigrations().Any())
        {
            MigrateWithTimeout(db, target, lockTimeout ?? TimeSpan.FromSeconds(60));
        }

        if (target.Provider == StorageProvider.Sqlite)
        {
            // 読み取りと書き込みを同時に行えるようにする。この指定は DB ファイルに残る
            db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
        }
    }

    private static void MigrateWithTimeout(AppDbContext db, StorageTarget target, TimeSpan timeout)
    {
        using var cancellation = new CancellationTokenSource(timeout);
        try
        {
            db.Database.MigrateAsync(cancellation.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException ex)
        {
            var where = target.Provider == StorageProvider.Sqlite
                ? Path.Combine(target.DataDirectory, FileName)
                : "SQL Server（ConnectionStrings:AppDatabase）";
            throw new InvalidOperationException(
                $"DB の更新が終わりません：{where}。前回の更新が途中で止まった可能性があります。"
                + "アプリを止めて DB をバックアップし、表 __EFMigrationsLock の行を削除してから起動してください。",
                ex);
        }
    }

    public static AppDbContext Open(string dataDirectory) => Open(StorageTarget.Sqlite(dataDirectory));

    public static AppDbContext Open(StorageTarget target)
    {
        if (target.Provider == StorageProvider.SqlServer)
        {
            return new SqlServerAppDbContext(new DbContextOptionsBuilder<SqlServerAppDbContext>()
                // Azure SQL の一時的な失敗（フェイルオーバー、一時停止からの再開など）を数回やり直す。
                // 自分で始めるトランザクションは、CreateExecutionStrategy で包んで丸ごとやり直す
                .UseSqlServer(target.ConnectionString, x => x.EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: TimeSpan.FromSeconds(10), errorNumbersToAdd: null))
                .Options);
        }

        var builder = new DbContextOptionsBuilder<AppDbContext>();
        Configure(builder, target.DataDirectory);
        return new AppDbContext(builder.Options);
    }
}

/// <summary>マイグレーションの作成時だけ使う。</summary>
internal sealed class AppDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) => AppDatabase.Open(Path.GetTempPath());
}
