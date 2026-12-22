using DataViewer.Core.Screens;

namespace DataViewer.Core.Editing;

/// <summary>1 行を見分ける値。画面には暗号化して渡す（見せない列がキーのことがあるため）。</summary>
/// <param name="Keys">行を一意にする列の値。定義の keyColumns と同じ順。</param>
/// <param name="Version">競合の確認に使う列の値。版の列がなければ null。</param>
public sealed record RowKey(IReadOnlyList<CursorValue> Keys, CursorValue? Version);
