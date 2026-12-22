using System.Text;

namespace DataViewer.Core.Queries;

/// <summary>管理者が書いた SQL を受け付けられない理由。文言は画面にそのまま出す。</summary>
public sealed class SqlTemplateException(string message) : Exception(message);

/// <summary>
/// 管理者が書いた SELECT 文。<c>:userId</c> の形のパラメーターを、DB ごとの書き方に変換する。
/// 1 文かどうかの検査は誤りを防ぐためのもので、実際の防御は参照専用の DB アカウントで行う。
/// </summary>
public sealed class SqlTemplate
{
    // 「SELECT … INTO」や「WITH a AS (DELETE …)」も書き込みになる
    private static readonly HashSet<string> WriteKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "INSERT", "UPDATE", "DELETE", "MERGE", "INTO", "EXEC", "EXECUTE", "TRUNCATE", "DROP", "ALTER", "CREATE", "GRANT",
    };

    private readonly List<(string Text, bool IsParameter)> _parts;

    private SqlTemplate(List<(string Text, bool IsParameter)> parts)
    {
        _parts = parts;
        ParameterNames = parts.Where(x => x.IsParameter).Select(x => x.Text)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>使っているパラメーターの名前（先頭の「:」は含まない）。</summary>
    public IReadOnlySet<string> ParameterNames { get; }

    /// <exception cref="SqlTemplateException">SELECT 1 文ではない。</exception>
    public static SqlTemplate Parse(string sql)
    {
        // 文字列やコメントの中を空白に置き換えたもの。位置は元の SQL と一致する
        var masked = new StringBuilder(sql.Length);
        var parameters = new List<(int Start, int Length)>();
        var i = 0;
        while (i < sql.Length)
        {
            var end = SkipQuoted(sql, i);
            if (end > i)
            {
                masked.Append(' ', end - i);
                i = end;
            }
            else if (sql[i] == ':' && i + 1 < sql.Length && sql[i + 1] == ':')
            {
                masked.Append("  ");
                i += 2;
            }
            else if (sql[i] == ':' && i + 1 < sql.Length && IsNameStart(sql[i + 1]))
            {
                end = NameEnd(sql, i + 1);
                parameters.Add((i, end - i));
                masked.Append('?', end - i);
                i = end;
            }
            else
            {
                masked.Append(sql[i++]);
            }
        }

        var code = masked.ToString();
        var length = code.AsSpan().TrimEnd().Length;
        if (length > 0 && code[length - 1] == ';')
        {
            length = code.AsSpan(0, length - 1).TrimEnd().Length;
        }
        else
        {
            // 末尾のコメントを残す
            length = sql.Length;
        }

        Validate(code[..length]);

        var parts = new List<(string, bool)>();
        var position = sql.Length - sql.AsSpan().TrimStart().Length;
        foreach (var (start, size) in parameters)
        {
            parts.Add((sql[position..start], false));
            parts.Add((sql.Substring(start + 1, size - 1), true));
            position = start + size;
        }

        parts.Add((sql[position..length].TrimEnd(), false));
        return new SqlTemplate(parts);
    }

    /// <param name="parameterMarker">パラメーターの名前から、DB ごとの書き方を作る。</param>
    public string Render(Func<string, string> parameterMarker)
        => string.Concat(_parts.Select(x => x.IsParameter ? parameterMarker(x.Text) : x.Text));

    private static void Validate(string code)
    {
        if (code.Contains(';'))
        {
            throw new SqlTemplateException("SQL は 1 文だけにしてください。");
        }

        var isFirst = true;
        for (var i = 0; i < code.Length;)
        {
            if (!IsNameStart(code[i]))
            {
                i++;
                continue;
            }

            var end = NameEnd(code, i);
            var word = code[i..end];
            if (isFirst && !word.Equals("SELECT", StringComparison.OrdinalIgnoreCase)
                && !word.Equals("WITH", StringComparison.OrdinalIgnoreCase))
            {
                throw new SqlTemplateException("SELECT または WITH で始まる SQL を入力してください。");
            }

            isFirst = false;
            if (WriteKeywords.Contains(word) && (i == 0 || code[i - 1] != '.'))
            {
                throw new SqlTemplateException(
                    $"参照だけの SQL にしてください。「{word}」は使えません。列名の場合は引用符で囲んでください。");
            }

            i = end;
        }

        if (isFirst)
        {
            throw new SqlTemplateException("SQL を入力してください。");
        }
    }

    /// <summary>文字列、引用符付きの名前、コメントが始まる位置なら、その終わりを返す。違えば start を返す。</summary>
    private static int SkipQuoted(string sql, int start)
    {
        var next = start + 1 < sql.Length ? sql[start + 1] : '\0';
        switch (sql[start])
        {
            case '\'':
                return OracleQuoteEnd(sql, start)
                    ?? QuoteEnd(sql, start, '\'', allowBackslash: PrecedingWord(sql, start) is "e" or "E");
            case '"':
                return QuoteEnd(sql, start, '"');
            case '[':
                return QuoteEnd(sql, start, ']');
            case '-' when next == '-':
                var lineEnd = sql.IndexOf('\n', start);
                return lineEnd < 0 ? sql.Length : lineEnd;
            case '/' when next == '*':
                var commentEnd = sql.IndexOf("*/", start + 2, StringComparison.Ordinal);
                return commentEnd < 0 ? throw NotClosed("/*") : commentEnd + 2;
            case '$' when start == 0 || !IsNamePart(sql[start - 1]):
                return DollarQuoteEnd(sql, start);
            default:
                return start;
        }
    }

    private static int QuoteEnd(string sql, int start, char close, bool allowBackslash = false)
    {
        for (var i = start + 1; i < sql.Length; i++)
        {
            if (allowBackslash && sql[i] == '\\')
            {
                i++;
            }
            else if (sql[i] == close)
            {
                if (i + 1 < sql.Length && sql[i + 1] == close)
                {
                    i++;
                }
                else
                {
                    return i + 1;
                }
            }
        }

        throw NotClosed(sql[start].ToString());
    }

    /// <summary>Oracle の q'[ … ]' の形。</summary>
    private static int? OracleQuoteEnd(string sql, int start)
    {
        if (PrecedingWord(sql, start)?.ToUpperInvariant() is not ("Q" or "NQ") || start + 1 >= sql.Length)
        {
            return null;
        }

        var close = sql[start + 1] switch { '[' => ']', '(' => ')', '{' => '}', '<' => '>', var x => x };
        var end = sql.IndexOf($"{close}'", start + 2, StringComparison.Ordinal);
        return end < 0 ? throw NotClosed("q'") : end + 2;
    }

    /// <summary>PostgreSQL の $$ … $$ と $名前$ … $名前$ の形。</summary>
    private static int DollarQuoteEnd(string sql, int start)
    {
        var tagEnd = start + 1;
        while (tagEnd < sql.Length && (char.IsLetterOrDigit(sql[tagEnd]) || sql[tagEnd] == '_'))
        {
            tagEnd++;
        }

        if (tagEnd >= sql.Length || sql[tagEnd] != '$')
        {
            return start;
        }

        var tag = sql[start..(tagEnd + 1)];
        var end = sql.IndexOf(tag, tagEnd + 1, StringComparison.Ordinal);
        return end < 0 ? throw NotClosed(tag) : end + tag.Length;
    }

    private static string? PrecedingWord(string sql, int position)
    {
        var start = position;
        while (start > 0 && IsNamePart(sql[start - 1]))
        {
            start--;
        }

        return start == position ? null : sql[start..position];
    }

    private static bool IsNameStart(char c) => char.IsLetter(c) || c == '_';

    private static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || c is '_' or '$' or '#';

    private static int NameEnd(string sql, int start)
    {
        while (start < sql.Length && IsNamePart(sql[start]))
        {
            start++;
        }

        return start;
    }

    private static SqlTemplateException NotClosed(string open)
        => new($"「{open}」が閉じられていません。");
}
