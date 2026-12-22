namespace DataViewer.Core.Queries;

public enum DatabaseProvider
{
    SqlServer,
    Oracle,
    PostgreSql,
}

/// <param name="ProtectedPassword">暗号化したパスワード。入力されていなければ null。</param>
public sealed record ConnectionAccount(string UserName, string? ProtectedPassword);

/// <summary>外部 DB への接続。</summary>
/// <param name="Database">データベース名。Oracle ではサービス名。</param>
/// <param name="IntegratedSecurity">アプリを動かすアカウントで接続する。SQL Server だけ。</param>
/// <param name="TrustServerCertificate">サーバー証明書を確かめない。SQL Server だけ。</param>
/// <param name="Write">更新用。省略時は参照用を使う。</param>
public sealed record ConnectionConfig(
    string Name,
    DatabaseProvider Provider,
    string Host,
    int? Port,
    string Database,
    bool IntegratedSecurity,
    bool TrustServerCertificate,
    ConnectionAccount? Read,
    ConnectionAccount? Write)
{
    public int EffectivePort => Port ?? Provider switch
    {
        DatabaseProvider.SqlServer => 1433,
        DatabaseProvider.Oracle => 1521,
        _ => 5432,
    };

    /// <summary>同じサーバーの同じデータベースか。違えば、保存済みのパスワードを使ってはならない。</summary>
    public bool HasSameTarget(ConnectionConfig other)
        => Provider == other.Provider
            && Host.Equals(other.Host, StringComparison.OrdinalIgnoreCase)
            && EffectivePort == other.EffectivePort
            && Database.Equals(other.Database, StringComparison.Ordinal);
}
