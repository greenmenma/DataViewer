using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Editing;

/// <summary>検索の定義と列の元の情報から、更新方法を決める。DB には接続しない。</summary>
public static class UpdatePlanner
{
    private const string NoKey = "行を一意にする列を選んでください。";

    /// <summary>自動で判定するとき、一覧の列の元になっている表。1 つに決まらなければ null。</summary>
    /// <param name="described">管理者の SQL を包まずに読んだときの列の情報（<see cref="IScreenDatabase.DescribeAsync"/>）。</param>
    public static TargetTable? FindTarget(ScreenConfig config, IReadOnlyList<ScreenResultColumn> described)
        => config.Edit.Mode switch
        {
            UpdateMode.Table => config.Edit.Table,
            UpdateMode.Sql => null,
            _ => SourceTables(config, described) is [var only] ? only : null,
        };

    /// <param name="table">更新先の表の情報。見つからなかったときは null。</param>
    public static UpdatePlan Plan(ScreenConfig config, IReadOnlyList<ScreenResultColumn> described, TableInfo? table)
    {
        var keys = config.Source.KeyColumns;
        var reasons = new List<string>();
        if (keys.Count == 0)
        {
            reasons.Add(NoKey);
        }

        if (config.Edit.Mode == UpdateMode.Sql)
        {
            var all = config.Columns.ToDictionary(x => x.Name, x => x.Name, StringComparer.Ordinal);
            return new(reasons.Count == 0, null, all, [.. keys], reasons);
        }

        var (target, map) = config.Edit.Mode == UpdateMode.Table
            ? (config.Edit.Table, MapByName(config, described, config.Edit.Table, table))
            : MapBySource(config, described, reasons);
        if (target is null)
        {
            return Fail(reasons);
        }

        if (table is null)
        {
            reasons.Add($"更新先の表「{NameOf(target)}」が見つかりません。");
            return Fail(reasons);
        }

        CheckPrimaryKey(target, table, keys, map, reasons);
        if (reasons.Count > 0)
        {
            return Fail(reasons);
        }

        var byName = described.ToDictionary(x => x.Name, StringComparer.Ordinal);
        var readOnly = map.Keys
            .Where(x => keys.Contains(x)
                || table.GeneratedColumns.Contains(map[x])
                || byName.TryGetValue(x, out var column) && (column.IsAutoIncrement || column.IsReadOnly || column.IsLong))
            .ToList();
        var generated = map.Keys
            .Where(x => table.GeneratedColumns.Contains(map[x]) || byName.TryGetValue(x, out var column) && (column.IsAutoIncrement || column.IsReadOnly))
            .ToList();
        return new(true, target, map, readOnly, [], generated);
    }

    private static UpdatePlan Fail(List<string> reasons) => new(false, null, new Dictionary<string, string>(), [], reasons);

    private static IReadOnlyList<TargetTable> SourceTables(ScreenConfig config, IReadOnlyList<ScreenResultColumn> described)
    {
        var names = config.Columns.Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
        return [.. described
            .Where(x => names.Contains(x.Name) && !string.IsNullOrEmpty(x.BaseTable))
            .Select(x => new TargetTable(string.IsNullOrEmpty(x.BaseSchema) ? null : x.BaseSchema, x.BaseTable!))
            .Distinct()];
    }

    private static (TargetTable?, Dictionary<string, string>) MapBySource(
        ScreenConfig config, IReadOnlyList<ScreenResultColumn> described, List<string> reasons)
    {
        var tables = SourceTables(config, described);
        if (tables.Count != 1)
        {
            reasons.Add(tables.Count == 0
                ? "元の表が分かる列がありません。更新先の表を指定してください。"
                : $"複数の表（{string.Join("、", tables.Select(NameOf))}）の列が含まれています。更新先の表を指定してください。");
            return (null, []);
        }

        var target = tables[0];
        var map = described
            .Where(x => config.Columns.Any(c => c.Name == x.Name) && new TargetTable(string.IsNullOrEmpty(x.BaseSchema) ? null : x.BaseSchema, x.BaseTable ?? "") == target)
            // SQL Server は、別名でなければ元の列名を返さない
            .ToDictionary(x => x.Name, x => string.IsNullOrEmpty(x.BaseColumn) ? x.Name : x.BaseColumn, StringComparer.Ordinal);
        return (target, map);
    }

    private static Dictionary<string, string> MapByName(
        ScreenConfig config, IReadOnlyList<ScreenResultColumn> described, TargetTable? target, TableInfo? table)
    {
        if (table is null || target is null)
        {
            return [];
        }

        // 結合した別の表から来た同じ名前の列（得意先の NAME と受注の NAME など）は、更新先の列として扱わない。
        // 元の表が分からない列と、更新先の表がどの列の元にもないとき（ビューから読むなど）は、名前で対応付ける
        bool IsTarget(ScreenResultColumn column)
            => column.BaseTable!.Equals(target.Name, StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrEmpty(column.BaseSchema) || string.IsNullOrEmpty(target.Schema)
                    || column.BaseSchema.Equals(target.Schema, StringComparison.OrdinalIgnoreCase));
        var known = described.Where(x => !string.IsNullOrEmpty(x.BaseTable)).ToList();
        var canTell = known.Any(IsTarget);
        // キーの列は外さない（1 対 1 で結合した表のキーは、等しい値で結んでいるため、更新先のキーとして使える）
        bool IsOtherTable(string name)
            => canTell && !config.Source.KeyColumns.Contains(name)
                && known.FirstOrDefault(x => x.Name == name) is { } column && !IsTarget(column);

        // 大文字と小文字の扱いが DB ごとに違うため、名前は区別せずに対応付け、表の側の書き方を使う
        return config.Columns
            .Where(x => !IsOtherTable(x.Name))
            .Select(x => (x.Name, Column: table.Columns.FirstOrDefault(c => c.Equals(x.Name, StringComparison.OrdinalIgnoreCase))))
            .Where(x => x.Column is not null)
            .ToDictionary(x => x.Name, x => x.Column!, StringComparer.Ordinal);
    }

    private static void CheckPrimaryKey(
        TargetTable target, TableInfo table, IReadOnlyList<string> keys, Dictionary<string, string> map, List<string> reasons)
    {
        if (table.PrimaryKey.Count == 0)
        {
            reasons.Add($"更新先の表「{NameOf(target)}」に主キーがありません。");
            return;
        }

        var mapped = map.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = table.PrimaryKey.Where(x => !mapped.Contains(x)).ToList();
        if (missing.Count > 0)
        {
            reasons.Add($"主キーの列（{string.Join("、", missing)}）が一覧に含まれていません。");
            return;
        }

        var keyColumns = keys.Where(map.ContainsKey).Select(x => map[x]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (keys.Count > 0 && (keyColumns.Count != keys.Count || !keyColumns.SetEquals(table.PrimaryKey)))
        {
            reasons.Add($"行を一意にする列が、表の主キー（{string.Join("、", table.PrimaryKey)}）と違います。");
        }
    }

    private static string NameOf(TargetTable table) => table.Schema is null ? table.Name : $"{table.Schema}.{table.Name}";
}
