namespace DataViewer.Infrastructure.Storage;

public enum StorageProvider
{
    Sqlite,
    SqlServer,
}

public sealed class StorageOptions
{
    public const string Section = "Storage";

    public StorageProvider Provider { get; set; } = StorageProvider.Sqlite;

    /// <summary>DB、鍵、ログ、サーバー固有の設定を置く場所。省略時は自動で決める。</summary>
    public string? DataDirectory { get; set; }
}
