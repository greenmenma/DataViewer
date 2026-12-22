using DataViewer.Core.Configuration;
using DataViewer.Core.Editing;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Server.Api.Admin;

/// <summary>検索画面の定義から、実物の DB を調べて更新方法を判定する。</summary>
internal static class UpdatePlanning
{
    /// <exception cref="ExternalDatabaseException">接続できない。</exception>
    /// <exception cref="QueryTimeoutException">時間切れ。</exception>
    public static async Task<UpdatePlan> PlanAsync(
        ScreenView view, DateOnly today, IScreenDatabase database, IExternalDatabase external, CancellationToken ct)
    {
        var config = view.Config;
        if (config.Columns.Count == 0)
        {
            return Fail("試し実行をして列を決めてから判定してください。");
        }

        IReadOnlyList<ScreenResultColumn> described = [];
        if (config.Edit.Mode == UpdateMode.Auto)
        {
            try
            {
                described = await database.DescribeAsync(
                    config.ConnectionId, new ScreenQuery(view, new FilterGroup(FilterOp.And, []), today).Describe(), config.Source.TimeoutSeconds, ct);
            }
            catch (QueryFailedException ex)
            {
                return Fail($"SQL から列の情報を読めません。更新先の表を指定してください。{ex.Message}");
            }
        }

        var target = UpdatePlanner.FindTarget(config, described);
        var table = target is null || config.Edit.Mode == UpdateMode.Sql
            ? null
            : await TableCatalog.DescribeTableAsync(external, config.ConnectionId, view.Provider, target, ct);
        return UpdatePlanner.Plan(config, described, table);
    }

    /// <summary>管理者に見せる、追加・変更・削除の SQL。値はパラメーターの名前のまま。</summary>
    public static IReadOnlyList<string> Sql(ScreenView view, UpdatePlan plan, DateOnly today)
    {
        if (!plan.CanEdit)
        {
            return [];
        }

        var config = view.Config;
        var compiler = new ChangeCompiler(view, plan, today);
        var none = new HashSet<string>();
        var key = new RowKey(
            [.. config.Source.KeyColumns.Select(x => new CursorValue("", view.FindColumn(x)?.DbType))],
            config.Edit.VersionColumn is null ? null : new CursorValue("", null));
        var updatable = ChangeValidator.UpdatableColumns(view, plan, none);
        var sql = new List<string>();
        if (updatable.Count > 0)
        {
            sql.Add(compiler.Update(Row(updatable, original: config.Edit.VersionColumn is null), key).Text);
        }

        if (config.Edit.AllowInsert)
        {
            sql.Add(compiler.Insert(Row(ChangeValidator.InsertableColumns(view, plan, none), original: false)).Text);
        }

        if (config.Edit.AllowDelete)
        {
            sql.Add(compiler.Delete(Row([], original: false), key).Text);
        }

        return sql;

        // 値を空でない文字にして、比べる条件も含めた形を見せる
        static RowChange Row(IReadOnlyList<string> columns, bool original)
            => new("", "", columns.ToDictionary(x => x, string? (_) => "x"),
                original ? columns.ToDictionary(x => x, string? (_) => "x") : new Dictionary<string, string?>());
    }

    private static UpdatePlan Fail(string reason) => new(false, null, new Dictionary<string, string>(), [], [reason]);
}
