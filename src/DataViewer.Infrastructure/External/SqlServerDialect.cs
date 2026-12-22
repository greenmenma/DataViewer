using System.Data;
using System.Data.Common;
using System.Data.SqlTypes;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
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

    public override DbParameter CreateParameter(SqlValue value, TimeZoneInfo timeZone)
    {
        var dbType = DbTypeName.BaseOf(value.DbType);
        var parameter = new SqlParameter { ParameterName = value.Name };
        if (value.Value is not { } text)
        {
            parameter.SqlDbType = SqlDbType.NVarChar;
            parameter.Value = DBNull.Value;
            return parameter;
        }

        switch (TypeOf(value))
        {
            case ColumnType.Text:
                var isAnsi = dbType is "varchar" or "char" or "text";
                parameter.SqlDbType = isAnsi ? SqlDbType.VarChar : SqlDbType.NVarChar;
                // 長さを固定し、値の長さごとに実行計画が作られるのを防ぐ
                var size = isAnsi ? 8_000 : 4_000;
                parameter.Size = text.Length * (isAnsi ? 2 : 1) <= size ? size : -1;
                parameter.Value = text;
                break;
            case ColumnType.Number when dbType is "float" or "real":
                parameter.SqlDbType = dbType == "real" ? SqlDbType.Real : SqlDbType.Float;
                parameter.Value = dbType == "real" ? (float)ValueText.ToDouble(text) : ValueText.ToDouble(text);
                break;
            case ColumnType.Number when ValueText.TryToLong(text, out var number):
                parameter.SqlDbType = SqlDbType.BigInt;
                parameter.Value = number;
                break;
            case ColumnType.Number:
                parameter.SqlDbType = SqlDbType.Decimal;
                parameter.SqlValue = SqlDecimal.Parse(text);
                break;
            case ColumnType.Boolean:
                parameter.SqlDbType = SqlDbType.Bit;
                parameter.Value = text == "true";
                break;
            case var _ when dbType == "datetimeoffset":
                parameter.SqlDbType = SqlDbType.DateTimeOffset;
                parameter.Value = ValueText.ToOffset(text, timeZone);
                break;
            default:
                // datetime は約 3 ミリ秒刻みで、datetime2 と比べると等しくならないことがある
                parameter.SqlDbType = dbType is null or "datetime" or "smalldatetime" ? SqlDbType.DateTime : SqlDbType.DateTime2;
                parameter.Value = ValueText.ToDateTime(text);
                break;
        }

        return parameter;
    }

    public override string ReadText(DbDataReader reader, int index, string dbType, TimeZoneInfo timeZone)
        => reader.GetProviderSpecificValue(index) switch
        {
            // decimal では 28 桁までしか表せない
            SqlDecimal x => x.ToString(),
            SqlString x => x.Value,
            SqlBoolean x => ValueText.Of(x.Value),
            SqlDouble x => ValueText.OfAny(x.Value),
            SqlSingle x => ValueText.OfAny(x.Value),
            SqlMoney x => ValueText.OfAny(x.Value),
            SqlDateTime x => ValueText.Of(x.Value),
            SqlBinary x => ValueText.Of(x.Value),
            SqlXml x => x.Value,
            DateTimeOffset x => ValueText.Of(x, timeZone),
            var x => ValueText.OfAny(x),
        };
}
