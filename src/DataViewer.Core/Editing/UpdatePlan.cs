namespace DataViewer.Core.Editing;

/// <summary>編集した内容を DB に書く方法。</summary>
public enum UpdateMode
{
    /// <summary>検索の定義から、更新先の表を自動で判定する。</summary>
    Auto,

    /// <summary>管理者が指定した表を更新する。</summary>
    Table,

    /// <summary>管理者が書いた追加・変更・削除の SQL を使う。</summary>
    Sql,
}

/// <param name="Schema">所有者（スキーマ）。null なら接続するユーザーの既定。</param>
public sealed record TargetTable(string? Schema, string Name);

/// <summary>カタログから調べた、更新先の表の情報。</summary>
/// <param name="Columns">表の列名。</param>
/// <param name="PrimaryKey">主キーの列名。順番どおり。</param>
/// <param name="GeneratedColumns">計算列や自動採番など、値を入れられない列。</param>
public sealed record TableInfo(IReadOnlyList<string> Columns, IReadOnlyList<string> PrimaryKey, IReadOnlySet<string> GeneratedColumns);

/// <summary>更新方法の判定の結果。</summary>
/// <param name="CanEdit">偽なら、Reasons に理由がある。</param>
/// <param name="Table">更新先の表。SQL で更新するときは null。</param>
/// <param name="ColumnMap">一覧の列名から表の列名への対応。ここにない列は編集できない。</param>
/// <param name="ReadOnlyColumns">自動で編集できないとした列（計算列、自動採番、長い文字、キー）。</param>
/// <param name="GeneratedColumns">値を入れられない列（計算列、自動採番）。行の追加でも入力できない。</param>
public sealed record UpdatePlan(
    bool CanEdit,
    TargetTable? Table,
    IReadOnlyDictionary<string, string> ColumnMap,
    IReadOnlyList<string> ReadOnlyColumns,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<string> GeneratedColumns = null!)
{
    public IReadOnlyList<string> GeneratedColumns { get; init; } = GeneratedColumns ?? [];
}
