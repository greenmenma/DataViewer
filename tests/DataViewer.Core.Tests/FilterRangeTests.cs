using System.Globalization;
using DataViewer.Core.Filtering;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Tests;

public sealed class FilterRangeTests
{
    // 2026-12-27 は日曜日
    private static readonly DateOnly Today = new(2026, 12, 27);

    [Theory]
    [InlineData(FilterOperator.Eq, "2026-12-01", "2026-12-01T00:00", "2026-12-02T00:00")]
    [InlineData(FilterOperator.Ne, "2026-12-01", "2026-12-01T00:00", "2026-12-02T00:00")]
    [InlineData(FilterOperator.Lte, "2026-12-01", null, "2026-12-02T00:00")]
    [InlineData(FilterOperator.Lt, "2026-12-01", null, "2026-12-01T00:00")]
    [InlineData(FilterOperator.Gt, "2026-12-01", "2026-12-02T00:00", null)]
    [InlineData(FilterOperator.Gte, "2026-12-01", "2026-12-01T00:00", null)]
    [InlineData(FilterOperator.Eq, "2026-12-01T10:30", "2026-12-01T10:30", "2026-12-01T10:31")]
    [InlineData(FilterOperator.Eq, "2026-12-01T10:30:15", "2026-12-01T10:30:15", "2026-12-01T10:30:16")]
    [InlineData(FilterOperator.Between, "2026-12-01,2026-12-03", "2026-12-01T00:00", "2026-12-04T00:00")]
    [InlineData(FilterOperator.Today, "", "2026-12-27T00:00", "2026-12-28T00:00")]
    [InlineData(FilterOperator.ThisWeek, "", "2026-12-21T00:00", "2026-12-28T00:00")]
    [InlineData(FilterOperator.ThisMonth, "", "2026-12-01T00:00", "2027-01-01T00:00")]
    [InlineData(FilterOperator.LastDays, "7", "2026-12-21T00:00", "2026-12-28T00:00")]
    [InlineData(FilterOperator.LastDays, "1", "2026-12-27T00:00", "2026-12-28T00:00")]
    [InlineData(FilterOperator.NextDays, "2", "2026-12-27T00:00", "2026-12-29T00:00")]
    public void 日付の範囲を決める(FilterOperator op, string values, string? from, string? before)
    {
        var range = FilterRange.Of(op, values.Split(',', StringSplitOptions.RemoveEmptyEntries), Today);

        Assert.Equal((Parse(from), Parse(before)), (range.From, range.Before));
    }

    [Fact]
    public void 月曜日の週は当日から始まる()
        => Assert.Equal(new DateTime(2026, 12, 21), FilterRange.Of(FilterOperator.ThisWeek, [], new DateOnly(2026, 12, 21)).From);

    private static DateTime? Parse(string? text) => text is null ? null : DateTime.Parse(text, CultureInfo.InvariantCulture);
}
