using System.Globalization;

namespace DataViewer.Infrastructure.External;

/// <summary>DB の値と文字列の変換のうち、DB の種類によらないもの。</summary>
internal static class ValueText
{
    private const int MaxBinaryBytes = 32;

    /// <summary>0 でない端数だけを付ける。</summary>
    public static string Of(DateTime value) => value.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);

    public static string Of(DateTimeOffset value, TimeZoneInfo timeZone) => Of(TimeZoneInfo.ConvertTime(value, timeZone).DateTime);

    public static string Of(bool value) => value ? "true" : "false";

    /// <summary>長いものは先頭だけにする。</summary>
    public static string Of(byte[] value)
        => "0x" + Convert.ToHexString(value.AsSpan(0, Math.Min(value.Length, MaxBinaryBytes))) + (value.Length > MaxBinaryBytes ? "…" : "");

    public static string OfAny(object value) => value switch
    {
        string x => x,
        bool x => Of(x),
        DateTime x => Of(x),
        byte[] x => Of(x),
        IFormattable x => x.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    public static DateTime ToDateTime(string text)
    {
        // .NET の日時は 1000 万分の 1 秒まで
        var dot = text.IndexOf('.');
        var cut = dot >= 0 && text.Length > dot + 8 ? text[..(dot + 8)] : text;
        return DateTime.Parse(cut, CultureInfo.InvariantCulture, DateTimeStyles.None);
    }

    /// <summary>時差を持つ型に渡す値。</summary>
    public static DateTimeOffset ToOffset(string text, TimeZoneInfo timeZone)
    {
        var value = ToDateTime(text);
        return new DateTimeOffset(value, timeZone.GetUtcOffset(value));
    }

    public static bool TryToLong(string text, out long value)
        => long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

    public static double ToDouble(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    /// <summary>decimal で誤差なく表せるか。</summary>
    public static bool FitsDecimal(string text) => text.Count(char.IsAsciiDigit) <= 28 && !text.Contains('E', StringComparison.OrdinalIgnoreCase);

    public static decimal ToDecimal(string text) => decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
}
