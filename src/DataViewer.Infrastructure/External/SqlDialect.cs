using System.Data.Common;
using DataViewer.Core.Queries;

namespace DataViewer.Infrastructure.External;

/// <summary>DB の種類ごとの違い。種類を足すときは、これを継承して For に加える。</summary>
public abstract class SqlDialect
{
    protected const int TimeoutSeconds = 10;

    protected const string ApplicationName = "DataViewer";

    /// <summary>接続の確認に使う SQL。</summary>
    public virtual string TestSql => "SELECT 1";

    public abstract DbConnection CreateConnection(ConnectionConfig config, string userName, string password);

    public virtual DbCommand CreateCommand(DbConnection connection)
    {
        var command = connection.CreateCommand();
        command.CommandTimeout = TimeoutSeconds;
        return command;
    }

    /// <summary>書き込みを拒むトランザクションを始める。できない DB では null を返す。</summary>
    public virtual ValueTask<DbTransaction?> BeginReadOnlyAsync(DbConnection connection, CancellationToken ct)
        => ValueTask.FromResult<DbTransaction?>(null);

    public virtual string ParameterMarker(string name) => "@" + name;

    public static SqlDialect For(DatabaseProvider provider) => provider switch
    {
        DatabaseProvider.SqlServer => SqlServerDialect.Instance,
        DatabaseProvider.Oracle => OracleDialect.Instance,
        DatabaseProvider.PostgreSql => PostgreSqlDialect.Instance,
        _ => throw new ArgumentOutOfRangeException(nameof(provider)),
    };
}
