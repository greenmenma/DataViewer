using System.Text.RegularExpressions;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Queries;

namespace DataViewer.Core.Screens;

/// <summary>検索画面の入力内容と、ほかの設定との関係を確かめる。</summary>
public sealed partial class ScreenValidator : IConfigValidator
{
    public const int MaxColumns = 300;
    public const int MaxSortKeys = 5;

    /// <summary>接続先の DB の種類によって、SQL の検査が変わる。</summary>
    public static IEnumerable<ConfigError> ValidateInput(ScreenConfig screen, ConfigSnapshot snapshot)
    {
        if (screen.Name.Length is 0 or > 100)
        {
            yield return new("name", "名前は 1〜100 文字で入力してください。");
        }

        if (MenuPath.Validate(screen.Path) is { } path)
        {
            yield return new("path", path);
        }

        var provider = snapshot.ProviderOf(screen.ConnectionId);
        var columns = screen.Columns.Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var error in SourceErrors(screen.Source, columns, provider)
            .Concat(ColumnErrors(screen, provider))
            .Concat(RestrictionErrors(screen.Restrictions, columns, provider)))
        {
            yield return error;
        }

        if (screen.InitialSort.Count > MaxSortKeys)
        {
            yield return new("initialSort", $"初期ソートは {MaxSortKeys} 列までにしてください。");
        }
        else if (screen.InitialSort.Select(x => x.Column).Distinct().Count() < screen.InitialSort.Count)
        {
            yield return new("initialSort", "初期ソートに同じ列が重複しています。");
        }
        else if (screen.InitialSort.Any(x => !screen.Columns.Any(c => c.Name == x.Column && c.Sortable)))
        {
            yield return new("initialSort", "初期ソートには、並べ替えできる列を選んでください。");
        }

