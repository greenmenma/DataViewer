using System.Globalization;
using DataViewer.Core.Editing;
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

    // 列名、値を入れられないか（計算列、IDENTITY、rowversion）、主キーでの順番（主キーでなければ NULL）
    private const string SqlServerTable = """
        SELECT c.name, CASE WHEN c.is_computed = 1 OR c.is_identity = 1 OR TYPE_NAME(c.system_type_id) = 'timestamp' THEN 1 ELSE 0 END,
          (SELECT ic.key_ordinal FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
           WHERE i.object_id = c.object_id AND i.is_primary_key = 1 AND ic.column_id = c.column_id)
        FROM sys.columns c
        WHERE c.object_id = OBJECT_ID(QUOTENAME(COALESCE(:owner, SCHEMA_NAME())) + '.' + QUOTENAME(:name))
        ORDER BY c.column_id
        """;

    // 11g にない IDENTITY_COLUMN は使わない。12c 以降の IDENTITY は、ドライバーの IsAutoIncrement で分かる
    private const string OracleTable = """
        SELECT col.COLUMN_NAME, CASE WHEN col.VIRTUAL_COLUMN = 'YES' THEN 1 ELSE 0 END,
          (SELECT MIN(cc.POSITION) FROM ALL_CONSTRAINTS c JOIN ALL_CONS_COLUMNS cc ON cc.OWNER = c.OWNER AND cc.CONSTRAINT_NAME = c.CONSTRAINT_NAME
           WHERE c.CONSTRAINT_TYPE = 'P' AND c.OWNER = col.OWNER AND c.TABLE_NAME = col.TABLE_NAME AND cc.COLUMN_NAME = col.COLUMN_NAME)
        FROM ALL_TAB_COLS col
        WHERE col.HIDDEN_COLUMN = 'NO'
          AND (col.OWNER = NVL(:owner, SYS_CONTEXT('USERENV', 'CURRENT_SCHEMA')) AND col.TABLE_NAME = :name
            OR (col.OWNER, col.TABLE_NAME) IN (SELECT TABLE_OWNER, TABLE_NAME FROM ALL_SYNONYMS
              WHERE OWNER = NVL(:owner, SYS_CONTEXT('USERENV', 'CURRENT_SCHEMA')) AND SYNONYM_NAME = :name
                AND NOT EXISTS (SELECT 1 FROM ALL_TAB_COLS WHERE OWNER = NVL(:owner, SYS_CONTEXT('USERENV', 'CURRENT_SCHEMA')) AND TABLE_NAME = :name)))
        ORDER BY col.COLUMN_ID
        """;

    // GENERATED ALWAYS の列と、ALWAYS の IDENTITY には値を入れられない
    private const string PostgreSqlTable = """
        SELECT CAST(a.attname AS text), CASE WHEN a.attgenerated <> '' OR a.attidentity = 'a' THEN 1 ELSE 0 END,
          array_position(CAST(i.indkey AS int2[]), a.attnum)
        FROM pg_catalog.pg_attribute a
        LEFT JOIN pg_catalog.pg_index i ON i.indrelid = a.attrelid AND i.indisprimary
        WHERE a.attrelid = to_regclass(CASE WHEN CAST(:owner AS text) IS NULL THEN quote_ident(CAST(:name AS text))
            ELSE quote_ident(CAST(:owner AS text)) || '.' || quote_ident(CAST(:name AS text)) END)
          AND a.attnum > 0 AND NOT a.attisdropped
        ORDER BY a.attnum
        """;

    /// <summary>更新先の表の列、主キー、値を入れられない列を調べる。表がなければ null。</summary>
    /// <exception cref="ExternalDatabaseException">接続か問い合わせに失敗した。</exception>
    public static async Task<TableInfo?> DescribeTableAsync(
        IExternalDatabase database, string connectionId, DatabaseProvider provider, TargetTable table, CancellationToken ct)
    {
        var sql = provider switch
        {
            DatabaseProvider.SqlServer => SqlServerTable,
            DatabaseProvider.Oracle => OracleTable,
            DatabaseProvider.PostgreSql => PostgreSqlTable,
            _ => throw new ArgumentOutOfRangeException(nameof(provider)),
        };
        var found = await database.QueryAsync(
            connectionId, sql, new Dictionary<string, object?> { ["owner"] = table.Schema, ["name"] = table.Name }, 10_000, ct);
        if (found.Rows.Count == 0)
        {
            return null;
        }

        var columns = found.Rows.Select(x => x[0]!.ToString()!).Distinct(StringComparer.Ordinal).ToList();
        var key = found.Rows
            .Where(x => x[2] is not null)
            .OrderBy(x => Convert.ToInt32(x[2], CultureInfo.InvariantCulture))
            .Select(x => x[0]!.ToString()!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var generated = found.Rows
            .Where(x => Convert.ToInt32(x[1], CultureInfo.InvariantCulture) == 1)
            .Select(x => x[0]!.ToString()!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new TableInfo(columns, key, generated);
    }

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
