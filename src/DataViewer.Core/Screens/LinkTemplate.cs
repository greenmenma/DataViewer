using System.Text.RegularExpressions;

namespace DataViewer.Core.Screens;

/// <summary>列のリンクの URL。「{列名}」の部分を、画面側で行の値に置き換える。</summary>
public static partial class LinkTemplate
{
    private const int MaxLength = 2_000;

    /// <summary>置き換えに使う列の名前。</summary>
    public static IReadOnlyList<string> ColumnsOf(string url)
        => [.. Placeholder().Matches(url).Select(x => x.Groups[1].Value).Distinct(StringComparer.Ordinal)];

    /// <returns>誤りの説明。なければ null。</returns>
    public static string? Validate(string url, IReadOnlySet<string> columns)
    {
        if (url.Length is 0 or > MaxLength || url.Any(char.IsControl))
        {
            return $"リンクの URL は 1〜{MaxLength:#,##0} 文字で入力してください。";
        }

        if (ColumnsOf(url).FirstOrDefault(x => !columns.Contains(x)) is { } missing)
        {
            return $"リンクの URL の「{{{missing}}}」に当てはまる列がありません。";
        }

        // 値そのものが URL の列。開くときに、画面側で http か https かを確かめる
        if (WholeValue().IsMatch(url))
        {
            return null;
        }

        // 値で行き先のサーバーが変わると、データ次第で外部へ誘導できてしまう
        return Start().IsMatch(url)
            ? null
            : "リンクの URL は、「https://サーバー名/…」か「/」で始めるか、「{列名}」だけにしてください。サーバー名の部分に「{列名}」は使えません。";
    }

    [GeneratedRegex(@"\{([^{}]+)\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"^\{[^{}]+\}\z")]
    private static partial Regex WholeValue();

    [GeneratedRegex(@"^(https?://[^/{}\s\\?#]+([/?#]|\z)|/(?![/\\{]))", RegexOptions.IgnoreCase)]
    private static partial Regex Start();
}
