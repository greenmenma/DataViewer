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

    /// <summary>DB を作成し、最新の構造に更新する。</summary>
    public static void Migrate(string dataDirectory)
    {
        using var db = Open(dataDirectory);
        db.Database.Migrate();
        // 読み取りと書き込みを同時に行えるようにする。この指定は DB ファイルに残る
        db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
    }

    public static AppDbContext Open(string dataDirectory)
    {
        var builder = new DbContextOptionsBuilder<AppDbContext>();
        Configure(builder, dataDirectory);
        return new AppDbContext(builder.Options);
    }
}

/// <summary>マイグレーションの作成時だけ使う。</summary>
internal sealed class AppDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) => AppDatabase.Open(Path.GetTempPath());
}
