using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DataViewer.Infrastructure.Storage;

/// <summary>アプリ専用 DB を SQL Server に置くとき。表の形は SQLite と同じで、マイグレーションだけを分ける。</summary>
public sealed class SqlServerAppDbContext(DbContextOptions<SqlServerAppDbContext> options) : AppDbContext(options)
{
    // DB の既定の照合順序が大文字と小文字を区別しても、ユーザー ID は区別しない。
    // 全角・半角とひらがな・カタカナは区別する（KS_WS。SQLite の NOCASE と同じ考え方で、別の人を同じ人とみなさない）
    protected override string UserIdCollation => "Latin1_General_100_CI_AS_KS_WS";

    // 画面 ID と条件の名前も、DB の既定（日本語の環境では全角・半角やかなを区別しないことが多い）に頼らず、ユーザー ID と同じにする。
    // 取り込みの確認は大文字と小文字だけを同じとみなすため、保存先も同じ決まりにしないと、確認を通っても反映で失敗する
    protected override string? NameCollation => "Latin1_General_100_CI_AS_KS_WS";
}

/// <summary>マイグレーションの作成時だけ使う。接続はしない。</summary>
internal sealed class SqlServerAppDbContextDesignTimeFactory : IDesignTimeDbContextFactory<SqlServerAppDbContext>
{
    public SqlServerAppDbContext CreateDbContext(string[] args)
        => new(new DbContextOptionsBuilder<SqlServerAppDbContext>()
            .UseSqlServer("Server=localhost;Database=DataViewer;Integrated Security=true;TrustServerCertificate=true")
            .Options);
}
