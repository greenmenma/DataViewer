using DataViewer.Core.Screens;

namespace DataViewer.Core.Queries;

/// <summary>DB に渡す値。型に合わせて変換するのは、接続する側で行う。</summary>
/// <param name="Value">数値は「-1.5」、日時は「2026-12-01T10:30:00」、真偽は「true」の形。</param>
/// <param name="DbType">比べる列の、DB 上の型の名前。分からなければ null。</param>
public sealed record SqlValue(string Name, ColumnType Type, string? Value, string? DbType);

public sealed record SqlStatement(string Text, IReadOnlyList<SqlValue> Parameters);

/// <summary>DB ごとの SQL の書き方。</summary>
public abstract class SqlSyntax
{
    public const string OffsetName = "o";
    public const string LimitName = "l";

    public static SqlSyntax For(DatabaseProvider provider) => provider switch
    {
        DatabaseProvider.SqlServer => SqlServerSyntax.Instance,
        DatabaseProvider.Oracle => OracleSyntax.Instance,
        DatabaseProvider.PostgreSql => PostgreSqlSyntax.Instance,
        _ => throw new ArgumentOutOfRangeException(nameof(provider)),
    };

    /// <summary>空文字を NULL と区別するか。</summary>
    public virtual bool HasEmptyString => true;

    public virtual string Parameter(string name) => "@" + name;

    /// <summary>名前を引用符で囲む。中の引用符は 2 つ重ねる。</summary>
    public virtual string Quote(string identifier) => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    /// <param name="columns">結果に含める列。引用符付き。</param>
    /// <param name="orderedSql">ORDER BY まで含む SQL。</param>
    /// <param name="hasOffset">false なら先頭から取る。</param>
    public abstract string Page(string columns, string orderedSql, bool hasOffset);

    /// <summary>空の値が必ず最後になる並び順。</summary>
    public virtual string OrderBy(string expression, SortDirection direction)
        => $"{expression}{(direction == SortDirection.Desc ? " DESC" : "")} NULLS LAST";

    /// <summary>並び順の指定がないとき。</summary>
    public virtual string NoOrder => "";

    /// <summary>LIKE で特別な意味を持つ文字を無効にする。ESCAPE '\' と組で使う。</summary>
    public virtual string EscapeLike(string value)
        => value.Replace(@"\", @"\\", StringComparison.Ordinal)
            .Replace("%", @"\%", StringComparison.Ordinal)
            .Replace("_", @"\_", StringComparison.Ordinal);

    public abstract string CastToText(string expression);

    /// <summary>「はい」に当たる条件。</summary>
    public abstract string IsTrue(string expression, string? dbType);

    /// <summary>合計や平均で、桁あふれと切り捨てが起きないようにする。</summary>
    public virtual string Summable(string expression, string? dbType) => expression;

    private sealed class SqlServerSyntax : SqlSyntax
    {
        public static SqlServerSyntax Instance { get; } = new();

        public override string Quote(string identifier) => $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]";

        // OFFSET は ORDER BY がないと使えない
        public override string NoOrder => "\nORDER BY (SELECT NULL)";

        public override string Page(string columns, string orderedSql, bool hasOffset)
            => $"{orderedSql}\nOFFSET {Parameter(OffsetName)} ROWS FETCH NEXT {Parameter(LimitName)} ROWS ONLY";

        // NULL は最も小さい値として扱われるため、降順なら自然に最後になる
        public override string OrderBy(string expression, SortDirection direction)
            => direction == SortDirection.Desc
                ? $"{expression} DESC"
                : $"CASE WHEN {expression} IS NULL THEN 1 ELSE 0 END, {expression}";

        public override string EscapeLike(string value)
            => base.EscapeLike(value).Replace("[", @"\[", StringComparison.Ordinal);

        public override string CastToText(string expression) => $"CAST({expression} AS nvarchar(4000))";

        public override string IsTrue(string expression, string? dbType) => $"{expression} <> 0";

        public override string Summable(string expression, string? dbType) => DbTypeName.BaseOf(dbType) switch
        {
            "tinyint" or "smallint" or "int" or "bigint" => $"CAST({expression} AS decimal(38, 0))",
            "money" or "smallmoney" => $"CAST({expression} AS decimal(38, 4))",
            _ => expression,
        };
    }

    private sealed class OracleSyntax : SqlSyntax
    {
        private const string RowNumber = "\"DV__N\"";

        public static OracleSyntax Instance { get; } = new();

        public override bool HasEmptyString => false;

        public override string Parameter(string name) => ":" + name;

        // OFFSET … FETCH は 11g で使えない
        public override string Page(string columns, string orderedSql, bool hasOffset)
            => hasOffset
                ? $"""
                    SELECT {columns} FROM (SELECT p.*, ROWNUM AS {RowNumber} FROM (
                    {orderedSql}
                    ) p WHERE ROWNUM <= :{OffsetName} + :{LimitName}) WHERE {RowNumber} > :{OffsetName} ORDER BY {RowNumber}
                    """
                : $"SELECT * FROM (\n{orderedSql}\n) WHERE ROWNUM <= :{LimitName}";

        public override string CastToText(string expression) => $"TO_CHAR({expression})";

        public override string IsTrue(string expression, string? dbType)
            => DbTypeName.BaseOf(dbType) == "boolean" ? expression : $"{expression} <> 0";
    }

    private sealed class PostgreSqlSyntax : SqlSyntax
    {
        public static PostgreSqlSyntax Instance { get; } = new();

        public override string Page(string columns, string orderedSql, bool hasOffset)
            => $"{orderedSql}\nLIMIT {Parameter(LimitName)}{(hasOffset ? $" OFFSET {Parameter(OffsetName)}" : "")}";

        public override string CastToText(string expression) => $"CAST({expression} AS text)";

        // 型が分からなければ、PostgreSQL の真偽型とみなす
        public override string IsTrue(string expression, string? dbType)
            => DbTypeName.BaseOf(dbType) is null or "boolean" or "bool" ? expression : $"{expression} <> 0";
    }
}

/// <summary>DB 上の型の名前の見分け方。ドライバーごとの表記の違いを吸収する。</summary>
public static class DbTypeName
{
    private static readonly HashSet<string> FixedText = ["char", "nchar", "character", "bpchar"];

    private static readonly HashSet<string> Text =
    [
        "varchar", "nvarchar", "varchar2", "nvarchar2", "character varying", "text", "ntext", "clob", "nclob", "long",
        "citext", "name", "sysname",
    ];

    /// <summary>「VARCHAR2(10)」を「varchar2」にする。</summary>
    public static string? BaseOf(string? dbType) => dbType?.Split('(')[0].Trim().ToLowerInvariant();

    /// <summary>時差を持つ日時の型。地域の時刻に直すと、夏時間の切り替わりで順番が入れ替わることがある。</summary>
    public static bool HasOffset(string? dbType)
        => BaseOf(dbType) is "datetimeoffset" or "timestamptz" or "timestampltz" or "timestamp with time zone"
            or "timestamp with local time zone";

    /// <summary>長さに足りない分を空白で埋める型。</summary>
    public static bool IsFixedText(string? dbType) => BaseOf(dbType) is { } name && FixedText.Contains(name);

    /// <summary>分からない場合は文字とみなす。</summary>
    public static bool IsText(string? dbType)
        => BaseOf(dbType) is not { } name || Text.Contains(name) || FixedText.Contains(name);
}
