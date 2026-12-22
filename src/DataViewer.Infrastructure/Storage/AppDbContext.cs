using Microsoft.EntityFrameworkCore;

namespace DataViewer.Infrastructure.Storage;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<AppSettingEntity> AppSettings => Set<AppSettingEntity>();

    public DbSet<ConfigHistoryEntity> ConfigHistories => Set<ConfigHistoryEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AppSettingEntity>(e =>
        {
            e.ToTable("AppSetting");
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(100);
        });
        modelBuilder.Entity<ConfigHistoryEntity>(e =>
        {
            e.ToTable("ConfigHistory");
            e.HasKey(x => x.Id);
            e.Property(x => x.EntityType).HasMaxLength(50);
            e.Property(x => x.EntityId).HasMaxLength(100);
            e.Property(x => x.ChangedBy).HasMaxLength(256);
            e.HasIndex(x => new { x.EntityType, x.EntityId, x.Version }).IsUnique();
        });
    }
}

public sealed class AppSettingEntity
{
    public required string Key { get; set; }

    public required string ValueJson { get; set; }

    public int Version { get; set; }
}

public sealed class ConfigHistoryEntity
{
    public Guid Id { get; set; }

    public required string EntityType { get; set; }

    public required string EntityId { get; set; }

    public int Version { get; set; }

    public required string Json { get; set; }

    public required string ChangedBy { get; set; }

    /// <summary>UTC の ISO 8601 文字列。</summary>
    public required string ChangedAt { get; set; }
}
