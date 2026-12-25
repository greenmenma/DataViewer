using DataViewer.Core.Editing;
using DataViewer.Core.Configuration;

namespace DataViewer.Core.Screens;

public enum SourceMode
{
    /// <summary>表かビューの名前を指定する。</summary>
    Table,

    /// <summary>SELECT 文を書く。</summary>
    Sql,
}

public enum ColumnType
{
    Text,
    Number,
    Date,
    DateTime,
    Boolean,
}

public enum PagingMode
{
    /// <summary>スクロールに合わせて続きを読む。</summary>
    Infinite,

    /// <summary>ページを切り替える。</summary>
    Page,
}

public enum Aggregate
{
    Sum,
    Avg,
    Min,
    Max,
    Count,
}

public enum SortDirection
{
    Asc,
    Desc,
}

/// <summary>検索画面 1 つの定義。項目を増やすときは、省略されても読めるように既定値を付ける。</summary>
/// <param name="SearchOnOpen">画面を開いたときに、条件なしで検索するか。しなければ「検索」を押すまで DB に問い合わせない。</param>
/// <param name="Path">画面の URL。メニューのページと同じ規則に従う。</param>
public sealed record ScreenConfig(
    string Name,
    string Path,
    string ConnectionId,
    ScreenSource Source,
    IReadOnlyList<ScreenColumn> Columns,
    IReadOnlyList<SortKey> InitialSort = null!,
    ScreenPaging Paging = null!,
    bool ShowTotals = false,
    IReadOnlyList<ScreenRestriction> Restrictions = null!,
    int SchemaVersion = 1,
    ScreenEdit Edit = null!,
    GanttConfig Gantt = null!,
    bool SearchOnOpen = false)
{
    public string Name { get; init; } = Name ?? "";

    public string Path { get; init; } = Path ?? "";

    public string ConnectionId { get; init; } = ConnectionId ?? "";

    public ScreenSource Source { get; init; } = Source ?? new(SourceMode.Table);

    public IReadOnlyList<ScreenColumn> Columns { get; init; } = Columns.WithoutNulls();

    public IReadOnlyList<SortKey> InitialSort { get; init; } = InitialSort.WithoutNulls();

    public ScreenPaging Paging { get; init; } = Paging ?? new(PagingMode.Infinite);

    public IReadOnlyList<ScreenRestriction> Restrictions { get; init; } = Restrictions.WithoutNulls();

    public ScreenEdit Edit { get; init; } = Edit ?? new();

    public GanttConfig Gantt { get; init; } = Gantt ?? new();
}

/// <param name="WithClause">WITH 句。先頭の WITH は含めない。</param>
/// <param name="KeyColumns">行を一意にする列。続きの行を抜けなく読むために使う。</param>
public sealed record ScreenSource(
    SourceMode Mode,
    string? Schema = null,
    string? Table = null,
    string WithClause = "",
    string Sql = "",
    int TimeoutSeconds = 30,
    IReadOnlyList<string> KeyColumns = null!)
{
    public string WithClause { get; init; } = WithClause ?? "";

    public string Sql { get; init; } = Sql ?? "";

    public IReadOnlyList<string> KeyColumns { get; init; } = KeyColumns.WithoutNulls();
}

/// <param name="DbType">DB 上の型の名前。試し実行で分かったもの。</param>
/// <param name="FilterExpression">「{{filter}}」の位置で使う列名や式。</param>
public sealed record ScreenColumn(
    string Name,
    string Label,
    ColumnType Type,
    string? DbType = null,
    string? Format = null,
    int Width = 120,
    bool Visible = true,
    bool Pinned = false,
    bool Filterable = true,
    bool Sortable = true,
    string? FilterExpression = null,
    ColumnOptions? Options = null,
    Aggregate? Aggregate = null,
    bool Editable = true,
    ColumnValidation? Validation = null,
    ColumnDisplay? Display = null,
    ColumnLink? Link = null)
{
    public string Name { get; init; } = Name ?? "";

    public string Label { get; init; } = Label ?? "";
}

