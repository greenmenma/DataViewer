using System.Globalization;
using System.Text.RegularExpressions;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Filtering;

/// <summary>保存する前に、条件の形を確かめる。</summary>
public static partial class FilterValidator
{
    public const int MaxDepth = 5;
    public const int MaxConditions = 100;
    public const int MaxValues = 500;
    public const int MaxTotalValues = 2_000;

    private const int MaxTextLength = 1_000;

    private static readonly HashSet<FilterOperator> OrderedOperators =
    [
        FilterOperator.Eq, FilterOperator.Ne, FilterOperator.IsNull, FilterOperator.IsNotNull, FilterOperator.In,
        FilterOperator.Gte, FilterOperator.Lte, FilterOperator.Gt, FilterOperator.Lt, FilterOperator.Between,
    ];

    private static readonly HashSet<FilterOperator> DateOperators =
    [
        .. OrderedOperators, FilterOperator.Today, FilterOperator.ThisWeek, FilterOperator.ThisMonth,
        FilterOperator.LastDays, FilterOperator.NextDays,
    ];

    private static readonly HashSet<FilterOperator> BooleanOperators =
        [FilterOperator.Eq, FilterOperator.IsNull, FilterOperator.IsNotNull];

    private static readonly HashSet<FilterOperator> TextOperators =
    [
        FilterOperator.Eq, FilterOperator.Ne, FilterOperator.IsNull, FilterOperator.IsNotNull, FilterOperator.In,
        FilterOperator.Contains, FilterOperator.NotContains, FilterOperator.StartsWith, FilterOperator.NotStartsWith,
        FilterOperator.EndsWith, FilterOperator.NotEndsWith,
    ];

    /// <summary>その型の列で使える比較。</summary>
    public static IReadOnlySet<FilterOperator> OperatorsOf(ColumnType type) => type switch
    {
        ColumnType.Text => TextOperators,
        ColumnType.Number => OrderedOperators,
        ColumnType.Boolean => BooleanOperators,
        _ => DateOperators,
    };

    /// <summary>文字の列だけを対象にした条件を確かめる。</summary>
    /// <returns>誤りの説明。なければ空。</returns>
    public static IReadOnlyList<string> ValidateText(FilterNode node, IEnumerable<string> columns)
    {
        var known = columns.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Validate(node, x => known.Contains(x) ? new ScreenColumn(x, x, ColumnType.Text) : null);
    }

    /// <summary>検索画面の列の型に合うかを確かめる。</summary>
    /// <returns>誤りの説明。なければ空。</returns>
    public static IReadOnlyList<string> Validate(FilterNode node, IReadOnlyList<ScreenColumn> columns)
        => Validate(node, x => columns.FirstOrDefault(c => c.Name == x && c.Filterable));

    /// <summary>条件が使っている列の名前。</summary>
    public static IEnumerable<string> ColumnsOf(FilterNode node)
        => node is FilterGroup group ? group.Items.SelectMany(ColumnsOf) : [((FilterCondition)node).Column];

    private static List<string> Validate(FilterNode node, Func<string, ScreenColumn?> find)
    {
        var errors = new List<string>();
        var (conditions, values) = (0, 0);
        Visit(node, 0);
        if (conditions > MaxConditions)
        {
            errors.Add($"条件は {MaxConditions} 個までにしてください。");
        }

        if (values > MaxTotalValues)
        {
            errors.Add($"条件の値は、全部で {MaxTotalValues:#,##0} 個までにしてください。");
        }

        return errors.Distinct().ToList();

        void Visit(FilterNode current, int depth)
        {
            if (current is FilterGroup group)
            {
                if (depth >= MaxDepth)
                {
                    errors.Add($"条件の入れ子は {MaxDepth} 段までにしてください。");
                    return;
                }

                foreach (var item in group.Items)
                {
                    Visit(item, depth + 1);
                }
            }
            else if (current is FilterCondition condition)
            {
                conditions++;
                values += condition.Values.Count;
                if (Check(condition, find(condition.Column)) is { } error)
                {
                    errors.Add(error);
                }
            }
        }
    }

    private static string? Check(FilterCondition condition, ScreenColumn? column)
    {
        if (column is null)
        {
            return condition.Column.Length == 0
                ? "条件の項目を選んでください。"
                : $"「{condition.Column}」という項目はありません。";
        }

        var values = condition.Values;
        if (!OperatorsOf(column.Type).Contains(condition.Operator))
        {
            return column.Type == ColumnType.Text
                ? "文字には使えない比較があります。"
                : $"「{column.Label}」では使えない比較です。";
        }

        switch (condition.Operator)
        {
            case FilterOperator.IsNull or FilterOperator.IsNotNull or FilterOperator.Today or FilterOperator.ThisWeek or FilterOperator.ThisMonth:
                return null;
            case FilterOperator.LastDays or FilterOperator.NextDays:
                return values.Count == 1 && int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out var days)
                    && days is >= 1 and <= 3_650
                    ? null
                    : $"「{column.Label}」の日数は 1〜3650 で入力してください。";
        }

        if (values.Count == 0 || values.Any(x => x.Length == 0) || (condition.Operator == FilterOperator.Between && values.Count < 2))
        {
            return "条件の値を入力してください。";
        }

        if (values.Count > MaxValues)
        {
            return $"「いずれか」の値は {MaxValues} 個までにしてください。";
        }

        if (values.Count > (condition.Operator switch { FilterOperator.In => MaxValues, FilterOperator.Between => 2, _ => 1 }))
        {
            return $"「{column.Label}」の条件の値が多すぎます。";
        }

        if (values.Any(x => !IsValue(column.Type, x)))
        {
            return column.Type switch
            {
                ColumnType.Number => $"「{column.Label}」には、38 桁までの数値を入力してください。",
                ColumnType.Text => $"「{column.Label}」の値は {MaxTextLength:#,##0} 文字までにしてください。",
                ColumnType.Boolean => $"「{column.Label}」は、はい・いいえから選んでください。",
                _ => $"「{column.Label}」には、1753 年から 9998 年までの正しい日付を入力してください。",
            };
        }

        return condition.Operator == FilterOperator.Between && IsReversed(column.Type, values[0], values[1])
            ? $"「{column.Label}」の範囲は、小さい値から順に入力してください。"
            : null;
    }

    private static bool IsValue(ColumnType type, string value) => type switch
    {
        ColumnType.Text => value.Length <= MaxTextLength,
        ColumnType.Number => Number().IsMatch(value) && value.Count(char.IsAsciiDigit) <= 38,
        ColumnType.Boolean => value is "true" or "false",
        _ => FilterRange.Parse(value) is not null,
    };

    private static bool IsReversed(ColumnType type, string from, string to)
        => type == ColumnType.Number
            ? Scaled(from) > Scaled(to)
            : FilterRange.Parse(from)!.From > FilterRange.Parse(to)!.From;

    /// <summary>38 桁を誤差なく比べられるよう、小数点以下を 38 桁にそろえた整数にする。</summary>
    private static System.Numerics.BigInteger Scaled(string number)
    {
        var parts = number.Split('.');
        var fraction = parts.Length > 1 ? parts[1] : "";
        return System.Numerics.BigInteger.Parse(parts[0] + fraction.PadRight(38, '0'), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"^-?[0-9]+(\.[0-9]+)?\z")]
    private static partial Regex Number();
}
