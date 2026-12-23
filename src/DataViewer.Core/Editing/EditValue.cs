using System.Globalization;
using System.Text.RegularExpressions;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Editing;

/// <summary>編集した値の形と範囲。画面の検査（grid/edit/validation.ts）と同じ規則にする。</summary>
public static partial class EditValue
{
    private static readonly string[] DateTimeFormats = ["yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ss.FFFFFFF"];

    /// <summary>型に合わなければ、その説明を返す。</summary>
    public static string? FormatError(ColumnType type, string value) => type switch
    {
        // 38 桁の数値も扱えるよう、decimal には直さない
        ColumnType.Number when !NumberPattern().IsMatch(value) => "数値を入力してください。",
        ColumnType.Date when !DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            => "日付を入力してください。",
        ColumnType.DateTime when !DateTime.TryParseExact(value, DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            => "日時を入力してください。",
        ColumnType.Boolean when value is not ("true" or "false") => "「はい」か「いいえ」を選んでください。",
        _ => null,
    };

    /// <summary>形の正しい 2 つの値を比べる。数値と日付だけ。</summary>
    public static int Compare(ColumnType type, string left, string right) => type switch
    {
        ColumnType.Number => CompareNumber(left, right),
        ColumnType.Date => string.CompareOrdinal(left, right),
        ColumnType.DateTime => DateTime.ParseExact(left, DateTimeFormats, CultureInfo.InvariantCulture)
            .CompareTo(DateTime.ParseExact(right, DateTimeFormats, CultureInfo.InvariantCulture)),
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    /// <summary>入力の検査の問題。値は NULL でない、形の正しいもの。</summary>
    public static string? RuleError(ScreenColumn column, string value)
    {
        var rule = column.Validation;
        if (rule is null)
        {
            return null;
        }

        if (column.Type == ColumnType.Text && rule.MaxLength is { } max && value.EnumerateRunes().Count() > max)
        {
            return $"{max} 文字以内で入力してください。";
        }

        if (column.Type is ColumnType.Number or ColumnType.Date or ColumnType.DateTime)
        {
            if (rule.Min is { } min && Compare(column.Type, value, min) < 0)
            {
                return $"{min} 以上で入力してください。";
            }

            if (rule.Max is { } upper && Compare(column.Type, value, upper) > 0)
            {
                return $"{upper} 以下で入力してください。";
            }
        }

        return null;
    }

    private static int CompareNumber(string left, string right)
    {
        var (a, b) = (Normalize(left), Normalize(right));
        if (a.Negative != b.Negative)
        {
            return a.Negative ? -1 : 1;
        }

        var order = a.Integer.Length != b.Integer.Length
            ? a.Integer.Length.CompareTo(b.Integer.Length)
            : string.CompareOrdinal(a.Integer, b.Integer);
        if (order == 0)
        {
            var width = Math.Max(a.Fraction.Length, b.Fraction.Length);
            order = string.CompareOrdinal(a.Fraction.PadRight(width, '0'), b.Fraction.PadRight(width, '0'));
        }

        return a.Negative ? -order : order;

        static (bool Negative, string Integer, string Fraction) Normalize(string text)
        {
            var negative = text.StartsWith('-');
            var parts = text.TrimStart('-').Split('.');
            var integer = parts[0].TrimStart('0');
            var fraction = parts.Length > 1 ? parts[1].TrimEnd('0') : "";
            // 「-0」は 0 と同じ
            return (negative && (integer.Length > 0 || fraction.Length > 0), integer, fraction);
        }
    }

    [GeneratedRegex(@"^-?[0-9]{1,38}(\.[0-9]{1,38})?\z", RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();
}
