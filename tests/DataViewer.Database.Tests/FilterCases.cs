using System.Collections;
using DataViewer.Core.Filtering;
using DataViewer.Core.Screens;
using static DataViewer.Core.Filtering.FilterOperator;

namespace DataViewer.Database.Tests;

/// <param name="Big">38 桁までの整数。</param>
public sealed record FilterCaseRow(int Id, string? Text, string? Code, string? Number, string? Big, string? Time, bool? Flag);

/// <summary>検索条件のテストで使う 12 行と、期待する結果。どの DB でも同じ結果になる。</summary>
public sealed class FilterCases : IEnumerable<TheoryDataRow<string, FilterOperator, string[], int[]>>
{
    /// <summary>日曜日。</summary>
    public static readonly DateOnly Today = new(2026, 12, 27);

    public static readonly IReadOnlyList<FilterCaseRow> Rows =
    [
        new(1, "abc", "K1", "0", "99999999999999999999999999999999999999", "2026-12-01T00:00:00", true),
        new(2, "100%", "K2", "1", "-99999999999999999999999999999999999998", "2026-12-01T10:30:00", false),
        new(3, "100円", "K3", "1.5", "0", "2026-12-01T10:30:45", true),
        new(4, "a_b", "K4", "-1", "1", "2026-12-01T23:59:59.5", null),
        new(5, "axb", "K5", "-100.25", "1", "2026-12-02T00:00:00", false),
        new(6, "[x]", "K6", "100", "1", "2026-11-30T23:59:59", false),
        new(7, "x", "K7", "1000", "1", "2026-12-21T00:00:00", false),
        new(8, "髙橋 蓮", "K8", "1000.01", "1", "2026-12-27T12:00:00", false),
        new(9, "高橋 美咲", "K9", "99999999.99", "1", "2026-12-28T00:00:00", false),
        new(10, "", "", "2", "1", "2027-01-03T08:00:00", false),
        new(11, null, null, null, null, null, false),
        new(12, @"back\slash", "K12", null, null, "2026-12-20T09:00:00", false),
    ];

