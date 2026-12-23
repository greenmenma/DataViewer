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

    /// <summary>SQL Server の接続文字列。ConnectionStrings:AppDatabase から入れる。SQLite では使わない。</summary>
    public string? ConnectionString { get; set; }
}

/// <summary>アプリ専用 DB の置き場所。</summary>
/// <param name="DataDirectory">鍵、ログ、一時ファイルを置く場所。SQLite では DB もここに置く。</param>
/// <param name="ConnectionString">SQL Server の接続文字列。SQLite では null。</param>
public sealed record StorageTarget(StorageProvider Provider, string DataDirectory, string? ConnectionString)
{
    public static StorageTarget Sqlite(string dataDirectory) => new(StorageProvider.Sqlite, dataDirectory, null);
}
