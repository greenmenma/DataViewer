using DataViewer.Core.Queries;

namespace DataViewer.Core.Screens;

/// <param name="Comment">DB の列に付けたコメント。列に反映するとき、表示名にする。</param>
/// <param name="IsSupported">画面に出せる型か。</param>
/// <param name="Sortable">並べ替えに向く型か。</param>
/// <param name="Filterable">検索条件に向く型か。</param>
public sealed record PreviewColumn(string Name, string DbType, ColumnType Type, bool IsSupported, bool Sortable, bool Filterable,
    string? Comment = null);

/// <summary>管理者が検索画面の定義を試しに実行した結果。</summary>
public sealed record ScreenPreview(
    IReadOnlyList<PreviewColumn> Columns,
    IReadOnlyList<IReadOnlyList<string?>> Rows,
    IReadOnlyList<string> SuggestedKeyColumns,
    IReadOnlyList<string> Warnings,
    string Sql,
    long ElapsedMilliseconds)
{
    public const int MaxRows = 50;

    private const int MaxTextLength = 200;

    private static readonly TimeSpan SlowLimit = TimeSpan.FromSeconds(5);

    public static ScreenPreview Create(
        ScreenConfig config, DatabaseProvider provider, ScreenResult result, string sql, TimeSpan elapsed,
        IReadOnlyDictionary<string, string>? comments = null)
    {
        var suggested = result.Columns.Where(x => x.IsKey).Select(x => x.Name).ToList();
        return new(
            [.. result.Columns.Select(x => Describe(provider, x) with { Comment = comments?.GetValueOrDefault(x.Name) })],
            [.. result.Rows.Select(row => row.Select(Shorten).ToArray())],
            suggested.Count > 0 && KeyProblem(result, suggested) is null ? suggested : [],
            [.. FindWarnings(config, provider, result, elapsed)],
            sql,
            (long)elapsed.TotalMilliseconds);
    }

    private static string? Shorten(string? value) => value?.Length > MaxTextLength ? value[..MaxTextLength] + "…" : value;

    private static IEnumerable<string> FindWarnings(
        ScreenConfig config, DatabaseProvider provider, ScreenResult result, TimeSpan elapsed)
    {
        var keys = config.Source.KeyColumns;
        if (keys.Count == 0)
        {
            yield return "行を一意にする列がありません。スクロールで続きを読むときに、行が抜けたり重複したりすることがあります。";
        }
        else if (KeyProblem(result, keys) is { } problem)
        {
            yield return problem;
        }

        if (config.Source.Mode == SourceMode.Sql && SqlTemplate.Parse(config.Source.Sql, provider).HasOrderBy)
        {
            yield return "SQL の ORDER BY は一覧の並び順に使われません。削除して、「初期の並び順」で指定してください。";
        }

        foreach (var name in result.Columns.GroupBy(x => x.Name).Where(x => x.Count() > 1).Select(x => x.Key))
        {
            yield return $"列「{name}」が重複しています。SQL で別の名前を付けてください。";
        }

        if (elapsed >= SlowLimit)
        {
            yield return FormattableString.Invariant($"結果が返るまでに {elapsed.TotalSeconds:0.0} 秒かかりました。SQL や索引を見直してください。");
        }
    }

    /// <summary>行を一意にする列として使えない理由。</summary>
    private static string? KeyProblem(ScreenResult result, IReadOnlyList<string> keys)
    {
        var names = result.Columns.Select(x => x.Name).ToList();
        if (keys.FirstOrDefault(x => !names.Contains(x)) is { } missing)
        {
            return $"行を一意にする列「{missing}」が、結果にありません。";
        }

        var indexes = keys.Select(x => names.IndexOf(x)).ToList();
        var values = result.Rows.Select(row => indexes.Select(i => row[i]).ToArray()).ToList();
        if (values.Any(x => x.Contains(null)))
        {
            return "行を一意にする列に、値が空の行があります。行が抜けることがあるため、別の列を選んでください。";
        }

        return values.DistinctBy(x => string.Join('\0', x)).Count() < values.Count
            ? "行を一意にする列の値が重複しています。行が抜けることがあるため、列を加えるか選び直してください。"
            : null;
    }

    private static PreviewColumn Describe(DatabaseProvider provider, ScreenResultColumn column)
    {
        var name = DbTypeName.BaseOf(column.DbType)!.Replace("_", "", StringComparison.Ordinal);
        var (type, isSupported, canSearch) = name switch
        {
            // SQL Server の timestamp は、日時ではなく更新のたびに変わるバイナリ
            "timestamp" or "rowversion" when provider == DatabaseProvider.SqlServer => (ColumnType.Text, false, false),
            "binary" or "varbinary" or "image" or "blob" or "raw" or "long raw" or "longraw" or "bfile" or "bytea"
                or "geography" or "geometry" or "hierarchyid" => (ColumnType.Text, false, false),
            "tinyint" or "smallint" or "int" or "integer" or "bigint" or "decimal" or "numeric" or "number" or "money"
                or "smallmoney" or "float" or "real" or "double precision" or "double" or "single" or "binaryfloat"
                or "binarydouble" or "byte" or "int16" or "int32" or "int64" => (ColumnType.Number, true, true),
            "date" when provider == DatabaseProvider.Oracle => (ColumnType.DateTime, true, true),
            "date" => (ColumnType.Date, true, true),
            "datetime" or "datetime2" or "smalldatetime" or "datetimeoffset" or "timestamp" or "timestamptz" or "timestampltz"
                or "timestamp without time zone" or "timestamp with time zone" or "timestamp with local time zone"
                => (ColumnType.DateTime, true, true),
            "bit" when provider == DatabaseProvider.SqlServer => (ColumnType.Boolean, true, true),
            "boolean" or "bool" => (ColumnType.Boolean, true, true),
            // PostgreSQL の text は、ほかの文字の型と同じように扱える
            "text" when provider == DatabaseProvider.PostgreSql => (ColumnType.Text, true, true),
            "text" or "ntext" or "clob" or "nclob" or "long" => (ColumnType.Text, true, false),
            "uniqueidentifier" or "uuid" => (ColumnType.Text, true, true),
            _ => (ColumnType.Text, true, DbTypeName.IsText(column.DbType) && !(provider == DatabaseProvider.SqlServer && column.IsLong)),
        };
        if (column.DbType.EndsWith("[]", StringComparison.Ordinal))
        {
            (type, isSupported, canSearch) = (ColumnType.Text, true, false);
        }

        return new(column.Name, column.DbType, type, isSupported, canSearch, canSearch);
    }
}
