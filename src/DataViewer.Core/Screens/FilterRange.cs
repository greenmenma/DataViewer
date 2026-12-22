using System.Globalization;
using DataViewer.Core.Filtering;

namespace DataViewer.Core.Screens;

/// <summary>From 以上、Before 未満。null なら、そちら側に限りがない。</summary>
public sealed record DateRange(DateTime? From, DateTime? Before);

/// <summary>日付の条件を、日時の範囲に直す。</summary>
public static class FilterRange
{
    private static readonly string[] Formats = ["yyyy-MM-dd", "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss"];

    /// <param name="values">検査に通ったもの。</param>
    public static DateRange Of(FilterOperator op, IReadOnlyList<string> values, DateOnly today)
    {
        var start = today.ToDateTime(TimeOnly.MinValue);
        switch (op)
        {
            case FilterOperator.Today:
                return new(start, start.AddDays(1));
            case FilterOperator.ThisWeek:
                // 週は月曜日から始まる
                var monday = start.AddDays(-(((int)today.DayOfWeek + 6) % 7));
                return new(monday, monday.AddDays(7));
            case FilterOperator.ThisMonth:
                var first = start.AddDays(1 - today.Day);
                return new(first, first.AddMonths(1));
            case FilterOperator.LastDays:
                return new(start.AddDays(1 - Days()), start.AddDays(1));
            case FilterOperator.NextDays:
                return new(start, start.AddDays(Days()));
        }

        var value = Parse(values[0])!;
        return op switch
        {
            FilterOperator.Eq or FilterOperator.Ne => value,
            FilterOperator.Gte => value with { Before = null },
            FilterOperator.Gt => new(value.Before, null),
            FilterOperator.Lte => value with { From = null },
            FilterOperator.Lt => new(null, value.From),
            FilterOperator.Between => new(value.From, Parse(values[1])!.Before),
            _ => throw new ArgumentOutOfRangeException(nameof(op), op, null),
        };

        int Days() => int.Parse(values[0], CultureInfo.InvariantCulture);
    }

    /// <summary>入力の細かさ（日、分、秒）の分だけ幅を持たせる。</summary>
    /// <returns>形が違うか、DB で扱えない年なら null。</returns>
    public static DateRange? Parse(string text)
    {
        for (var i = 0; i < Formats.Length; i++)
        {
            // SQL Server の datetime は 1753 年から
            if (DateTime.TryParseExact(text, Formats[i], CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
                && from.Year is >= 1753 and < 9999)
            {
                return new(from, i switch { 0 => from.AddDays(1), 1 => from.AddMinutes(1), _ => from.AddSeconds(1) });
            }
        }

        return null;
    }
}
