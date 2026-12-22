namespace DataViewer.Core.Filtering;

/// <summary>保存する前に、条件の形を確かめる。</summary>
public static class FilterValidator
{
    public const int MaxDepth = 5;
    public const int MaxConditions = 100;
    public const int MaxValues = 500;

    private static readonly HashSet<FilterOperator> TextOperators =
    [
        FilterOperator.Eq, FilterOperator.Ne, FilterOperator.IsNull, FilterOperator.IsNotNull, FilterOperator.In,
        FilterOperator.Contains, FilterOperator.NotContains, FilterOperator.StartsWith, FilterOperator.NotStartsWith,
        FilterOperator.EndsWith, FilterOperator.NotEndsWith,
    ];

    /// <summary>文字の列だけを対象にした条件を確かめる。</summary>
    /// <returns>誤りの説明。なければ空。</returns>
    public static IReadOnlyList<string> ValidateText(FilterNode node, IEnumerable<string> columns)
    {
        var known = columns.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        var count = 0;
        Visit(node, 0);
        if (count > MaxConditions)
        {
            errors.Add($"条件は {MaxConditions} 個までにしてください。");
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
                count++;
                if (!known.Contains(condition.Column))
                {
                    errors.Add(condition.Column.Length == 0
                        ? "条件の項目を選んでください。"
                        : $"「{condition.Column}」という項目はありません。");
                }

                if (!TextOperators.Contains(condition.Operator))
                {
                    errors.Add("文字には使えない比較があります。");
                }

                var needsValue = condition.Operator is not (FilterOperator.IsNull or FilterOperator.IsNotNull);
                if (needsValue && (condition.Values.Count == 0 || condition.Values.Any(x => x.Length == 0)))
                {
                    errors.Add("条件の値を入力してください。");
                }

                if (condition.Values.Count > MaxValues)
                {
                    errors.Add($"「いずれか」の値は {MaxValues} 個までにしてください。");
                }
            }
        }
    }
}
