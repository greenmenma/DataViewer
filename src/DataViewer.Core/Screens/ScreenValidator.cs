using System.Text.RegularExpressions;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Editing;
using DataViewer.Core.Menus;
using DataViewer.Core.Queries;

namespace DataViewer.Core.Screens;

/// <summary>検索画面の入力内容と、ほかの設定との関係を確かめる。</summary>
public sealed partial class ScreenValidator : IConfigValidator
{
    public const int MaxColumns = 300;
    public const int MaxSortKeys = 5;

    public const int MinPageSize = 10;

    public const int MaxPageSize = 500;

    /// <summary>新しい検索画面の 1 ページの行数。システムの設定で変えられる。</summary>
    public const int DefaultPageSize = 100;

    public const int MinTimeoutSeconds = 1;

    public const int MaxTimeoutSeconds = 300;

    /// <summary>新しい検索画面の制限時間。システムの設定で変えられる。</summary>
    public const int DefaultTimeoutSeconds = 30;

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
            .Concat(ColumnErrors(screen, provider, snapshot))
            .Concat(RestrictionErrors(screen.Restrictions, columns, provider))
            .Concat(EditErrors(screen, columns, provider))
            .Concat(GanttErrors(screen)))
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

        if (screen.Paging.PageSize is < MinPageSize or > MaxPageSize)
        {
            yield return new("paging.pageSize", $"1 ページの行数は {MinPageSize}〜{MaxPageSize} で入力してください。");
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

            for (var i = 0; i < screen.Columns.Count; i++)
            {
                if (screen.Columns[i].Display is { Source: DisplaySource.Sql, ConnectionId: { } other }
                    && after.Find<ConnectionConfig>(ConfigType.Connection, other) is null)
                {
                    yield return new($"columns[{i}].display", $"検索画面「{screen.Name}」の、表示の置き換えに使う接続を選んでください。");
                }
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

        if (source.TimeoutSeconds is < MinTimeoutSeconds or > MaxTimeoutSeconds)
        {
            yield return new("source.timeoutSeconds", $"制限時間は {MinTimeoutSeconds}〜{MaxTimeoutSeconds} 秒で入力してください。");
        }

        if (source.KeyColumns.Any(x => !columns.Contains(x)))
        {
            yield return new("source.keyColumns", "行を一意にする列に、一覧にない列が含まれています。");
        }
    }

    private static IEnumerable<ConfigError> ColumnErrors(ScreenConfig screen, DatabaseProvider provider, ConfigSnapshot snapshot)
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

            if (column.Display is { } display && DisplayError(display, screen.ConnectionId, snapshot) is { } displayError)
            {
                yield return new($"columns[{i}].display", displayError);
            }

            if (column.Link is { } link && LinkTemplate.Validate(link.Url, screen.Columns.Select(x => x.Name).ToHashSet(StringComparer.Ordinal)) is { } linkError)
            {
                yield return new($"columns[{i}].link", linkError);
            }

            if (column.Validation is { } validation && ValidationError(column.Type, validation) is { } rule)
            {
                yield return new($"columns[{i}].validation", rule);
            }
        }
    }

    private static string? DisplayError(ColumnDisplay display, string screenConnectionId, ConfigSnapshot snapshot)
        => !Enum.IsDefined(display.Source) ? "表示の置き換え方を選んでください。"
            : display.Source != DisplaySource.Sql ? null
            : SqlInput.Validate(
                display.Sql ?? "", snapshot.ProviderOf(display.ConnectionId ?? screenConnectionId), UserAttributes.SqlParameters, []);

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

    private static IEnumerable<ConfigError> GanttErrors(ScreenConfig screen)
    {
        var gantt = screen.Gantt;
        var types = screen.Columns.GroupBy(x => x.Name, StringComparer.Ordinal).ToDictionary(x => x.Key, x => x.First().Type, StringComparer.Ordinal);
        bool IsDate(string name) => types.TryGetValue(name, out var type) && type is ColumnType.Date or ColumnType.DateTime;
        const string NotDate = "日付か日時の列を選んでください。";
        const string NoColor = "色を選んでください。";

        if (gantt.Enabled && gantt.Bars.Count == 0 && gantt.Milestones.Count == 0)
        {
            yield return new("gantt.enabled", "線かマイルストーンを 1 つ以上設定してください。");
        }

        if (gantt.Bars.Count > GanttConfig.MaxItems)
        {
            yield return new("gantt.bars", $"線は {GanttConfig.MaxItems} 個までです。");
        }

        if (gantt.Milestones.Count > GanttConfig.MaxItems)
        {
            yield return new("gantt.milestones", $"マイルストーンは {GanttConfig.MaxItems} 個までです。");
        }

        IEnumerable<ConfigError> Common(string field, string color, IReadOnlyList<GanttColorRule> rules)
        {
            if (!GanttConfig.Colors.Contains(color))
            {
                yield return new($"{field}.color", NoColor);
            }

            if (rules.Count > GanttConfig.MaxRules)
            {
                yield return new($"{field}.colorRules", $"色の決まりは {GanttConfig.MaxRules} 個までです。");
            }

            foreach (var (rule, i) in rules.Select((x, i) => (x, i)))
            {
                if (!types.ContainsKey(rule.Column))
                {
                    yield return new($"{field}.colorRules[{i}].column", "列を選んでください。");
                }

                if (!GanttConfig.Colors.Contains(rule.Color))
                {
                    yield return new($"{field}.colorRules[{i}].color", NoColor);
                }
            }
        }

        foreach (var (bar, i) in gantt.Bars.Select((x, i) => (x, i)))
        {
            var field = $"gantt.bars[{i}]";
            if (!IsDate(bar.Start))
            {
                yield return new($"{field}.start", NotDate);
            }

            if (!IsDate(bar.End))
            {
                yield return new($"{field}.end", NotDate);
            }
            else if (bar.End == bar.Start)
            {
                yield return new($"{field}.end", "開始と終了には別の列を選んでください。");
            }

            if (bar.Label is { } label && !types.ContainsKey(label))
            {
                yield return new($"{field}.label", "列を選んでください。");
            }

            foreach (var error in Common(field, bar.Color, bar.ColorRules))
            {
                yield return error;
            }
        }

        foreach (var (milestone, i) in gantt.Milestones.Select((x, i) => (x, i)))
        {
            var field = $"gantt.milestones[{i}]";
            if (!IsDate(milestone.Date))
            {
                yield return new($"{field}.date", NotDate);
            }

            foreach (var error in Common(field, milestone.Color, milestone.ColorRules))
            {
                yield return error;
            }
        }
    }

    private static IEnumerable<ConfigError> EditErrors(ScreenConfig screen, HashSet<string> columns, DatabaseProvider provider)
    {
        var edit = screen.Edit;
        if (edit.Enabled && screen.Source.KeyColumns.Count == 0)
        {
            yield return new("edit.enabled", "編集を許可するには、行を一意にする列を選んでください。");
        }

        if (edit.Enabled && edit.Mode == UpdateMode.Table && (string.IsNullOrWhiteSpace(edit.Table?.Name) || edit.Table.Name.Length > 128))
        {
            yield return new("edit.table", "更新先の表を選んでください。");
        }

        // 新しい値は「:列名」、元の値は「:old_列名」で受け取る
        string[] allowed = [.. UserAttributes.SqlParameters, .. columns, .. columns.Select(x => "old_" + x)];
        foreach (var (field, sql, part, required) in new[]
        {
            ("edit.updateSql", edit.UpdateSql, SqlPart.Update, true),
            ("edit.insertSql", edit.InsertSql, SqlPart.Insert, edit.AllowInsert),
            ("edit.deleteSql", edit.DeleteSql, SqlPart.Delete, edit.AllowDelete),
        })
        {
            if (string.IsNullOrWhiteSpace(sql))
            {
                if (edit.Enabled && edit.Mode == UpdateMode.Sql && required)
                {
                    yield return new(field, part switch
                    {
                        SqlPart.Update => "変更の SQL を入力してください。",
                        SqlPart.Insert => "追加の SQL を入力してください。",
                        _ => "削除の SQL を入力してください。",
                    });
                }
            }
            else if (SqlInput.ValidatePart(sql, provider, part, allowed) is { } message)
            {
                yield return new(field, message);
            }
            else if (SqlTemplate.Parse(sql, provider, part).ParameterNames
                .FirstOrDefault(x => columns.Contains(x, StringComparer.OrdinalIgnoreCase)
                    && UserAttributes.SqlParameters.Contains(x, StringComparer.OrdinalIgnoreCase)) is { } both)
            {
                // 列の値と本人の情報のどちらを渡すかが分からず、取り違えると別の行を変えてしまう
                yield return new(field,
                    $"「:{both}」は、列の名前と本人の情報（:{UserAttributes.SqlParameters.First(x => x.Equals(both, StringComparison.OrdinalIgnoreCase))}）の両方に当たるため使えません。"
                    + $"列の元の値は「:old_{both}」で受け取るか、一覧の SQL で列に別の名前を付けてください。");
            }
        }

        if (edit.VersionColumn is { } version && !columns.Contains(version))
        {
            yield return new("edit.versionColumn", "競合の確認に使う列に、一覧にない列を選んでいます。");
        }
    }

    private static string? ValidationError(ColumnType type, ColumnValidation rule)
    {
        if (rule.MaxLength is < 1 or > 100_000)
        {
            return "最大文字数は 1〜100000 で入力してください。";
        }

        if (rule.Min is null && rule.Max is null)
        {
            return null;
        }

        if (type is not (ColumnType.Number or ColumnType.Date or ColumnType.DateTime))
        {
            return "最小と最大は、数値と日付の列だけで指定できます。";
        }

        if (new[] { rule.Min, rule.Max }.OfType<string>().Any(x => EditValue.FormatError(type, x) is not null))
        {
            return type == ColumnType.Number ? "最小と最大は数値で入力してください。" : "最小と最大は「2026-01-31」の形で入力してください。";
        }

        return rule.Min is { } min && rule.Max is { } max && EditValue.Compare(type, min, max) > 0
            ? "最小は最大以下にしてください。"
            : null;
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
