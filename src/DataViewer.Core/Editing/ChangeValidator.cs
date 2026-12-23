using DataViewer.Core.Screens;

namespace DataViewer.Core.Editing;

/// <summary>保存の要求の値を確かめる。DB には接続しない。</summary>
public static class ChangeValidator
{
    public const int MaxRows = 1_000;

    private const string NotEditable = "この列は編集できません。";

    /// <summary>本人が変更できる列。見える列のうち、編集を許可し、自動でも制限でも止めていない列。</summary>
    public static IReadOnlyList<string> UpdatableColumns(ScreenView view, UpdatePlan plan, IReadOnlySet<string> readOnlyColumns)
        => [.. view.Columns.Where(x => x.Editable && plan.ColumnMap.ContainsKey(x.Name)
            && !plan.ReadOnlyColumns.Contains(x.Name) && !readOnlyColumns.Contains(x.Name)).Select(x => x.Name)];

    /// <summary>行の追加で入力できる列。キーは、自動採番でなければ入力できる。</summary>
    public static IReadOnlyList<string> InsertableColumns(ScreenView view, UpdatePlan plan, IReadOnlySet<string> readOnlyColumns)
    {
        var keys = view.Config.Source.KeyColumns;
        return [.. view.Columns
            .Where(x => plan.ColumnMap.ContainsKey(x.Name) && !plan.GeneratedColumns.Contains(x.Name) && !readOnlyColumns.Contains(x.Name)
                && (keys.Contains(x.Name) || x.Editable && !plan.ReadOnlyColumns.Contains(x.Name)))
            .Select(x => x.Name)];
    }

    /// <param name="readOnlyColumns">本人のグループの「編集させない列」。</param>
    public static IReadOnlyList<ChangeError> Validate(ChangeSet changes, ScreenView view, UpdatePlan plan, IReadOnlySet<string> readOnlyColumns)
    {
        if (!plan.CanEdit)
        {
            return [new("", null, "この画面は編集できません。")];
        }

        if (changes.Count > MaxRows)
        {
            return [new("", null, $"一度に保存できるのは {MaxRows:N0} 行までです。")];
        }

        var errors = new List<ChangeError>();
        // 結果とエラーを行の名前で返すため、名前が重なると別の行の印で実行してしまう
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in changes.Inserts.Concat(changes.Updates).Concat(changes.Deletes).Where(x => !ids.Add(x.ClientId)))
        {
            errors.Add(new(row.ClientId, null, "同じ名前の行が重複しています。"));
        }

        var insertable = InsertableColumns(view, plan, readOnlyColumns).ToHashSet(StringComparer.Ordinal);
        var updatable = UpdatableColumns(view, plan, readOnlyColumns).ToHashSet(StringComparer.Ordinal);
        foreach (var row in changes.Inserts)
        {
            if (row.Values.Values.All(string.IsNullOrEmpty))
            {
                errors.Add(new(row.ClientId, null, "値を入力してください。"));
                continue;
            }

            CheckValues(row, insertable, view, errors);
            // 空の値は CheckValues で示すため、ここでは省略された列だけを示す。キーの値がなければ行を特定できない
            var keys = view.Config.Source.KeyColumns;
            errors.AddRange(insertable
                .Where(x => !row.Values.ContainsKey(x) && (keys.Contains(x) || view.FindColumn(x)?.Validation?.Required == true))
                .Select(x => new ChangeError(row.ClientId, x, "入力してください。")));
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in changes.Updates.Concat(changes.Deletes))
        {
            if (string.IsNullOrEmpty(row.RowKey))
            {
                errors.Add(new(row.ClientId, null, "行を特定できません。"));
                continue;
            }

            if (!seen.Add(row.RowKey))
            {
                errors.Add(new(row.ClientId, null, "同じ行が重複しています。"));
                continue;
            }

            var isUpdate = changes.Updates.Contains(row);
            if (isUpdate)
            {
                if (row.Values.Count == 0)
                {
                    errors.Add(new(row.ClientId, null, "変更した列がありません。"));
                }

                CheckValues(row, updatable, view, errors);
            }

            // SQL で更新する画面では、変えていない列の値も SQL に渡すため、見えるすべての列の元の値を受け付ける。
            // 表を更新する画面の削除では、競合の確認のために、変更できる列の元の値を受け付ける
            var isSql = view.Config.Edit.Mode == UpdateMode.Sql;
            foreach (var name in row.Original.Keys.Where(x =>
                isSql ? view.FindColumn(x) is null : isUpdate ? !row.Values.ContainsKey(x) : !updatable.Contains(x)))
            {
                errors.Add(new(row.ClientId, name, NotEditable));
            }
        }

        return errors;
    }

    private static void CheckValues(RowChange row, HashSet<string> allowed, ScreenView view, List<ChangeError> errors)
    {
        foreach (var (name, value) in row.Values)
        {
            if (!allowed.Contains(name))
            {
                errors.Add(new(row.ClientId, name, NotEditable));
                continue;
            }

            var column = view.FindColumn(name)!;
            var isKey = view.Config.Source.KeyColumns.Contains(name);
            if (string.IsNullOrEmpty(value))
            {
                if (column.Validation?.Required == true || isKey)
                {
                    errors.Add(new(row.ClientId, name, "入力してください。"));
                }

                continue;
            }

            if ((EditValue.FormatError(column.Type, value) ?? EditValue.RuleError(column, value)) is { } message)
            {
                errors.Add(new(row.ClientId, name, message));
            }
        }
    }
}
