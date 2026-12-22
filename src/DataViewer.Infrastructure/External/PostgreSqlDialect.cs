using System.Data.Common;
using DataViewer.Core.Queries;
using Npgsql;

namespace DataViewer.Infrastructure.External;

public sealed class PostgreSqlDialect : SqlDialect
{
    public static PostgreSqlDialect Instance { get; } = new();

    public override DbConnection CreateConnection(ConnectionConfig config, string userName, string password)
        => new NpgsqlConnection(new NpgsqlConnectionStringBuilder
        {
            Host = config.Host,
            Port = config.EffectivePort,
            Database = config.Database,
            Username = userName,
            Password = password,
            Timeout = TimeoutSeconds,
            ApplicationName = ApplicationName,
        }.ConnectionString);
}
