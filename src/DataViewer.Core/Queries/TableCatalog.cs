using System.Globalization;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Queries;

public sealed record TableName(string? Schema, string Name, bool IsView);

/// <summary>接続先にある表とビューを探す。</summary>
public static class TableCatalog
{
    public const int MaxTables = 200;

    private const string SqlServer = """
        SELECT TABLE_SCHEMA, TABLE_NAME, CASE WHEN TABLE_TYPE = 'VIEW' THEN 1 ELSE 0 END
        FROM INFORMATION_SCHEMA.TABLES
        WHERE LOWER(TABLE_NAME) LIKE :search ESCAPE '!'
        ORDER BY TABLE_SCHEMA, TABLE_NAME
        """;

    // 本人のものを先に出す。ほかの所有者の表を別名で使う DB も多いため、本人の別名も含める
    private const string Oracle = """
        SELECT OWNER, OBJECT_NAME, CASE WHEN OBJECT_TYPE = 'VIEW' THEN 1 ELSE 0 END
        FROM ALL_OBJECTS
        WHERE (OBJECT_TYPE IN ('TABLE', 'VIEW')
            OR OBJECT_TYPE = 'SYNONYM' AND OWNER = SYS_CONTEXT('USERENV', 'CURRENT_SCHEMA'))
          AND OWNER NOT IN ('SYS', 'SYSTEM', 'XDB', 'MDSYS', 'CTXSYS', 'WMSYS', 'OLAPSYS', 'ORDSYS', 'ORDDATA', 'EXFSYS',
            'DBSNMP', 'SYSMAN', 'OUTLN', 'LBACSYS', 'DVSYS', 'AUDSYS', 'GSMADMIN_INTERNAL', 'APPQOSSYS', 'OJVMSYS')
          AND OWNER NOT LIKE 'APEX!_%' ESCAPE '!' AND OWNER NOT LIKE 'FLOWS!_%' ESCAPE '!'
          AND LOWER(OBJECT_NAME) LIKE :search ESCAPE '!'
        ORDER BY CASE WHEN OWNER = SYS_CONTEXT('USERENV', 'CURRENT_SCHEMA') THEN 0 ELSE 1 END, OWNER, OBJECT_NAME
        """;

    // マテリアライズドビューは、標準の information_schema に出てこない
    private const string PostgreSql = """
        SELECT CAST(n.nspname AS text), CAST(c.relname AS text), CASE WHEN c.relkind IN ('v', 'm') THEN 1 ELSE 0 END
        FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
        WHERE c.relkind IN ('r', 'p', 'v', 'm', 'f') AND n.nspname <> 'information_schema' AND n.nspname NOT LIKE 'pg!_%' ESCAPE '!'
          AND has_table_privilege(c.oid, 'SELECT') AND LOWER(c.relname) LIKE :search ESCAPE '!'
        ORDER BY 1, 2
        """;

    private const string OraclePrimaryKey = """
        SELECT cc.COLUMN_NAME
        FROM ALL_CONSTRAINTS c JOIN ALL_CONS_COLUMNS cc ON cc.OWNER = c.OWNER AND cc.CONSTRAINT_NAME = c.CONSTRAINT_NAME
        WHERE c.CONSTRAINT_TYPE = 'P'
          AND (c.OWNER = NVL(:owner, SYS_CONTEXT('USERENV', 'CURRENT_SCHEMA')) AND c.TABLE_NAME = :name
            OR (c.OWNER, c.TABLE_NAME) IN (SELECT TABLE_OWNER, TABLE_NAME FROM ALL_SYNONYMS
              WHERE OWNER = NVL(:owner, SYS_CONTEXT('USERENV', 'CURRENT_SCHEMA')) AND SYNONYM_NAME = :name))
        ORDER BY cc.POSITION
        """;

    /// <summary>主キーを返さない Oracle のドライバーに代わり、表の主キーを結果に加える。</summary>
    public static async Task<ScreenResult> AddPrimaryKeyAsync(
        IExternalDatabase database, string connectionId, DatabaseProvider provider, ScreenSource source, ScreenResult result,
        CancellationToken ct)
    {
        if (provider != DatabaseProvider.Oracle || source.Mode != SourceMode.Table)
        {
            return result;
        }

        try
        {
            var found = await database.QueryAsync(
                connectionId, OraclePrimaryKey,
                new Dictionary<string, object?> { ["owner"] = source.Schema, ["name"] = source.Table }, MaxTables, ct);
            var keys = found.Rows.Select(x => x[0]?.ToString()).ToHashSet(StringComparer.Ordinal);
            return result with { Columns = [.. result.Columns.Select(x => x with { IsKey = keys.Contains(x.Name) })] };
        }
        catch (ExternalDatabaseException)
        {
            // 候補を示せないだけなので、試し実行の結果は見せる
            return result;
        }
    }

    /// <param name="search">名前に含まれる文字。空ならすべて。</param>
    /// <exception cref="ExternalDatabaseException">接続か問い合わせに失敗した。</exception>
    public static async Task<IReadOnlyList<TableName>> FindAsync(
        IExternalDatabase database, string connectionId, DatabaseProvider provider, string? search, CancellationToken ct)
    {
        var sql = provider switch
        {
            DatabaseProvider.SqlServer => SqlServer,
            DatabaseProvider.Oracle => Oracle,
            DatabaseProvider.PostgreSql => PostgreSql,
            _ => throw new ArgumentOutOfRangeException(nameof(provider)),
        };
        var result = await database.QueryAsync(
            connectionId, sql, new Dictionary<string, object?> { ["search"] = PatternOf(search, provider) }, MaxTables, ct);
        return [.. result.Rows.Select(x => new TableName(
            x[0]?.ToString(), x[1]!.ToString()!, Convert.ToInt32(x[2], CultureInfo.InvariantCulture) == 1))];
    }

    private static string PatternOf(string? search, DatabaseProvider provider)
    {
        var text = (search ?? "").Trim().ToLowerInvariant()
            .Replace("!", "!!", StringComparison.Ordinal)
            .Replace("%", "!%", StringComparison.Ordinal)
            .Replace("_", "!_", StringComparison.Ordinal);
        // Oracle は、特別な意味のない文字を無効にしようとするとエラーになる
        return $"%{(provider == DatabaseProvider.SqlServer ? text.Replace("[", "![", StringComparison.Ordinal) : text)}%";
    }
}
