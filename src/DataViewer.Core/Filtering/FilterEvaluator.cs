namespace DataViewer.Core.Filtering;

/// <summary>メモリ上の文字の値に、条件を当てはめる。大文字と小文字は区別しない。</summary>
public static class FilterEvaluator
{
    /// <summary>条件が 1 つもなければ true を返す。</summary>
    public static bool Matches(FilterNode node, IReadOnlyDictionary<string, string?> values)
    {
        switch (node)
        {
            case FilterGroup group:
                var items = group.Items.Where(x => !x.IsEmpty).ToList();
                return items.Count == 0
                    || (group.Op == FilterOp.And
                        ? items.All(x => Matches(x, values))
                        : items.Any(x => Matches(x, values)));
            case FilterCondition condition:
                return Matches(condition, values.GetValueOrDefault(condition.Column));
            default:
                throw new NotSupportedException(node.GetType().Name);
        }
    }

    private static bool Matches(FilterCondition condition, string? value)
    {
        var first = condition.Values.Count > 0 ? condition.Values[0] : "";
        var isEmpty = string.IsNullOrEmpty(value);
        var text = value ?? "";
        const StringComparison ignoreCase = StringComparison.OrdinalIgnoreCase;
        return condition.Operator switch
        {
            FilterOperator.IsNull => isEmpty,
            FilterOperator.IsNotNull => !isEmpty,
            FilterOperator.Eq => !isEmpty && text.Equals(first, ignoreCase),
            FilterOperator.In => !isEmpty && condition.Values.Contains(text, StringComparer.OrdinalIgnoreCase),
            FilterOperator.Contains => !isEmpty && text.Contains(first, ignoreCase),
            FilterOperator.StartsWith => !isEmpty && text.StartsWith(first, ignoreCase),
            FilterOperator.EndsWith => !isEmpty && text.EndsWith(first, ignoreCase),
            // 否定の条件には、値がない場合も含める
            FilterOperator.Ne => isEmpty || !text.Equals(first, ignoreCase),
            FilterOperator.NotContains => isEmpty || !text.Contains(first, ignoreCase),
            FilterOperator.NotStartsWith => isEmpty || !text.StartsWith(first, ignoreCase),
            FilterOperator.NotEndsWith => isEmpty || !text.EndsWith(first, ignoreCase),
            _ => throw new NotSupportedException($"文字には使えない比較です：{condition.Operator}"),
        };
    }
}
