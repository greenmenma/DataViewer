namespace DataViewer.Core.Identity;

public static class UserIdNormalizer
{
    /// <exception cref="ArgumentException">変換した結果が空になる。</exception>
    public static string Normalize(string raw, UserIdRule rule)
    {
        var id = raw.Trim();
        if (rule.StripDomain)
        {
            id = id[(id.LastIndexOf('\\') + 1)..];
        }

        if (rule.StripUpnSuffix && id.IndexOf('@') is >= 0 and var at)
        {
            id = id[..at];
        }

        id = rule.Casing switch
        {
            UserIdCasing.Upper => id.ToUpperInvariant(),
            UserIdCasing.Lower => id.ToLowerInvariant(),
            _ => id,
        };
        return id.Length > 0
            ? id
            : throw new ArgumentException("ログイン名からユーザー ID を取り出せません。", nameof(raw));
    }
}
