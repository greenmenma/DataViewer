using System.Text.Json;
using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Tests;

/// <summary>ガントの設定の検査。</summary>
public sealed class GanttValidatorTests
{
    private static readonly ScreenConfig Screen = new(
        "工程", "/plan", "c1", new ScreenSource(SourceMode.Sql, Sql: "SELECT * FROM T", KeyColumns: ["ID"]),
        [
            new("ID", "番号", ColumnType.Number),
            new("TASK", "工程", ColumnType.Text),
            new("STARTS", "開始", ColumnType.Date),
            new("ENDS", "終了", ColumnType.DateTime),
            new("DUE", "納期", ColumnType.Date),
            new("PROGRESS", "進捗", ColumnType.Number),
        ]);

    private static readonly SaveConfig Connection = new(ConfigType.Connection, "c1",
        new ConnectionConfig("基幹", DatabaseProvider.Oracle, "db", null, "X", false, false, new("u", "p"), null), 0);

    private static readonly GanttBar Bar = new("STARTS", "ENDS", "TASK", "green", [new("PROGRESS", "100", "gray")]);

    private static List<ConfigError> ErrorsOf(GanttConfig gantt)
        => [.. ScreenValidator.ValidateInput(Screen with { Gantt = gantt }, ConfigSnapshot.Empty.With([Connection]))];

    private static string? MessageAt(GanttConfig gantt, string field) => ErrorsOf(gantt).FirstOrDefault(x => x.Field == field)?.Message;

    [Fact]
    public void 正しい設定は受け付ける()
        => Assert.Empty(ErrorsOf(new(true, GanttUnit.Week, [Bar], [new("DUE", GanttShape.Diamond, "orange")])));

    [Fact]
    public void 日付でない列を線に使えない()
    {
        Assert.Equal("日付か日時の列を選んでください。", MessageAt(new(true, Bars: [Bar with { End = "TASK" }]), "gantt.bars[0].end"));
        Assert.Equal("日付か日時の列を選んでください。", MessageAt(new(true, Milestones: [new("NONE")]), "gantt.milestones[0].date"));
        Assert.Equal("開始と終了には別の列を選んでください。", MessageAt(new(true, Bars: [Bar with { End = "STARTS" }]), "gantt.bars[0].end"));
        Assert.NotNull(MessageAt(new(true, Bars: [Bar with { Label = "NONE" }]), "gantt.bars[0].label"));
        Assert.NotNull(MessageAt(new(true, Bars: [Bar with { ColorRules = [new("NONE", "1", "red")] }]), "gantt.bars[0].colorRules[0].column"));
    }

    [Fact]
    public void 色は決まった6色だけ()
    {
        Assert.Equal("色を選んでください。", MessageAt(new(true, Bars: [Bar with { Color = "#ff0000" }]), "gantt.bars[0].color"));
        Assert.Equal("色を選んでください。", MessageAt(new(true, Bars: [Bar with { ColorRules = [new("PROGRESS", "1", "pink")] }]), "gantt.bars[0].colorRules[0].color"));
        Assert.Equal(["green", "blue", "orange", "red", "gray", "purple"], GanttConfig.Colors);
    }

    [Fact]
    public void 線とマイルストーンは5個まで_色の決まりは10個まで()
    {
        Assert.NotNull(MessageAt(new(true, Bars: [.. Enumerable.Repeat(Bar, 6)]), "gantt.bars"));
        Assert.NotNull(MessageAt(new(true, Milestones: [.. Enumerable.Repeat(new GanttMilestone("DUE"), 6)]), "gantt.milestones"));
        Assert.NotNull(MessageAt(new(true, Bars: [Bar with { ColorRules = [.. Enumerable.Repeat(new GanttColorRule("PROGRESS", "1", "red"), 11)] }]), "gantt.bars[0].colorRules"));
        Assert.Empty(ErrorsOf(new(true, Bars: [.. Enumerable.Repeat(Bar, 5)])));
    }

    [Fact]
    public void 有効なのに線もマイルストーンもなければエラー()
    {
        Assert.Equal("線かマイルストーンを 1 つ以上設定してください。", MessageAt(new(true), "gantt.enabled"));
        Assert.Empty(ErrorsOf(new(false)));
    }

    [Fact]
    public void 段階4までの設定はガントなしとして読める()
    {
        const string json = """
            {"name":"受注","path":"/orders","connectionId":"c1","source":{"mode":"sql","sql":"SELECT 1 ID FROM DUAL"},
             "columns":[{"name":"ID","label":"番号","type":"number"}]}
            """;

        var screen = JsonSerializer.Deserialize<ScreenConfig>(json, ConfigJson.Options)!;

        Assert.False(screen.Gantt.Enabled);
        Assert.Equal(GanttUnit.Day, screen.Gantt.Unit);
        Assert.Empty(screen.Gantt.Bars);
        Assert.Empty(screen.Gantt.Milestones);
    }

    [Fact]
    public void 設定はJSONで小文字の名前になる()
    {
        var text = JsonSerializer.Serialize(new GanttConfig(true, GanttUnit.Month, [Bar], [new("DUE", GanttShape.Triangle)]), ConfigJson.Options);

        Assert.Contains("\"unit\":\"month\"", text);
        Assert.Contains("\"shape\":\"triangle\"", text);
        var rule = JsonDocument.Parse(text).RootElement.GetProperty("bars")[0].GetProperty("colorRules")[0];
        Assert.Equal(("PROGRESS", "100", "gray"), (rule.GetProperty("column").GetString(), rule.GetProperty("value").GetString(), rule.GetProperty("color").GetString()));
    }
}
