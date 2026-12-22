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

    // SELECT から呼んだ関数でも書き込めるため、DB 側でも拒む
    public override async ValueTask<DbTransaction?> BeginReadOnlyAsync(DbConnection connection, CancellationToken ct)
    {
        var transaction = await connection.BeginTransactionAsync(ct);
        await using var command = CreateCommand(connection);
        command.Transaction = transaction;
        command.CommandText = "SET TRANSACTION READ ONLY";
        await command.ExecuteNonQueryAsync(ct);
        return transaction;
    }
}