        if (screen.Paging.PageSize is < 10 or > 500)
        {
            yield return new("paging.pageSize", "1 ページの行数は 10〜500 で入力してください。");
        }
    }

    public IEnumerable<ConfigError> Validate(ConfigSnapshot after)
    {
        var screens = after.All<ScreenConfig>(ConfigType.Screen).ToDictionary(x => x.Key, x => x.Value.Value);
        var pages = after.All<MenuConfig>(ConfigType.Menu).Values
            .Where(x => x.Value.LinkType == MenuLinkType.Page).Select(x => x.Value.Target);
        var paths = screens.Values.Select(x => x.Path).ToList();
        var used = paths.GroupBy(x => x, StringComparer.OrdinalIgnoreCase).FirstOrDefault(x => x.Count() > 1)?.Key
            ?? paths.FirstOrDefault(x => pages.Contains(x, StringComparer.OrdinalIgnoreCase));
        if (used is not null)
        {
            yield return new("path", $"「{used}」は、すでに使われている URL です。");
        }

        foreach (var screen in screens.Values)
        {
            if (after.Find<ConnectionConfig>(ConfigType.Connection, screen.ConnectionId) is null)
            {
                yield return new("connectionId", $"検索画面「{screen.Name}」の接続を選んでください。");
            }

            for (var i = 0; i < screen.Restrictions.Count; i++)
            {
                if (after.Find<GroupConfig>(ConfigType.Group, screen.Restrictions[i].GroupId) is null)
                {
                    yield return new($"restrictions[{i}].groupId", $"検索画面「{screen.Name}」の制限のグループを選んでください。");
                }
            }
        }
    }

    private static IEnumerable<ConfigError> SourceErrors(ScreenSource source, HashSet<string> columns, DatabaseProvider provider)
    {
        if (source.Mode == SourceMode.Table)
        {
            if (string.IsNullOrWhiteSpace(source.Table) || source.Table.Length > 128 || source.Schema?.Length > 128)
            {
                yield return new("source.table", "表かビューを選んでください。");
            }
        }
        else
        {
            if (source.WithClause.Trim().Length > 0
                && SqlInput.ValidatePart(source.WithClause, provider, SqlPart.With, UserAttributes.SqlParameters) is { } with)
            {
                yield return new("source.withClause", with);
            }

            if (SqlInput.Validate(source.Sql, provider, UserAttributes.SqlParameters, [], allowFilter: true) is { } sql)
            {
                yield return new("source.sql", sql);
            }
            else if (provider == DatabaseProvider.SqlServer && SqlTemplate.Parse(source.Sql, provider).StartsWithClause)
            {
                yield return new("source.sql", "SQL Server では、WITH 句は専用の欄に書いてください。");
            }
        }

        if (source.TimeoutSeconds is < 1 or > 300)
        {
            yield return new("source.timeoutSeconds", "制限時間は 1〜300 秒で入力してください。");
        }

        if (source.KeyColumns.Any(x => !columns.Contains(x)))
        {
            yield return new("source.keyColumns", "行を一意にする列に、一覧にない列が含まれています。");
        }
    }

    private static IEnumerable<ConfigError> ColumnErrors(ScreenConfig screen, DatabaseProvider provider)
    {
        if (screen.Columns.Count is 0 or > MaxColumns)
        {
            yield return new("columns", $"列は 1〜{MaxColumns} 個にしてください。");
        }

        var hasMarker = HasMarker(screen.Source, provider);
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < screen.Columns.Count; i++)
        {
            var column = screen.Columns[i];
            if (column.Name.Length is 0 or > 128 || column.Name.Any(char.IsControl))
            {
                yield return new($"columns[{i}].name", "列名は 1〜128 文字で入力してください。");
            }
            else if (!names.Add(column.Name))
            {
                yield return new($"columns[{i}].name", $"列「{column.Name}」が重複しています。SQL で別の名前を付けてください。");
            }

            if (column.Label.Length is 0 or > 100)
            {
                yield return new($"columns[{i}].label", "表示名は 1〜100 文字で入力してください。");
            }

            if (column.Width is < 40 or > 1_000)
            {
                yield return new($"columns[{i}].width", "幅は 40〜1000 で入力してください。");
            }

            if (!string.IsNullOrEmpty(column.Format) && !IsFormat(column.Type, column.Format))
            {
                yield return new($"columns[{i}].format", column.Type switch
                {
                    ColumnType.Number => "書式は「#,##0」「0.00」「0.0%」の形で入力してください。",
                    ColumnType.Date or ColumnType.DateTime => "書式は「yyyy/MM/dd HH:mm」の形で入力してください。",
                    _ => "この型の列には書式を指定できません。",
                });
            }

            if (column.Aggregate is { } aggregate && !CanAggregate(column.Type, aggregate))
            {
                yield return new($"columns[{i}].aggregate", "この型の列では使えない集計です。");
            }

            if (ExpressionError(column, hasMarker, provider) is { } expression)
            {
                yield return new($"columns[{i}].filterExpression", expression);
            }

            if (column.Options is { } options && OptionsError(options, provider) is { } message)
            {
                yield return new($"columns[{i}].options", message);
            }
        }
    }

    private static IEnumerable<ConfigError> RestrictionErrors(
        IReadOnlyList<ScreenRestriction> restrictions, HashSet<string> columns, DatabaseProvider provider)
    {
        var groups = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < restrictions.Count; i++)
        {
            var item = restrictions[i];
            if (!groups.Add(item.GroupId))
            {
                yield return new($"restrictions[{i}].groupId", "同じグループの制限が重複しています。");
            }

            if (item.HiddenColumns.Any(x => !columns.Contains(x)))
            {
                yield return new($"restrictions[{i}].hiddenColumns", "見せない列に、一覧にない列が含まれています。");
            }

            if (item.ReadOnlyColumns.Any(x => !columns.Contains(x)))
            {
                yield return new($"restrictions[{i}].readOnlyColumns", "編集させない列に、一覧にない列が含まれています。");
            }

            if (!string.IsNullOrWhiteSpace(item.RowFilterSql)
                && SqlInput.ValidatePart(item.RowFilterSql, provider, SqlPart.Condition, UserAttributes.SqlParameters) is { } message)
            {
                yield return new($"restrictions[{i}].rowFilterSql", message);
            }
        }
    }

    private static bool HasMarker(ScreenSource source, DatabaseProvider provider)
    {
        try
        {
            return source.Mode == SourceMode.Sql && SqlTemplate.Parse(source.Sql, provider).HasFilterMarker;
        }
        catch (SqlTemplateException)
        {
            // SQL の誤りは別に伝える
            return false;
        }
    }

    private static string? ExpressionError(ScreenColumn column, bool hasMarker, DatabaseProvider provider)
    {
        var isEmpty = string.IsNullOrWhiteSpace(column.FilterExpression);
        if (!hasMarker)
        {
            return isEmpty ? null : "SQL に「{{filter}}」がないため、内側の列名は使われません。空にしてください。";
        }

        return isEmpty
            ? column.Filterable ? "SQL で「{{filter}}」を使うときは、内側の列名を入力してください。" : null
            : SqlInput.ValidatePart(column.FilterExpression, provider, SqlPart.Condition, []);
    }

    private static string? OptionsError(ColumnOptions options, DatabaseProvider provider)
    {
        var hasSql = !string.IsNullOrWhiteSpace(options.Sql);
        if (hasSql == options.Items.Count > 0)
        {
            return "選択肢は、一覧か SQL のどちらか一方を入力してください。";
        }

        return hasSql
            ? SqlInput.Validate(options.Sql, provider, UserAttributes.SqlParameters, [])
            : options.Items.Count > 1_000 ? "選択肢は 1,000 個までにしてください。"
            : options.Items.Select(x => x.Value).Distinct(StringComparer.Ordinal).Count() < options.Items.Count
                ? "選択肢の値が重複しています。"
                : null;
    }

    private static bool CanAggregate(ColumnType type, Aggregate aggregate) => aggregate switch
    {
        Aggregate.Count => true,
        Aggregate.Min or Aggregate.Max => type is ColumnType.Number or ColumnType.Date or ColumnType.DateTime,
        _ => type == ColumnType.Number,
    };

    private static bool IsFormat(ColumnType type, string format) => type switch
    {
        ColumnType.Number => NumberFormat().IsMatch(format),
        ColumnType.Date or ColumnType.DateTime => DateFormat().IsMatch(format) && format.Any(char.IsAsciiLetter),
        _ => false,
    };

    [GeneratedRegex(@"^(#,##0|0)(\.0{1,10})?%?\z")]
    private static partial Regex NumberFormat();

    [GeneratedRegex(@"^(yyyy|MM?|dd?|HH|mm|ss|[-/.: 年月日時分秒]){1,30}\z")]
    private static partial Regex DateFormat();
}
