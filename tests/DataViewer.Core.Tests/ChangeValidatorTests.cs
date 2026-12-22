using DataViewer.Core.Editing;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Tests;

public sealed class ChangeValidatorTests
{
    private static readonly ScreenColumn[] Columns =
    [
        new("ORDER_NO", "受注番号", ColumnType.Number),
        new("CUSTOMER", "得意先", ColumnType.Text) { Validation = new(Required: true, MaxLength: 5) },
        new("AMOUNT", "金額", ColumnType.Number) { Validation = new(Min: "0", Max: "1000") },
        new("DUE", "納期", ColumnType.Date) { Validation = new(Min: "2026-01-01") },
        new("SHIPPED", "出荷日時", ColumnType.DateTime),
        new("DONE", "完了", ColumnType.Boolean),
        new("MEMO", "メモ", ColumnType.Text) { Editable = false },
        new("COST", "原価", ColumnType.Number),
        new("REGION", "地域", ColumnType.Text),
        new("LABEL", "表示名", ColumnType.Text),
    ];

    // 原価は見せない列、地域は編集させない列、表示名は表にない列
    private static readonly ScreenView View = new(
        "s1", new ScreenConfig("受注", "/orders", "c", new(SourceMode.Table, Table: "ORDERS", KeyColumns: ["ORDER_NO"]), Columns),
        DatabaseProvider.Oracle, [.. Columns.Where(x => x.Name != "COST")], [], new Dictionary<string, object?>());

    private static readonly UpdatePlan Plan = new(
        true, new(null, "ORDERS"),
        Columns.Where(x => x.Name != "LABEL").ToDictionary(x => x.Name, x => x.Name),
        ["ORDER_NO"], []);

    private static readonly IReadOnlySet<string> ReadOnly = new HashSet<string> { "REGION" };

    private static RowChange Update(string column, string? value, string? original = "x")
        => new("r1", "key", new Dictionary<string, string?> { [column] = value }, new Dictionary<string, string?> { [column] = original });

    private static RowChange Insert(params (string Column, string? Value)[] values)
        => new("n1", null, values.ToDictionary(x => x.Column, x => x.Value), new Dictionary<string, string?>());

    private static IReadOnlyList<ChangeError> Validate(ChangeSet changes, UpdatePlan? plan = null)
        => ChangeValidator.Validate(changes, View, plan ?? Plan, ReadOnly);

    private static ChangeSet Updates(params RowChange[] rows) => new([], rows, []);

    private static ChangeSet Inserts(params RowChange[] rows) => new(rows, [], []);

    [Theory]
    [InlineData("AMOUNT", "12a", "数値を入力してください。")]
    [InlineData("AMOUNT", "-1", "0 以上で入力してください。")]
    [InlineData("AMOUNT", "1000.5", "1000 以下で入力してください。")]
    [InlineData("DUE", "2026/02/01", "日付を入力してください。")]
    [InlineData("DUE", "2025-12-31", "2026-01-01 以上で入力してください。")]
    [InlineData("SHIPPED", "2026-02-01 10:00", "日時を入力してください。")]
    [InlineData("DONE", "はい", "「はい」か「いいえ」を選んでください。")]
    [InlineData("CUSTOMER", "東京都港区赤", "5 文字以内で入力してください。")]
    public void 型に合わない値と範囲外の値を理由つきで返す(string column, string value, string message)
    {
        var error = Assert.Single(Validate(Updates(Update(column, value))));

        Assert.Equal(new ChangeError("r1", column, message), error);
    }

    [Theory]
    [InlineData("AMOUNT", "1000")]
    [InlineData("AMOUNT", "-0")]
    [InlineData("AMOUNT", "0.000001")]
    [InlineData("DUE", "2026-02-29x")]
    [InlineData("SHIPPED", "2026-02-01T10:00")]
    [InlineData("SHIPPED", "2026-02-01T10:00:59.1234567")]
    [InlineData("DONE", "false")]
    [InlineData("CUSTOMER", "東京都港区")]
    public void 正しい値は受け付ける(string column, string value)
    {
        var errors = Validate(Updates(Update(column, value)));

        // 2026 年はうるう年ではない
        Assert.Equal(value == "2026-02-29x" ? 1 : 0, errors.Count);
    }