    private static readonly (string Column, FilterOperator Operator, string[] Values, int[] Expected)[] Items =
    [
        ("T", Eq, ["abc"], [1]),
        ("T", Eq, ["100%"], [2]),
        ("T", Eq, ["髙橋 蓮"], [8]),
        ("T", Ne, ["abc"], [2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]),
        ("T", IsNull, [], [10, 11]),
        ("T", IsNotNull, [], [1, 2, 3, 4, 5, 6, 7, 8, 9, 12]),
        ("T", In, ["abc", "x", "[x]", "なし"], [1, 6, 7]),
        ("T", Contains, ["x"], [5, 6, 7]),
        ("T", Contains, ["%"], [2]),
        ("T", Contains, ["_"], [4]),
        ("T", Contains, ["["], [6]),
        ("T", Contains, [@"\"], [12]),
        ("T", Contains, ["橋"], [8, 9]),
        ("T", Contains, ["髙"], [8]),
        ("T", NotContains, ["x"], [1, 2, 3, 4, 8, 9, 10, 11, 12]),
        ("T", StartsWith, ["100"], [2, 3]),
        ("T", StartsWith, ["_"], []),
        ("T", NotStartsWith, ["100"], [1, 4, 5, 6, 7, 8, 9, 10, 11, 12]),
        ("T", EndsWith, ["%"], [2]),
        ("T", EndsWith, ["b"], [4, 5]),
        ("T", NotEndsWith, ["b"], [1, 2, 3, 6, 7, 8, 9, 10, 11, 12]),

        // 固定長の文字列
        ("C", Eq, ["K1"], [1]),
        ("C", Ne, ["K1"], [2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]),
        ("C", In, ["K1", "K12"], [1, 12]),
        ("C", IsNull, [], [10, 11]),
        ("C", IsNotNull, [], [1, 2, 3, 4, 5, 6, 7, 8, 9, 12]),
        ("C", StartsWith, ["K1"], [1, 12]),
        ("C", EndsWith, ["2"], [2, 12]),
        ("C", NotEndsWith, ["2"], [1, 3, 4, 5, 6, 7, 8, 9, 10, 11]),
        ("C", Contains, ["12"], [12]),

        ("N", Eq, ["1"], [2]),
        ("N", Eq, ["1.50"], [3]),
        ("N", Eq, ["-100.25"], [5]),
        ("N", Ne, ["1"], [1, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]),
        ("N", IsNull, [], [11, 12]),
        ("N", IsNotNull, [], [1, 2, 3, 4, 5, 6, 7, 8, 9, 10]),
        ("N", In, ["0", "1000.01"], [1, 8]),
        ("N", Gte, ["1000"], [7, 8, 9]),
        ("N", Gt, ["1000"], [8, 9]),
        ("N", Lte, ["0"], [1, 4, 5]),
        ("N", Lt, ["0"], [4, 5]),
        ("N", Between, ["1", "2"], [2, 3, 10]),
        ("N", Eq, ["1.0000000000000000000000000000000000001"], []),
        ("BIG", Eq, ["99999999999999999999999999999999999999"], [1]),
        ("BIG", Lt, ["-99999999999999999999999999999999999997"], [2]),
        ("BIG", Gt, ["99999999999999999999999999999999999998"], [1]),

        // 時刻のない日付
        ("D", Eq, ["2026-12-01"], [1, 2, 3, 4]),
        ("D", Ne, ["2026-12-01"], [5, 6, 7, 8, 9, 10, 11, 12]),
        ("D", IsNull, [], [11]),
        ("D", IsNotNull, [], [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12]),
        ("D", In, ["2026-12-02", "2026-12-28"], [5, 9]),
        ("D", Gte, ["2026-12-27"], [8, 9, 10]),
        ("D", Gt, ["2026-12-27"], [9, 10]),
        ("D", Lte, ["2026-12-01"], [1, 2, 3, 4, 6]),
        ("D", Lt, ["2026-12-01"], [6]),
        ("D", Between, ["2026-12-01", "2026-12-02"], [1, 2, 3, 4, 5]),
        ("D", FilterOperator.Today, [], [8]),
        ("D", ThisWeek, [], [7, 8]),
        ("D", ThisMonth, [], [1, 2, 3, 4, 5, 7, 8, 9, 12]),
        ("D", LastDays, ["7"], [7, 8]),
        ("D", NextDays, ["2"], [8, 9]),

        ("TS", Eq, ["2026-12-01"], [1, 2, 3, 4]),
        ("TS", Eq, ["2026-12-01T10:30"], [2, 3]),
        ("TS", Eq, ["2026-12-01T10:30:00"], [2]),
        ("TS", Eq, ["2026-12-01T23:59:59"], [4]),
        ("TS", Ne, ["2026-12-01"], [5, 6, 7, 8, 9, 10, 11, 12]),
        ("TS", IsNull, [], [11]),
        ("TS", IsNotNull, [], [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12]),
        ("TS", In, ["2026-12-02", "2026-12-01T10:30:45"], [3, 5]),
        ("TS", Gte, ["2026-12-27"], [8, 9, 10]),
        ("TS", Gt, ["2026-12-27"], [9, 10]),
        ("TS", Gt, ["2026-12-01T10:30"], [4, 5, 7, 8, 9, 10, 12]),
        ("TS", Lte, ["2026-12-01"], [1, 2, 3, 4, 6]),
        ("TS", Lt, ["2026-12-01"], [6]),
        ("TS", Between, ["2026-12-01", "2026-12-02"], [1, 2, 3, 4, 5]),
        ("TS", FilterOperator.Today, [], [8]),
        ("TS", ThisWeek, [], [7, 8]),
        ("TS", ThisMonth, [], [1, 2, 3, 4, 5, 7, 8, 9, 12]),
        ("TS", LastDays, ["8"], [7, 8, 12]),
        ("TS", NextDays, ["8"], [8, 9, 10]),

        ("B", Eq, ["true"], [1, 3]),
        ("B", Eq, ["false"], [2, 5, 6, 7, 8, 9, 10, 11, 12]),
        ("B", IsNull, [], [4]),
        ("B", IsNotNull, [], [1, 2, 3, 5, 6, 7, 8, 9, 10, 11, 12]),
    ];

    /// <param name="types">列の名前と、DB から返った型の名前。</param>
    public static IReadOnlyList<ScreenColumn> Columns(Func<string, string?> types) =>
    [
        .. new (string Name, ColumnType Type)[]
        {
            ("ID", ColumnType.Number), ("T", ColumnType.Text), ("C", ColumnType.Text), ("N", ColumnType.Number),
            ("BIG", ColumnType.Number), ("D", ColumnType.Date), ("TS", ColumnType.DateTime), ("B", ColumnType.Boolean),
        }.Select(x => new ScreenColumn(x.Name, x.Name, x.Type, types(x.Name))),
    ];

    /// <summary>テストしている、型と比較の組み合わせ。</summary>
    public static ISet<(ColumnType, FilterOperator)> Covered()
    {
        var columns = Columns(_ => null).ToDictionary(x => x.Name, x => x.Type);
        return Items.Select(x => (columns[x.Column], x.Operator)).ToHashSet();
    }

    public IEnumerator<TheoryDataRow<string, FilterOperator, string[], int[]>> GetEnumerator()
        => Items.Select(x => new TheoryDataRow<string, FilterOperator, string[], int[]>(x.Column, x.Operator, x.Values, x.Expected)).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
