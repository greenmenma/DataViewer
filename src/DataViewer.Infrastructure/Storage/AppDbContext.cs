using Microsoft.EntityFrameworkCore;

namespace DataViewer.Infrastructure.Storage;

/// <summary>アプリ専用 DB。SQLite 用で、SQL Server では <see cref="SqlServerAppDbContext"/> を使う。</summary>
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    /// <summary>保存先の種類ごとのクラスから使う。マイグレーションはクラスごとに分かれる。</summary>
    protected AppDbContext(DbContextOptions options)
        : base(options)
    {
    }

    public DbSet<ConfigDocumentEntity> ConfigDocuments => Set<ConfigDocumentEntity>();

    public DbSet<ConfigRevisionEntity> ConfigRevisions => Set<ConfigRevisionEntity>();

    public DbSet<ConfigHistoryEntity> ConfigHistories => Set<ConfigHistoryEntity>();

    public DbSet<IconAssetEntity> IconAssets => Set<IconAssetEntity>();

    public DbSet<AccessLogEntity> AccessLogs => Set<AccessLogEntity>();

    public DbSet<UserViewEntity> UserViews => Set<UserViewEntity>();

    public DbSet<DataChangeLogEntity> DataChangeLogs => Set<DataChangeLogEntity>();

    /// <summary>ユーザー ID の大文字と小文字を区別しない照合順序。</summary>
    protected virtual string UserIdCollation => "NOCASE";

    /// <summary>利用者の条件の画面 ID と名前。null なら DB の既定。</summary>
    protected virtual string? NameCollation => null;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ConfigDocumentEntity>(e =>
        {
            e.ToTable("ConfigDocument");
            e.HasKey(x => new { x.Type, x.Id });
            e.Property(x => x.Type).HasMaxLength(50);
            e.Property(x => x.Id).HasMaxLength(100);
        });
        modelBuilder.Entity<ConfigRevisionEntity>(e =>
        {
            e.ToTable("ConfigRevision");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasData(new ConfigRevisionEntity { Id = 1, Value = 1 });
        });
        modelBuilder.Entity<ConfigHistoryEntity>(e =>
        {
            e.ToTable("ConfigHistory");
            e.HasKey(x => x.Id);
            e.Property(x => x.EntityType).HasMaxLength(50);
            e.Property(x => x.EntityId).HasMaxLength(100);
            e.Property(x => x.Action).HasMaxLength(10).HasDefaultValue("Save");
            e.Property(x => x.ChangedBy).HasMaxLength(256);
            e.HasIndex(x => new { x.EntityType, x.EntityId, x.Version }).IsUnique();
        });
        modelBuilder.Entity<IconAssetEntity>(e =>
        {
            e.ToTable("IconAsset");
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.ContentType).HasMaxLength(50);
        });
        modelBuilder.Entity<AccessLogEntity>(e =>
        {
            e.ToTable("AccessLog");
            e.Property(x => x.UserId).HasMaxLength(256);
            e.Property(x => x.Path).HasMaxLength(500);
            e.Property(x => x.Reason).HasMaxLength(50);
            e.Property(x => x.At).HasMaxLength(40);
            e.HasIndex(x => x.At);
        });
        modelBuilder.Entity<UserViewEntity>(e =>
        {
            e.ToTable("UserView");
            // ログインのたびに大文字と小文字が違っても、同じ人とみなす
            e.Property(x => x.UserId).HasMaxLength(256).UseCollation(UserIdCollation);
            e.Property(x => x.ScreenId).HasMaxLength(100).UseCollation(NameCollation);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(100).UseCollation(NameCollation);
            e.HasIndex(x => new { x.UserId, x.ScreenId, x.Kind, x.Name }).IsUnique();
        });
        modelBuilder.Entity<DataChangeLogEntity>(e =>
        {
            e.ToTable("DataChangeLog");
            e.Property(x => x.UserId).HasMaxLength(256);
            e.Property(x => x.ScreenId).HasMaxLength(100);
            e.Property(x => x.Action).HasMaxLength(10);
            e.Property(x => x.Result).HasMaxLength(10);
            e.Property(x => x.At).HasMaxLength(40);
            e.HasIndex(x => x.At);
            e.HasIndex(x => x.OperationId);
        });
    }
}

/// <summary>設定 1 件。種類によらず、内容は JSON で持つ。</summary>
public sealed class ConfigDocumentEntity
{
    public required string Type { get; set; }

    public required string Id { get; set; }

    public required string Json { get; set; }

    public int Version { get; set; }
}

/// <summary>設定全体の更新番号。1 行だけ持つ。</summary>
public sealed class ConfigRevisionEntity
{
    public int Id { get; set; }

    public long Value { get; set; }
}

public sealed class ConfigHistoryEntity
{
    public Guid Id { get; set; }

    public required string EntityType { get; set; }

    public required string EntityId { get; set; }

    public int Version { get; set; }

    /// <summary>Save または Delete。</summary>
    public required string Action { get; set; }

    /// <summary>保存した内容。削除なら、削除する前の内容。</summary>
    public required string Json { get; set; }

    public required string ChangedBy { get; set; }

    /// <summary>UTC の ISO 8601 文字列。</summary>
    public required string ChangedAt { get; set; }
}

/// <summary>登録したアイコンの画像。</summary>
public sealed class IconAssetEntity
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public required string ContentType { get; set; }

    public required byte[] Data { get; set; }
}

/// <summary>拒否したアクセス 1 件。</summary>
public sealed class AccessLogEntity
{
    public Guid Id { get; set; }

    public required string UserId { get; set; }

    public required string Path { get; set; }

    /// <summary>API の理由コード。</summary>
    public required string Reason { get; set; }

    /// <summary>UTC の ISO 8601 文字列。</summary>
    public required string At { get; set; }
}

/// <summary>外部 DB への更新 1 行分の記録。更新の前に Pending で書き、結果で Succeeded か Failed にする。</summary>
public sealed class DataChangeLogEntity
{
    public Guid Id { get; set; }

    /// <summary>1 回の保存で共通の番号。</summary>
    public Guid OperationId { get; set; }

    public required string UserId { get; set; }

    public required string ScreenId { get; set; }

    /// <summary>キーの値。追加では入力した値。</summary>
    public required string RowKeyJson { get; set; }

    /// <summary>Insert、Update、Delete のどれか。</summary>
    public required string Action { get; set; }

    /// <summary>変えた列。画面の設定で値を残すときは、元の値と新しい値も含める。</summary>
    public required string ChangesJson { get; set; }

    /// <summary>Pending、Succeeded、Failed のどれか。</summary>
    public required string Result { get; set; }

    /// <summary>UTC の ISO 8601 文字列。</summary>
    public required string At { get; set; }
}

/// <summary>利用者が保存した検索条件か、一覧の表示設定。</summary>
public sealed class UserViewEntity
{
    public Guid Id { get; set; }

    public required string UserId { get; set; }

    public required string ScreenId { get; set; }

    public UserViewKind Kind { get; set; }

    /// <summary>自動保存した表示設定なら空。</summary>
    public required string Name { get; set; }

    public required string Json { get; set; }
}

/// <summary>保存したものの種類。名前は DB に保存するため変えない。</summary>
public enum UserViewKind
{
    Filter,
    Layout,

    /// <summary>自動保存した、今の表示設定。1 人 1 画面に 1 件だけ。</summary>
    CurrentLayout,
}
