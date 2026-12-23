using System.Data.Common;
using System.Globalization;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;

namespace DataViewer.Infrastructure.External;

public sealed class OracleDialect : SqlDialect
{
    public static OracleDialect Instance { get; } = new();

    // 取り消しと時間切れの知らせを、TCP の緊急データ（帯域外）ではなく通常のデータで送る。
    // 緊急データはファイアウォールや NAT、ポートの転送で落ちることがあり、落ちると DB 側で問い合わせが動き続ける
    static OracleDialect() => OracleConfiguration.DisableOOB = true;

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

    // 並び順と比較の規則のどちらかが言語別になっていると、続きの行が抜ける
    public override async ValueTask<DbTransaction?> PrepareAsync(DbConnection connection, TimeZoneInfo timeZone, CancellationToken ct)
    {
        await using var command = CreateCommand(connection);
        command.CommandText = "ALTER SESSION SET NLS_SORT = BINARY NLS_COMP = BINARY NLS_NUMERIC_CHARACTERS = '.,'"
            + $" TIME_ZONE = '{timeZone.Id.Replace("'", "", StringComparison.Ordinal)}'";
        await command.ExecuteNonQueryAsync(ct);
        return null;
    }

    public override DbParameter CreateParameter(SqlValue value, TimeZoneInfo timeZone)
    {
        var dbType = DbTypeName.BaseOf(value.DbType)?.Replace("_", "", StringComparison.Ordinal);
        var parameter = new OracleParameter { ParameterName = value.Name };
        if (value.Value is not { } text)
        {
            parameter.OracleDbType = OracleDbType.Varchar2;
            parameter.Value = DBNull.Value;
            return parameter;
        }

        (parameter.OracleDbType, parameter.Value) = TypeOf(value) switch
        {
            // CHAR 型として渡すと、末尾の空白の違いが無視される
            ColumnType.Text => (dbType switch
            {
                "char" => OracleDbType.Char,
                "nchar" => OracleDbType.NChar,
                "nvarchar2" => OracleDbType.NVarchar2,
                _ => OracleDbType.Varchar2,
            }, (object)text),
            ColumnType.Number when dbType == "binaryfloat" => (OracleDbType.BinaryFloat, (float)ValueText.ToDouble(text)),
            ColumnType.Number when dbType == "binarydouble" => (OracleDbType.BinaryDouble, ValueText.ToDouble(text)),
            ColumnType.Number when ValueText.FitsDecimal(text) => (OracleDbType.Decimal, ValueText.ToDecimal(text)),
            ColumnType.Number => (OracleDbType.Decimal, OracleDecimal.Parse(text)),
            ColumnType.Boolean => (OracleDbType.Decimal, text == "true" ? 1m : 0m),
            _ => dbType switch
            {
                // DATE 型の列に日時の型を渡すと、列の側が変換されて索引を使えない
                null or "date" => (OracleDbType.Date, ValueText.ToDateTime(text)),
                "timestamptz" or "timestamp with time zone" => (OracleDbType.TimeStampTZ,
                    new OracleTimeStampTZ(DateTime.SpecifyKind(ValueText.ToOffset(text, timeZone).UtcDateTime, DateTimeKind.Unspecified), "+00:00")),
                "timestampltz" or "timestamp with local time zone" => (OracleDbType.TimeStampLTZ, new OracleTimeStampLTZ(ValueText.ToDateTime(text))),
                _ => (OracleDbType.TimeStamp, ToTimeStamp(text)),
            },
        };
        return parameter;
    }

    public override string ReadText(DbDataReader reader, int index, string dbType, TimeZoneInfo timeZone)
        => ((OracleDataReader)reader).GetOracleValue(index) switch
        {
            OracleDecimal x => x.ToString(),
            OracleString x => x.Value,
            OracleDate x => ValueText.Of(x.Value),
            OracleTimeStamp x => WithNanoseconds(x.Value, x.Nanosecond),
            OracleTimeStampLTZ x => WithNanoseconds(x.Value, x.Nanosecond),
            OracleTimeStampTZ x => ValueText.Of(
                new DateTimeOffset(DateTime.SpecifyKind(x.ToUniversalTime().Value, DateTimeKind.Utc)), timeZone),
            OracleClob x => x.Value,
            OracleBinary x => ValueText.Of(x.Value),
            OracleBlob x => ValueText.Of(x.Value),
            var x => ValueText.OfAny(x),
        };

    // Oracle の日時は 10 億分の 1 秒まで持てる。丸めると続きの行が抜ける
    private static string WithNanoseconds(DateTime value, int nanosecond)
        => ValueText.Of(new DateTime(value.Year, value.Month, value.Day, value.Hour, value.Minute, value.Second))
            + (nanosecond == 0 ? "" : "." + nanosecond.ToString("D9", CultureInfo.InvariantCulture).TrimEnd('0'));

    private static OracleTimeStamp ToTimeStamp(string text)
    {
        var value = ValueText.ToDateTime(text);
        var dot = text.IndexOf('.');
        var nanosecond = dot < 0 ? 0 : int.Parse(text[(dot + 1)..].PadRight(9, '0'), CultureInfo.InvariantCulture);
        return new OracleTimeStamp(value.Year, value.Month, value.Day, value.Hour, value.Minute, value.Second, nanosecond);
    }
}
