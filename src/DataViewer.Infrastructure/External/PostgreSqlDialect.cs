using System.Data.Common;
using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using Npgsql;
using NpgsqlTypes;

namespace DataViewer.Infrastructure.External;

public sealed partial class PostgreSqlDialect : SqlDialect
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
    public override async ValueTask<DbTransaction?> PrepareAsync(DbConnection connection, TimeZoneInfo timeZone, CancellationToken ct)
    {
        var transaction = await connection.BeginTransactionAsync(ct);
        await using var command = CreateCommand(connection);
        command.Transaction = transaction;
        command.CommandText = "SET TRANSACTION READ ONLY; SET LOCAL DateStyle = 'ISO, YMD';"
            + $" SET LOCAL TIME ZONE '{timeZone.Id.Replace("'", "", StringComparison.Ordinal)}'";
        await command.ExecuteNonQueryAsync(ct);
        return transaction;
    }

    // 問い合わせでは書き込みを拒むトランザクションを使うため、更新では別に始める
    public override async ValueTask<DbTransaction> BeginWriteAsync(DbConnection connection, TimeZoneInfo timeZone, CancellationToken ct)
    {
        var transaction = await connection.BeginTransactionAsync(ct);
        await using var command = CreateCommand(connection);
        command.Transaction = transaction;
        command.CommandText = "SET LOCAL DateStyle = 'ISO, YMD';"
            + $" SET LOCAL TIME ZONE '{timeZone.Id.Replace("'", "", StringComparison.Ordinal)}'";
        await command.ExecuteNonQueryAsync(ct);
        return transaction;
    }

    // 文字列のまま受け取り、29 桁以上の数値も誤差なく読む
    public override void PrepareForText(DbCommand command) => ((NpgsqlCommand)command).AllResultTypesAreUnknown = true;

    public override DbParameter CreateParameter(SqlValue value, TimeZoneInfo timeZone)
    {
        var dbType = DbTypeName.BaseOf(value.DbType);
        if (value.Value is not { } text)
        {
            // 列の型が分かっていれば、型を決めずに渡して列に合わせさせる（数値の列に文字の NULL は入れられない）
            return new NpgsqlParameter(value.Name, value.DbType is null ? NpgsqlDbType.Text : NpgsqlDbType.Unknown) { Value = DBNull.Value };
        }

        var (type, converted) = TypeOf(value) switch
        {
            ColumnType.Text => (dbType switch
            {
                "character" or "bpchar" => NpgsqlDbType.Char,
                "citext" => NpgsqlDbType.Citext,
                _ => NpgsqlDbType.Text,
            }, (object)text),
            ColumnType.Number => Number(text, dbType),
            ColumnType.Boolean => (NpgsqlDbType.Boolean, text == "true"),
            _ when dbType is "timestamp with time zone" or "timestamptz" => (NpgsqlDbType.TimestampTz, ValueText.ToOffset(text, timeZone).UtcDateTime),
            _ => (NpgsqlDbType.Timestamp, ValueText.ToDateTime(text)),
        };
        return new NpgsqlParameter(value.Name, type) { Value = converted };
    }

    public override string ReadText(DbDataReader reader, int index, string dbType, TimeZoneInfo timeZone)
    {
        var text = reader.GetString(index);
        return DbTypeName.BaseOf(dbType) switch
        {
            "boolean" or "bool" => ValueText.Of(text == "t"),
            "timestamp without time zone" or "timestamp" => text.Replace(' ', 'T'),
            // 問い合わせの前に地域をそろえてあるので、時差の部分を除くだけでよい
            "timestamp with time zone" or "timestamptz" => Offset().Replace(text, "").Replace(' ', 'T'),
            _ => text,
        };
    }

    private static (NpgsqlDbType, object) Number(string text, string? dbType)
    {
        if (dbType is "real" or "float4")
        {
            return (NpgsqlDbType.Real, (float)ValueText.ToDouble(text));
        }

        if (dbType is "double precision" or "float8")
        {
            return (NpgsqlDbType.Double, ValueText.ToDouble(text));
        }

        if (ValueText.TryToLong(text, out var number))
        {
            return (NpgsqlDbType.Bigint, number);
        }

        if (ValueText.FitsDecimal(text))
        {
            return (NpgsqlDbType.Numeric, ValueText.ToDecimal(text));
        }

        // 型を決めずに文字で渡すと、比べる列の型で読まれる
        return BigInteger.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer)
            ? (NpgsqlDbType.Numeric, integer)
            : (NpgsqlDbType.Unknown, text);
    }

    [GeneratedRegex(@"[+-]\d\d(:\d\d){0,2}\z")]
    private static partial Regex Offset();
}