    [Fact]
    public void 空文字はNULLとして必須の検査にかかる()
    {
        Assert.Equal("入力してください。", Assert.Single(Validate(Updates(Update("CUSTOMER", "")))).Message);
        Assert.Equal("入力してください。", Assert.Single(Validate(Updates(Update("CUSTOMER", null)))).Message);
        Assert.Empty(Validate(Updates(Update("AMOUNT", ""))));
    }

    [Fact]
    public void 追加では必須の列を省略できない()
    {
        var error = Assert.Single(Validate(Inserts(Insert(("ORDER_NO", "1"), ("AMOUNT", "5")))));

        Assert.Equal(new ChangeError("n1", "CUSTOMER", "入力してください。"), error);
    }

    [Theory]
    [InlineData("COST")]
    [InlineData("UNKNOWN")]
    [InlineData("REGION")]
    [InlineData("MEMO")]
    [InlineData("LABEL")]
    [InlineData("ORDER_NO")]
    public void 見せない列と知らない列と編集させない列は同じ文言になる(string column)
    {
        var error = Assert.Single(Validate(Updates(Update(column, "1"))));

        Assert.Equal(new ChangeError("r1", column, "この列は編集できません。"), error);
    }

    [Fact]
    public void 元の値は変えた列の分だけ受け付ける()
    {
        var change = Update("AMOUNT", "5") with { Original = new Dictionary<string, string?> { ["AMOUNT"] = "1", ["COST"] = "3" } };

        Assert.Equal("COST", Assert.Single(Validate(Updates(change))).Column);
    }

    [Fact]
    public void キーの列は追加のときだけ受け付ける()
    {
        Assert.Empty(Validate(Inserts(Insert(("ORDER_NO", "1"), ("CUSTOMER", "a")))));
        Assert.Single(Validate(Updates(Update("ORDER_NO", "1"))));
    }

    [Fact]
    public void 自動採番のキーは追加でも受け付けない()
    {
        var plan = Plan with { GeneratedColumns = ["ORDER_NO"] };

        var error = Assert.Single(Validate(Inserts(Insert(("ORDER_NO", "1"), ("CUSTOMER", "a"))), plan));

        Assert.Equal("ORDER_NO", error.Column);
    }

    [Fact]
    public void 変更と削除には行の印が要り_同じ行は一度だけ扱う()
    {
        var noKey = Update("AMOUNT", "1") with { RowKey = null };
        var errors = Validate(new([], [noKey], [new("d1", "key", new Dictionary<string, string?>(), new Dictionary<string, string?>()), new("d2", "key", new Dictionary<string, string?>(), new Dictionary<string, string?>())]));

        Assert.Equal(
            [new("r1", null, "行を特定できません。"), new("d2", null, "同じ行が重複しています。")],
            errors);
    }

    [Fact]
    public void 千行を超える保存は受け付けない()
    {
        var rows = Enumerable.Range(0, ChangeValidator.MaxRows + 1)
            .Select(i => new RowChange($"d{i}", $"k{i}", new Dictionary<string, string?>(), new Dictionary<string, string?>())).ToList();

        var error = Assert.Single(Validate(new([], [], rows)));

        Assert.Equal(new ChangeError("", null, "一度に保存できるのは 1,000 行までです。"), error);
    }

    [Fact]
    public void 編集できない判定の画面では何も受け付けない()
    {
        var plan = Plan with { CanEdit = false };

        Assert.Equal("この画面は編集できません。", Assert.Single(Validate(Updates(Update("AMOUNT", "1")), plan)).Message);
    }
}
