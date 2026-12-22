namespace DataViewer.Core.Queries;

/// <summary>設定画面で入力した SQL を確かめる。</summary>
public static class SqlInput
{
    /// <param name="allowed">使えるパラメーターの名前。</param>
    /// <param name="requiredAny">このうち 1 つ以上を使う必要がある。空なら、使わなくてもよい。</param>
    /// <returns>誤りの説明。なければ null。</returns>
    public static string? Validate(
        string? sql, DatabaseProvider provider, IReadOnlyCollection<string> allowed, IReadOnlyCollection<string> requiredAny)
    {
        SqlTemplate template;
        try
        {
            template = SqlTemplate.Parse(sql ?? "", provider);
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

        return requiredAny.Count > 0 && !requiredAny.Any(template.ParameterNames.Contains)
            ? $"利用者を絞り込む条件がありません。{string.Join("、", requiredAny.Select(x => ":" + x))} {(requiredAny.Count > 1 ? "のどれか" : "")}を使ってください。"
            : null;
    }
}
