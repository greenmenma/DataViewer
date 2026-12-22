using System.Data.Common;
using DataViewer.Core.Queries;
using Microsoft.Data.SqlClient;

namespace DataViewer.Infrastructure.External;

public sealed class SqlServerDialect : SqlDialect
{
    public static SqlServerDialect Instance { get; } = new();

    public override DbConnection CreateConnection(ConnectionConfig config, string userName, string password)
    {
        var builder = new SqlConnectionStringBuilder
        {
            // 名前付きインスタンスでは、ポートの指定がなければサーバーに尋ねる
            DataSource = config.Port is { } port ? $"{config.Host},{port}" : config.Host,
            InitialCatalog = config.Database,
            TrustServerCertificate = config.TrustServerCertificate,
            ConnectTimeout = TimeoutSeconds,
            ApplicationName = ApplicationName,
        };
        if (config.IntegratedSecurity)
        {
            builder.IntegratedSecurity = true;
        }
        else
        {
            builder.UserID = userName;
            builder.Password = password;
        }

        return new SqlConnection(builder.ConnectionString);
    }
}
