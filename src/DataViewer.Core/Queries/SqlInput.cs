namespace DataViewer.Core.Queries;

/// <summary>設定画面で入力した SQL を確かめる。</summary>
public static class SqlInput
{
    /// <param name="allowed">使えるパラメーターの名前。</param>
    /// <param name="requiresParameter">パラメーターを 1 つ以上使う必要がある。</param>
    /// <returns>誤りの説明。なければ null。</returns>
    public static string? Validate(string? sql, IReadOnlyCollection<string> allowed, bool requiresParameter)
    {
        SqlTemplate template;
        try
        {
            template = SqlTemplate.Parse(sql ?? "");
        }
        catch (SqlTemplateException ex)
        {
            return ex.Message;
        }

        var usable = string.Join("、", allowed.Select(x => ":" + x));
        if (template.ParameterNames.FirstOrDefault(x => !allowed.Contains(x, StringComparer.OrdinalIgnoreCase)) is { } unknown)
        {
            return $"「:{unknown}」は使えません。使えるのは {usable} です。";
        }

        return requiresParameter && template.ParameterNames.Count == 0
            ? $"利用者を絞り込む条件がありません。{usable} のどれかを使ってください。"
            : null;
    }
}
