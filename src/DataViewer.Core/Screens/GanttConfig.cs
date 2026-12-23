using DataViewer.Core.Configuration;

namespace DataViewer.Core.Screens;

public enum GanttUnit
{
    Day,
    Week,
    Month,
}

public enum GanttShape
{
    Diamond,
    Circle,
    Triangle,
}

/// <summary>列の値が等しいときに使う色。上から順に調べ、最初に合ったものを使う。</summary>
/// <param name="Value">比べる値。null なら値がない（NULL）とき。</param>
public sealed record GanttColorRule(string Column, string? Value, string Color)
{
    public string Column { get; init; } = Column ?? "";

    public string Color { get; init; } = Color ?? "";
}

/// <summary>開始の列から終了の列までの線。終了日は当日を含む。</summary>
/// <param name="Label">線に出す文字の列。なければ出さない。</param>
public sealed record GanttBar(
    string Start, string End, string? Label = null, string Color = "green", IReadOnlyList<GanttColorRule> ColorRules = null!)
{
    public string Start { get; init; } = Start ?? "";

    public string End { get; init; } = End ?? "";

    public string Color { get; init; } = Color ?? "green";

    public IReadOnlyList<GanttColorRule> ColorRules { get; init; } = ColorRules.WithoutNulls();
}

/// <summary>日付の列の日に置く印。</summary>
public sealed record GanttMilestone(
    string Date, GanttShape Shape = GanttShape.Diamond, string Color = "orange", IReadOnlyList<GanttColorRule> ColorRules = null!)
{
    public string Date { get; init; } = Date ?? "";

    public string Color { get; init; } = Color ?? "orange";

    public IReadOnlyList<GanttColorRule> ColorRules { get; init; } = ColorRules.WithoutNulls();
}

/// <summary>一覧の右側に出すガントチャート。</summary>
/// <param name="Unit">表示単位の初期値。利用者が変えたら、その人の表示設定に残る。</param>
public sealed record GanttConfig(
    bool Enabled = false, GanttUnit Unit = GanttUnit.Day, IReadOnlyList<GanttBar> Bars = null!, IReadOnlyList<GanttMilestone> Milestones = null!)
{
    /// <summary>選べる色。どれも白い文字と背景の上で見分けられる濃さにしてある。</summary>
    public static readonly IReadOnlyList<string> Colors = ["green", "blue", "orange", "red", "gray", "purple"];

    public const int MaxItems = 5;
    public const int MaxRules = 10;

    public IReadOnlyList<GanttBar> Bars { get; init; } = Bars.WithoutNulls();

    public IReadOnlyList<GanttMilestone> Milestones { get; init; } = Milestones.WithoutNulls();
}

/// <summary>ガントの表示期間のもとになる、検索結果全体の最小日と最大日（yyyy-MM-dd）。</summary>
public sealed record GanttRange(string Min, string Max)
{
    /// <summary>列ごとの最小と最大から、全体の最小と最大を選ぶ。日時は先頭の日付（10 文字）で比べる。</summary>
    /// <returns>どれも値がなければ null。</returns>
    public static GanttRange? From(IEnumerable<string?> mins, IEnumerable<string?> maxes)
    {
        static IEnumerable<string> Days(IEnumerable<string?> values)
            => values.Where(x => x is { Length: >= 10 }).Select(x => x![..10]);
        var all = Days(mins).Concat(Days(maxes)).ToList();
        return all.Count == 0 ? null : new(all.Min(StringComparer.Ordinal)!, all.Max(StringComparer.Ordinal)!);
    }
}
