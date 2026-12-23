using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Exporting;

/// <summary>DB から読んだ値（決まった形の文字）を、Excel と CSV に書く形にする。</summary>
public static partial class ExportValues
{
    /// <summary>Excel が数値として変わらずに持てる有効数字の桁数。</summary>
    private const int ExcelDigits = 15;

    /// <summary>Excel の 1900 年式の暦で、日付が正しく数えられる最初の日（これより前は 1900-02-29 という存在しない日を数える）。</summary>
    private static readonly DateTime FirstSerialDay = new(1900, 3, 1);

    private static readonly DateTime SerialOrigin = new(1899, 12, 30);

    private static readonly Dictionary<ColumnType, string> DefaultFormats = new()
    {
        [ColumnType.Date] = "yyyy/MM/dd",
        [ColumnType.DateTime] = "yyyy/MM/dd HH:mm",
    };

    /// <summary>Excel のシリアル値（1900 年式）。1900-03-01 より前や読めない値は null（文字で書く）。時差の部分は無視する（画面と同じく、書かれた時刻を使う）。</summary>
    public static double? SerialOf(string value)
    {
        if (ParseDate(value) is not { } parsed || parsed < FirstSerialDay)
        {
            return null;
        }

        return (parsed - SerialOrigin).TotalDays;
    }

    /// <summary>有効数字が 15 桁以内で、Excel の数値として変わらずに書けるか。指数表記や先頭の 0 など、決まった形でない値は文字で書く。</summary>
    public static bool FitsExcelNumber(string value)
    {
        var match = PlainNumber().Match(value);
        if (!match.Success)
        {
            return false;
        }

        var digits = (match.Groups["int"].Value + match.Groups["frac"].Value).Trim('0');
        return digits.Length <= ExcelDigits;
    }

    /// <summary>画面の書式（yyyy/MM/dd HH:mm、#,##0.00、0.0% など）を Excel の表示形式にする。</summary>
    public static string ExcelFormatOf(ColumnType type, string? format)
    {
        if (type is ColumnType.Date or ColumnType.DateTime)
        {
            var source = string.IsNullOrEmpty(format) ? DefaultFormats[type] : format;
            var builder = new StringBuilder();
            foreach (Match token in DateToken().Matches(source))
            {
                builder.Append(token.Value switch
                {
                    "yyyy" or "dd" or "d" or "mm" or "ss" => token.Value,
                    "MM" => "mm",
                    "M" => "m",
                    "HH" => "hh",
                    var x when x.Length == 1 && "/-:. ".Contains(x[0], StringComparison.Ordinal) => x,
                    var x => $"\"{x.Replace("\"", "", StringComparison.Ordinal)}\"",
                });
            }

            return builder.ToString();
        }

        return type == ColumnType.Number && !string.IsNullOrEmpty(format) ? format : "General";
    }

    /// <summary>CSV に書く文字。選択肢は表示名、日付は yyyy/MM/dd、日時は yyyy/MM/dd HH:mm:ss、真偽は「はい」「いいえ」。</summary>
    /// <param name="formulaGuard">値が = + - @ タブ 復帰 で始まるとき、先頭に ' を付ける（数値として読める値は除く）。</param>
    public static string CsvTextOf(ExportColumn column, string? value, bool formulaGuard)
    {
        if (value is null)
        {
            return "";
        }

        if (column.Options?.TryGetValue(value, out var label) == true)
        {
            return Guard(label, formulaGuard);
        }

        return column.Type switch
        {
            // 数値として読める値は対象外（負の数に ' を付けない）。読めない値は文字と同じに扱う
            ColumnType.Number when decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _) => value,
            // 日付・真偽として読めた値は数字か「はい」「いいえ」で始まるため、Guard を通しても変わらない
            ColumnType.Date => Guard(DateText(value, "yyyy/MM/dd"), formulaGuard),
            ColumnType.DateTime => Guard(DateText(value, "yyyy/MM/dd HH:mm:ss"), formulaGuard),
            ColumnType.Boolean => Guard(BooleanText(value), formulaGuard),
            _ => Guard(value, formulaGuard),
        };
    }

    /// <summary>真偽の値を画面と同じ「はい」「いいえ」にする。</summary>
    public static string BooleanText(string value) => value switch
    {
        "true" => "はい",
        "false" => "いいえ",
        _ => value,
    };

    /// <summary>日付と日時の値を、決まった書式の文字にする。読めなければそのまま。</summary>
    public static string DateText(string value, string format)
        => ParseDate(value) is { } parsed ? parsed.ToString(format, CultureInfo.InvariantCulture) : value;

    private static string Guard(string text, bool formulaGuard)
        => formulaGuard && text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + text : text;

    private static DateTime? ParseDate(string value)
    {
        var match = DateValue().Match(value);
        if (!match.Success)
        {
            return null;
        }

        int Part(string name) => match.Groups[name].Success ? int.Parse(match.Groups[name].Value, CultureInfo.InvariantCulture) : 0;
        var (year, month, day) = (Part("y"), Part("M"), Part("d"));
        if (year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) || Part("H") > 23 || Part("m") > 59 || Part("s") > 59)
        {
            return null;
        }

        var fraction = match.Groups["f"].Success ? double.Parse("0." + match.Groups["f"].Value, CultureInfo.InvariantCulture) : 0;
        return new DateTime(year, month, day, Part("H"), Part("m"), Part("s")).AddTicks((long)Math.Round(fraction * TimeSpan.TicksPerSecond));
    }

    [GeneratedRegex(@"^-?(?<int>0|[1-9][0-9]*)(?:\.(?<frac>[0-9]+))?$")]
    private static partial Regex PlainNumber();

    [GeneratedRegex(@"^(?<y>\d{4})-(?<M>\d\d)-(?<d>\d\d)(?:[T ](?<H>\d\d):(?<m>\d\d)(?::(?<s>\d\d)(?:\.(?<f>\d+))?)?)?(?:Z|[+-]\d\d:\d\d)?$")]
    private static partial Regex DateValue();

    [GeneratedRegex("yyyy|MM?|dd?|HH|mm|ss|.")]
    private static partial Regex DateToken();
}
