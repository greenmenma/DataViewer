using System.Data.Common;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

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

    /// <summary>問い合わせの前に、地域や並び順をそろえる。書き込みを拒むトランザクションが要る DB では、それも始める。</summary>
    public virtual ValueTask<DbTransaction?> PrepareAsync(DbConnection connection, TimeZoneInfo timeZone, CancellationToken ct)
        => ValueTask.FromResult<DbTransaction?>(null);

    /// <summary>更新のためのトランザクションを始める。地域や並び順は、問い合わせと同じにそろえる。</summary>
    public virtual async ValueTask<DbTransaction> BeginWriteAsync(DbConnection connection, TimeZoneInfo timeZone, CancellationToken ct)
        => await PrepareAsync(connection, timeZone, ct) ?? await connection.BeginTransactionAsync(ct);

    public virtual string ParameterMarker(string name) => "@" + name;

    /// <summary>結果を文字列として読むための準備。</summary>
    public virtual void PrepareForText(DbCommand command)
    {
    }

    /// <summary>列の型に合わせてパラメーターを作る。型がずれると、並び順の規則が変わったり索引が使えなくなったりする。</summary>
    public abstract DbParameter CreateParameter(SqlValue value, TimeZoneInfo timeZone);

    /// <summary>NULL ではない値を文字列にする。</summary>
    public abstract string ReadText(DbDataReader reader, int index, string dbType, TimeZoneInfo timeZone);

    /// <summary>真偽の列でも、DB 上は数値のことがある。</summary>
    protected static ColumnType TypeOf(SqlValue value)
        => value.Type == ColumnType.Boolean && value.Value is not (null or "true" or "false") ? ColumnType.Number : value.Type;

    public static SqlDialect For(DatabaseProvider provider) => provider switch
    {
        DatabaseProvider.SqlServer => SqlServerDialect.Instance,
        DatabaseProvider.Oracle => OracleDialect.Instance,
        DatabaseProvider.PostgreSql => PostgreSqlDialect.Instance,
        _ => throw new ArgumentOutOfRangeException(nameof(provider)),
    };
}
