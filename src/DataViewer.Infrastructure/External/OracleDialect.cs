using System.Data.Common;
using DataViewer.Core.Queries;
using Oracle.ManagedDataAccess.Client;

namespace DataViewer.Infrastructure.External;

public sealed class OracleDialect : SqlDialect
{
    public static OracleDialect Instance { get; } = new();

    // 23ai より前の Oracle は FROM を省略できない
    public override string TestSql => "SELECT 1 FROM DUAL";

    public override DbConnection CreateConnection(ConnectionConfig config, string userName, string password)
        => new OracleConnection(new OracleConnectionStringBuilder
        {
            DataSource = $"//{config.Host}:{config.EffectivePort}/{config.Database}",
            UserID = userName,
            Password = password,
            ConnectionTimeout = TimeoutSeconds,
        }.ConnectionString);

    public override DbCommand CreateCommand(DbConnection connection)
    {
        var command = (OracleCommand)base.CreateCommand(connection);
        // 既定では、名前ではなく順番で対応付けられる
        command.BindByName = true;
        return command;
    }

    public override string ParameterMarker(string name) => ":" + name;
}
