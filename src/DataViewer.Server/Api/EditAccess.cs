using DataViewer.Core.Access;
using DataViewer.Core.Editing;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Server.Api;

/// <param name="EditableColumns">本人が変更できる、見える列。</param>
/// <param name="InsertColumns">行の追加で入力できる、見える列。</param>
/// <param name="Mode">sql なら、変更と削除で、見えるすべての列の元の値を送る。</param>
public sealed record EditInfo(
    bool CanEdit, bool CanInsert, bool CanDelete, IReadOnlyList<string> EditableColumns, IReadOnlyList<string> InsertColumns,
    IReadOnlyDictionary<string, ColumnValidation> Validation, UpdateMode Mode);

/// <summary>本人がこの画面で編集・追加・削除できるか。保存のたびにも同じ判定を使う。</summary>
internal sealed record EditAccess(UpdatePlan Plan, EditInfo Info)
{
    /// <summary>行の印を返す必要があるか。</summary>
    public bool NeedsRowKeys => Info.CanEdit || Info.CanDelete;

    /// <returns>編集を許可していない画面か、本人に何の権限もなければ null。</returns>
    public static EditAccess? For(ScreenView view, UserAccess access)
    {
        var edit = view.Config.Edit;
        if (!edit.Enabled || edit.Plan is not { CanEdit: true } plan || view.Config.Source.KeyColumns.Count == 0)
        {
            return null;
        }

        var hasRowFilter = view.RowFilters.Count > 0;
        // 管理者の SQL には行の制限を加えられないため、行の制限がある人は SQL で更新する画面を編集できない
        if (hasRowFilter && edit.Mode == UpdateMode.Sql)
        {
            return null;
        }

        // 更新用の SQL が見せない列を使うと、その列を NULL で上書きしてしまう（キーと版の列は行の印から入れる）
        if (edit.Mode == UpdateMode.Sql && UsesHiddenColumn(view))
        {
            return null;
        }

        var resource = new Resource(ResourceType.Screen, view.ScreenId);
        var editable = ChangeValidator.UpdatableColumns(view, plan, view.ReadOnlyColumns);
        var insertable = ChangeValidator.InsertableColumns(view, plan, view.ReadOnlyColumns);
        var keys = view.Config.Source.KeyColumns;
        // 行の制限がある人の追加は、入力したキーで、見られる範囲に入ったかを確かめる
        var canEnterKeys = keys.All(insertable.Contains);
        var info = new EditInfo(
            access.Can(resource, Right.Edit).IsAllowed && editable.Count > 0,
            edit.AllowInsert && access.Can(resource, Right.Insert).IsAllowed && insertable.Count > 0 && (!hasRowFilter || canEnterKeys),
            edit.AllowDelete && access.Can(resource, Right.Delete).IsAllowed,
            editable,
            insertable,
            view.Columns.Where(x => x.Validation is not null).ToDictionary(x => x.Name, x => x.Validation!, StringComparer.Ordinal),
            edit.Mode);
        return info is { CanEdit: false, CanInsert: false, CanDelete: false } ? null : new(plan, info);
    }

    private static bool UsesHiddenColumn(ScreenView view)
    {
        var edit = view.Config.Edit;
        var hidden = view.Config.Columns
            .Where(x => view.FindColumn(x.Name) is null && !view.Config.Source.KeyColumns.Contains(x.Name) && x.Name != edit.VersionColumn)
            .Select(x => x.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new[] { (edit.UpdateSql, SqlPart.Update), (edit.InsertSql, SqlPart.Insert), (edit.DeleteSql, SqlPart.Delete) }
            .Where(x => !string.IsNullOrWhiteSpace(x.Item1))
            .SelectMany(x => SqlTemplate.Parse(x.Item1!, view.Provider, x.Item2).ParameterNames)
            .Select(x => x.StartsWith("old_", StringComparison.OrdinalIgnoreCase) ? x[4..] : x)
            .Any(hidden.Contains);
    }
}