public enum DisplaySource
{
    /// <summary>マスタなどから、値と表示する文字の 2 列を返す SQL。</summary>
    Sql,

    /// <summary>値をアカウント名とみなした、Active Directory の表示名。</summary>
    DirectoryName,

    /// <summary>値をアカウント名とみなした、Active Directory の部署。</summary>
    DirectoryDepartment,
}

/// <summary>一覧、出力、印刷で、値の代わりに見せる文字。検索条件と編集では元の値を使う。</summary>
/// <param name="ConnectionId">SQL を実行する接続。null なら画面と同じ接続。</param>
/// <param name="Sql">1 列目を値、2 列目を表示する文字とする SELECT 文。</param>
public sealed record ColumnDisplay(DisplaySource Source, string? ConnectionId = null, string? Sql = null);

/// <summary>値を押したときに開く先。</summary>
/// <param name="Url">「{列名}」の部分を、その行の値に置き換える。</param>
public sealed record ColumnLink(string Url, bool NewTab = true)
{
    public string Url { get; init; } = Url ?? "";
}

/// <summary>編集した値の検査。画面とサーバーの両方で同じ規則を使う。</summary>
/// <param name="MaxLength">文字の列の最大文字数。</param>
/// <param name="Min">数値と日付の列の最小値。数値は「.」区切り、日付は「yyyy-MM-dd」の形。</param>
public sealed record ColumnValidation(bool Required = false, int? MaxLength = null, string? Min = null, string? Max = null);

/// <summary>値の選択肢。固定の一覧か SQL のどちらか一方。</summary>
/// <param name="Sql">1 列目を値、2 列目を表示名とする SELECT 文。</param>
public sealed record ColumnOptions(IReadOnlyList<OptionItem> Items = null!, string? Sql = null)
{
    public IReadOnlyList<OptionItem> Items { get; init; } = Items.WithoutNulls();
}

public sealed record OptionItem(string Value, string Label)
{
    public string Value { get; init; } = Value ?? "";

    public string Label { get; init; } = Label ?? "";
}

public sealed record SortKey(string Column, SortDirection Direction)
{
    public string Column { get; init; } = Column ?? "";
}

/// <summary>一覧での編集の設定。省略されたら編集を許可しない。</summary>
/// <param name="VersionColumn">競合の確認に使う列（更新日時や rowversion など）。null なら変えた列の元の値で確かめる。</param>
/// <param name="LogValues">変更の記録に、元の値と新しい値を残すか。</param>
/// <param name="Plan">保存のときにサーバーが判定した更新方法。画面から送られた値は使わない。</param>
public sealed record ScreenEdit(
    bool Enabled = false,
    bool AllowInsert = false,
    bool AllowDelete = false,
    UpdateMode Mode = UpdateMode.Auto,
    TargetTable? Table = null,
    string? VersionColumn = null,
    string? InsertSql = null,
    string? UpdateSql = null,
    string? DeleteSql = null,
    bool LogValues = false,
    UpdatePlan? Plan = null);

/// <param name="PageSize">1 ページの行数。続きを読む方式では使わない。</param>
public sealed record ScreenPaging(PagingMode Mode, int PageSize = 100);

/// <summary>グループの人に見せない列と行。</summary>
/// <param name="ReadOnlyColumns">編集させない列。</param>
/// <param name="RowFilterSql">見られる行の条件。空なら制限しない。</param>
public sealed record ScreenRestriction(
    string GroupId,
    IReadOnlyList<string> HiddenColumns = null!,
    IReadOnlyList<string> ReadOnlyColumns = null!,
    string? RowFilterSql = null)
{
    public string GroupId { get; init; } = GroupId ?? "";

    public IReadOnlyList<string> HiddenColumns { get; init; } = HiddenColumns.WithoutNulls();

    public IReadOnlyList<string> ReadOnlyColumns { get; init; } = ReadOnlyColumns.WithoutNulls();
}
