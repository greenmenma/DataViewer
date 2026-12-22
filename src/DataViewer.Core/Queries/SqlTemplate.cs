using System.Text;
using System.Text.RegularExpressions;

namespace DataViewer.Core.Queries;

/// <summary>管理者が書いた SQL を受け付けられない理由。文言は画面にそのまま出す。</summary>
public class SqlTemplateException(string message) : Exception(message);

/// <summary>値を渡していないパラメーターを使っている。</summary>
public sealed class MissingParameterException(string name) : SqlTemplateException($"「:{name}」は使えないパラメーターです。")
{
    public string Name { get; } = name;
}

/// <summary>管理者が書く SQL の種類。</summary>
public enum SqlPart
{
    /// <summary>SELECT 文の全体。</summary>
    Query,

    /// <summary>WHERE に入れる条件や、列の式。</summary>
    Condition,

    /// <summary>WITH 句から、先頭の WITH を除いた部分。</summary>
    With,

    /// <summary>行を追加する INSERT 文。更新用のアカウントで実行する。</summary>
    Insert,

    /// <summary>行を変更する UPDATE 文。</summary>
    Update,

    /// <summary>行を削除する DELETE 文。</summary>
    Delete,
}

/// <summary>
/// 管理者が書いた SELECT 文。<c>:userId</c> の形のパラメーターを、DB ごとの書き方に変換する。
/// 1 文かどうかの検査は誤りを防ぐためのもので、実際の防御は参照専用の DB アカウントで行う。
/// </summary>
public sealed partial class SqlTemplate
{
    // 「SELECT … INTO」や「WITH a AS (DELETE …)」も書き込みになる
    private static readonly HashSet<string> WriteKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "INSERT", "UPDATE", "DELETE", "MERGE", "INTO", "EXEC", "EXECUTE", "TRUNCATE", "DROP", "ALTER", "CREATE", "GRANT",
        "REVOKE", "CALL", "LOCK",
    };

    // 更新用の SQL で使ってよい、書き込みの言葉
    private static readonly HashSet<string> WriteStatementKeywords = new(StringComparer.OrdinalIgnoreCase) { "INSERT", "UPDATE", "DELETE" };

    // SQL Server は、「;」がなくても次の文を始められる。どれも予約語なので、列名には引用符が要る
    private static readonly HashSet<string> SqlServerKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SHUTDOWN", "BACKUP", "RESTORE", "DBCC", "KILL", "RECONFIGURE", "DENY", "USE", "SET", "DECLARE", "WAITFOR",
        "PRINT", "RAISERROR", "WRITETEXT", "UPDATETEXT",
    };

    /// <summary>検索条件を入れる位置の目印。</summary>
    public const string FilterMarker = "{{filter}}";

    private readonly List<(string Text, PieceKind Kind)> _parts;

    private SqlTemplate(List<(string Text, PieceKind Kind)> parts, bool startsWithClause, bool hasOrderBy)
    {
        _parts = parts;
        HasOrderBy = hasOrderBy;
        StartsWithClause = startsWithClause;
        HasFilterMarker = parts.Any(x => x.Kind == PieceKind.Filter);
        ParameterNames = parts.Where(x => x.Kind == PieceKind.Parameter).Select(x => x.Text)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private enum PieceKind
    {
        Text,
        Parameter,
        Filter,
    }

    public bool HasFilterMarker { get; }

    /// <summary>WITH で始まる。</summary>
    public bool StartsWithClause { get; }

    /// <summary>いちばん外側に ORDER BY がある。</summary>
    public bool HasOrderBy { get; }

    /// <summary>使っているパラメーターの名前（先頭の「:」は含まない）。</summary>
    public IReadOnlySet<string> ParameterNames { get; }

    /// <exception cref="SqlTemplateException">SELECT 1 文ではない。</exception>
    public static SqlTemplate Parse(string sql, DatabaseProvider provider) => Parse(sql, provider, SqlPart.Query);

    /// <exception cref="SqlTemplateException">種類に合わない。</exception>
    public static SqlTemplate Parse(string sql, DatabaseProvider provider, SqlPart part)
    {
        // 文字列やコメントの中を空白に置き換えたもの。位置は元の SQL と一致する
        var masked = new StringBuilder(sql.Length);
        var pieces = new List<(int Start, int Length, PieceKind Kind)>();
        var i = 0;
        while (i < sql.Length)
        {
            var end = SkipQuoted(sql, i, provider);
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
                pieces.Add((i, end - i, PieceKind.Parameter));
                masked.Append('?', end - i);
                i = end;
            }
            else if (string.CompareOrdinal(sql, i, FilterMarker, 0, FilterMarker.Length) == 0)
            {
                pieces.Add((i, FilterMarker.Length, PieceKind.Filter));
                masked.Append('?', FilterMarker.Length);
                i += FilterMarker.Length;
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

        var firstWord = Validate(code[..length], sql, provider, part);

        var parts = new List<(string, PieceKind)>();
        var position = sql.Length - sql.AsSpan().TrimStart().Length;
        foreach (var (start, size, kind) in pieces)
        {
            parts.Add((sql[position..start], PieceKind.Text));
            parts.Add((sql.Substring(start + 1, size - 1), kind));
            position = start + size;
        }

        parts.Add((sql[position..length].TrimEnd(), PieceKind.Text));
        return new SqlTemplate(parts, firstWord?.Equals("WITH", StringComparison.OrdinalIgnoreCase) == true, HasOuterOrderBy(code));
    }

    /// <param name="code">文字列とコメントを空白にしたもの。</param>
    private static bool HasOuterOrderBy(string code)
    {
        var depth = 0;
        var outer = new StringBuilder(code.Length);
        foreach (var c in code)
        {
            depth += c == '(' ? 1 : c == ')' ? -1 : 0;
            outer.Append(depth == 0 ? c : ' ');
        }

        return OrderByPattern().IsMatch(outer.ToString());
    }

    [GeneratedRegex(@"\bORDER\s+BY\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OrderByPattern();

    /// <param name="parameterMarker">パラメーターの名前から、DB ごとの書き方を作る。</param>
    /// <param name="filterSql">目印の位置に入れる条件。</param>
    public string Render(Func<string, string> parameterMarker, string filterSql = "1 = 1")
        => string.Concat(_parts.Select(x => x.Kind switch
        {
            PieceKind.Parameter => parameterMarker(x.Text),
            PieceKind.Filter => filterSql,
            _ => x.Text,
        }));

    /// <exception cref="MissingParameterException">値のないパラメーターを使っている。</exception>
    public void EnsureParameters(IReadOnlyDictionary<string, object?> parameters)
    {
        if (ParameterNames.FirstOrDefault(x => !parameters.Keys.Contains(x, StringComparer.OrdinalIgnoreCase)) is { } unknown)
        {
            throw new MissingParameterException(unknown);
        }
    }

    /// <param name="code">文字列とコメントを空白にしたもの。</param>
    /// <returns>最初の単語。</returns>
    private static string? Validate(string code, string sql, DatabaseProvider provider, SqlPart part)
    {
        if (code.Contains(';'))
        {
            throw new SqlTemplateException(part == SqlPart.Query || IsWrite(part) ? "SQL は 1 文だけにしてください。" : "「;」は使えません。");
        }

        // 括弧で囲んだ中に入れるため、途中で閉じると外側の条件が効かなくなる
        var depth = 0;
        if (code.Any(c => (depth += c switch { '(' => 1, ')' => -1, _ => 0 }) < 0) || depth != 0)
        {
            throw new SqlTemplateException("括弧の数が合っていません。");
        }

        string? firstWord = null;
        var afterNumber = -1;
        for (var i = 0; i < code.Length;)
        {
            if (char.IsAsciiDigit(code[i]))
            {
                // 「1.DELETE」の「.」は小数点で、列名の区切りではない
                i = afterNumber = NumberEnd(code, i);
                continue;
            }

            if (!IsNameStart(code[i]))
            {
                i++;
                continue;
            }

            var end = NameEnd(code, i);
            var word = code[i..end];
            var isColumn = i > 0 && code[i - 1] == '.' && i != afterNumber && i > 1 && (IsNamePart(sql[i - 2]) || sql[i - 2] is ']' or '"');
            if (IsWrite(part))
            {
                CheckWriteWord(word, firstWord is null, isColumn, provider, part);
                firstWord ??= word;
                i = end;
                continue;
            }

            if (firstWord is null)
            {
                firstWord = word;
                var isWith = word.Equals("WITH", StringComparison.OrdinalIgnoreCase);
                if (part == SqlPart.Query && !isWith && !word.Equals("SELECT", StringComparison.OrdinalIgnoreCase))
                {
                    throw new SqlTemplateException("SELECT または WITH で始まる SQL を入力してください。");
                }

                if (part == SqlPart.With && isWith)
                {
                    throw new SqlTemplateException("先頭の「WITH」を除いて入力してください。");
                }
            }

            if (!isColumn && (WriteKeywords.Contains(word) || provider == DatabaseProvider.SqlServer && SqlServerKeywords.Contains(word)))
            {
                throw new SqlTemplateException(
                    $"参照だけの SQL にしてください。「{word}」は使えません。列名の場合は引用符で囲んでください。");
            }

            i = end;
        }

        if (firstWord is null && IsWrite(part))
        {
            throw new SqlTemplateException("SQL を入力してください。");
        }

        if (firstWord is null && (part != SqlPart.Condition || string.IsNullOrWhiteSpace(code)))
        {
            throw new SqlTemplateException(part == SqlPart.Condition ? "条件を入力してください。" : "SQL を入力してください。");
        }

        return firstWord;
    }

    private static bool IsWrite(SqlPart part) => part is SqlPart.Insert or SqlPart.Update or SqlPart.Delete;

    /// <summary>更新用の SQL は、決まった種類の 1 文だけにする。</summary>
    private static void CheckWriteWord(string word, bool isFirst, bool isColumn, DatabaseProvider provider, SqlPart part)
    {
        var expected = part.ToString().ToUpperInvariant();
        if (isFirst)
        {
            if (!word.Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                var kind = part switch { SqlPart.Insert => "追加", SqlPart.Update => "変更", _ => "削除" };
                throw new SqlTemplateException($"{kind}の SQL は {expected} で始めてください。");
            }

            return;
        }

        if (isColumn)
        {
            return;
        }

        if (WriteStatementKeywords.Contains(word))
        {
            // SQL Server は「;」がなくても次の文を始められる
            throw new SqlTemplateException($"「{word.ToUpperInvariant()}」は使えません。1 文だけにしてください。");
        }

        var isAllowed = word.Equals("INTO", StringComparison.OrdinalIgnoreCase) || word.Equals("SET", StringComparison.OrdinalIgnoreCase);
        if (!isAllowed && (WriteKeywords.Contains(word) || provider == DatabaseProvider.SqlServer && SqlServerKeywords.Contains(word)))
        {
            throw new SqlTemplateException($"「{word}」は使えません。列名の場合は引用符で囲んでください。");
        }
    }

    /// <summary>文字列、引用符付きの名前、コメントが始まる位置なら、その終わりを返す。違えば start を返す。</summary>
    private static int SkipQuoted(string sql, int start, DatabaseProvider provider)
    {
        var next = start + 1 < sql.Length ? sql[start + 1] : '\0';
        switch (sql[start])
        {
            case '\'':
                return (provider == DatabaseProvider.Oracle ? OracleQuoteEnd(sql, start) : null)
                    ?? QuoteEnd(sql, start, '\'',
                        allowBackslash: provider == DatabaseProvider.PostgreSql && PrecedingWord(sql, start) is "e" or "E");
            case '"':
                return QuoteEnd(sql, start, '"');
            case '[' when provider == DatabaseProvider.SqlServer:
                return QuoteEnd(sql, start, ']');
            case '-' when next == '-':
                var lineEnd = sql.IndexOf('\n', start);
                return lineEnd < 0 ? sql.Length : lineEnd;
            case '/' when next == '*':
                return CommentEnd(sql, start, canNest: provider != DatabaseProvider.Oracle);
            case '$' when provider == DatabaseProvider.PostgreSql && (start == 0 || !IsNamePart(sql[start - 1])):
                return DollarQuoteEnd(sql, start);
            default:
                return start;
        }
    }

    private static int CommentEnd(string sql, int start, bool canNest)
    {
        var depth = 1;
        for (var i = start + 2; i + 1 < sql.Length; i++)
        {
            if (sql[i] == '*' && sql[i + 1] == '/')
            {
                if (--depth == 0)
                {
                    return i + 2;
                }

                i++;
            }
            else if (canNest && sql[i] == '/' && sql[i + 1] == '*')
            {
                depth++;
                i++;
            }
        }

        throw NotClosed("/*");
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

    /// <summary>「12」「1.5」「1e-3」の終わりを返す。</summary>
    private static int NumberEnd(string code, int start)
    {
        var i = SkipDigits(start);
        if (i < code.Length && code[i] == '.')
        {
            i = SkipDigits(i + 1);
        }

        if (i < code.Length && code[i] is 'e' or 'E')
        {
            var digits = i + 1 < code.Length && code[i + 1] is '+' or '-' ? i + 2 : i + 1;
            i = SkipDigits(digits) is var end && end > digits ? end : i;
        }

        return i;

        int SkipDigits(int x)
        {
            while (x < code.Length && char.IsAsciiDigit(code[x]))
            {
                x++;
            }

            return x;
        }
    }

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
