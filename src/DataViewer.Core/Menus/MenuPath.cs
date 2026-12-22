using System.Text;

namespace DataViewer.Core.Menus;

/// <summary>管理者が決める画面の URL の規則。</summary>
public static class MenuPath
{
    public const string Root = "/";

    private const int MaxLength = 200;
    private const int MaxSegmentLength = 50;

    // 「.」を含む URL は、サーバーがファイルと見なすため再読み込みで開けない
    private const string ForbiddenCharacters = ".%?#\\/:*\"<>|";

    private static readonly HashSet<string> Reserved =
        new(StringComparer.OrdinalIgnoreCase) { "admin", "api", "print", "assets", "signin-oidc" };

    /// <summary>末尾の「/」と、文字の合成の違いをそろえる。大文字と小文字は残す。</summary>
    public static string Normalize(string path)
    {
        var trimmed = path.Trim().TrimEnd('/').Normalize(NormalizationForm.FormC);
        return trimmed.Length == 0 && path.Contains('/') ? Root : trimmed;
    }

    /// <returns>誤りの説明。なければ null。</returns>
    public static string? Validate(string path)
    {
        if (!path.StartsWith('/') || path.Length == 1)
        {
            return "URL は「/sales」のように「/」で始めてください。";
        }

        if (path.Length > MaxLength)
        {
            return $"URL は {MaxLength} 文字以内で入力してください。";
        }

        var segments = path[1..].Split('/');
        if (segments.Any(x => x.Length is 0 or > MaxSegmentLength))
        {
            return $"URL の「/」と「/」の間は 1〜{MaxSegmentLength} 文字で入力してください。";
        }

        if (segments.Any(x => x.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || ForbiddenCharacters.Contains(c))))
        {
            return "URL に、空白と「. % ? # \\ : * \" < > |」は使えません。";
        }

        return Reserved.Contains(segments[0])
            ? $"「/{segments[0]}」で始まる URL は、システムが使うため登録できません。"
            : null;
    }
}
