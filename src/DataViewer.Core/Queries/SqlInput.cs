namespace DataViewer.Core.Queries;

/// <summary>設定画面で入力した SQL を確かめる。</summary>
public static class SqlInput
{
    /// <param name="allowed">使えるパラメーターの名前。</param>
    /// <param name="requiredAny">このうち 1 つ以上を使う必要がある。空なら、使わなくてもよい。</param>
    /// <param name="allowFilter">検索条件の目印を使える。</param>
    /// <returns>誤りの説明。なければ null。</returns>
    public static string? Validate(
        string? sql, DatabaseProvider provider, IReadOnlyCollection<string> allowed, IReadOnlyCollection<string> requiredAny,
        bool allowFilter = false)
        => Check(sql, provider, SqlPart.Query, allowed, allowFilter, out var template)
            ?? (requiredAny.Count > 0 && !requiredAny.Any(template!.ParameterNames.Contains)
                ? $"利用者を絞り込む条件がありません。{string.Join("、", requiredAny.Select(x => ":" + x))} {(requiredAny.Count > 1 ? "のどれか" : "")}を使ってください。"
                : null);

    /// <summary>条件や WITH 句など、SQL の一部を確かめる。</summary>
    /// <returns>誤りの説明。なければ null。</returns>
    public static string? ValidatePart(string? sql, DatabaseProvider provider, SqlPart part, IReadOnlyCollection<string> allowed)
        => Check(sql, provider, part, allowed, allowFilter: false, out _);

    private static string? Check(
        string? sql, DatabaseProvider provider, SqlPart part, IReadOnlyCollection<string> allowed, bool allowFilter,
        out SqlTemplate? template)
    {
        template = null;
        try
        {
            template = SqlTemplate.Parse(sql ?? "", provider, part);
        }
        catch (SqlTemplateException ex)
        {
            return ex.Message;
        }

        if (template.HasFilterMarker && !allowFilter)
        {
            return $"「{SqlTemplate.FilterMarker}」は、検索画面の SQL だけで使えます。";
        }

        return template.ParameterNames.FirstOrDefault(x => !allowed.Contains(x, StringComparer.OrdinalIgnoreCase)) is { } unknown
            ? $"「:{unknown}」は使えません。{(allowed.Count is 0 or > 10 ? "" : $"使えるのは {string.Join("、", allowed.Select(x => ":" + x))} です。")}"
            : null;
    }
}
