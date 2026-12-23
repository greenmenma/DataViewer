using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Editing;

/// <summary>保存の要求を、実行する手順に並べる。</summary>
public static class ChangeSteps
{
    /// <summary>削除、変更、追加の順に並べる（キーを入れ替える操作でも、一意の制約に反しないように）。</summary>
    /// <param name="keys">変更と削除の行の印。ClientId ごと。</param>
    public static List<WriteStep> Build(ChangeCompiler compiler, ScreenView view, ChangeSet changes, IReadOnlyDictionary<string, RowKey> keys)
    {
        var restricted = view.RowFilters.Count > 0;
        var isTable = view.Config.Edit.Mode != UpdateMode.Sql;
        var steps = new List<WriteStep>();
        foreach (var row in changes.Deletes)
        {
            var key = keys[row.ClientId];
            steps.Add(new(row.ClientId, compiler.Delete(row, key),
                CheckBefore: restricted ? compiler.IsVisible(key) : null,
                ReadCurrent: isTable ? compiler.ReadCurrent(key, ConflictColumns(row)) : null,
                Lock: restricted && isTable ? compiler.Lock(key) : null));
        }

        foreach (var row in changes.Updates)
        {
            var key = keys[row.ClientId];
            steps.Add(new(row.ClientId, compiler.Update(row, key),
                CheckBefore: restricted ? compiler.IsVisible(key) : null,
                CheckAfter: restricted ? compiler.IsVisible(key) : null,
                ReadCurrent: isTable ? compiler.ReadCurrent(key, ConflictColumns(row)) : null,
                ReadAfter: compiler.ReadAfter(key)));
        }

        steps.AddRange(changes.Inserts.Select(row => new WriteStep(row.ClientId, compiler.Insert(row),
            CheckAfter: restricted ? compiler.IsVisible(row) : null)));
        return steps;
    }

    /// <summary>
    /// 競合のときに見比べる列。変更では変えた列、削除では元の値を送った列。ReadCurrent はこの順に値を返す
    /// （列がなければキーの列を読み、版の列があれば最後に加える）。
    /// </summary>
    public static IReadOnlyList<string> ConflictColumns(RowChange row) => [.. (row.Values.Count > 0 ? row.Values : row.Original).Keys];
}
