using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DataViewer.Infrastructure.Storage;

/// <summary>アプリ専用 DB を SQL Server に置くとき。表の形は SQLite と同じで、マイグレーションだけを分ける。</summary>
public sealed class SqlServerAppDbContext(DbContextOptions<SqlServerAppDbContext> options) : AppDbContext(options)
{
    // DB の既定の照合順序が大文字と小文字を区別しても、ユーザー ID は区別しない。
    // 全角・半角とひらがな・カタカナは区別する（KS_WS。SQLite の NOCASE と同じ考え方で、別の人を同じ人とみなさない）
    protected override string UserIdCollation => "Latin1_General_100_CI_AS_KS_WS";
}

/// <summary>マイグレーションの作成時だけ使う。接続はしない。</summary>
internal sealed class SqlServerAppDbContextDesignTimeFactory : IDesignTimeDbContextFactory<SqlServerAppDbContext>
{
    public SqlServerAppDbContext CreateDbContext(string[] args)
        => new(new DbContextOptionsBuilder<SqlServerAppDbContext>()
            .UseSqlServer("Server=localhost;Database=DataViewer;Integrated Security=true;TrustServerCertificate=true")
            .Options);
}
