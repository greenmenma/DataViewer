using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Exporting;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using DataViewer.Server.Access;

namespace DataViewer.Server.Api;

/// <summary>検索・出力・印刷に共通の、入力の検査と準備。</summary>
internal static partial class OutputRequest
{
    /// <summary>見えない列や、並べ替えできない列を指定していれば、画面が古い。</summary>
    public static void CheckVisible(IReadOnlyList<string> columns, IReadOnlyList<SortKey> sort, ScreenView view)
    {
        if (columns.Any(x => view.FindColumn(x) is null) || sort.Any(x => view.FindColumn(x.Column) is not { Sortable: true }))
        {
            throw ScreenRequestException.Changed();
        }
    }

    /// <summary>列と並び順の指定の誤り。</summary>
    public static ConfigError? Validate(IReadOnlyList<string> columns, IReadOnlyList<SortKey> sort)
        => columns switch
        {
            { Count: 0 } => new("columns", "表示する列を 1 つ以上選んでください。"),
            _ when columns.Distinct().Count() < columns.Count => new("columns", "同じ列が重なっています。"),
            _ when sort.Count > ScreenValidator.MaxSortKeys
                => new("sort", $"並べ替えは {ScreenValidator.MaxSortKeys} 列までにしてください。"),
            _ when sort.DistinctBy(x => x.Column).Count() < sort.Count => new("sort", "並べ替えに同じ列が重なっています。"),
            _ => null,
        };

    /// <summary>CheckVisible と Validate の両方。</summary>
    public static void Check(IReadOnlyList<string> columns, IReadOnlyList<SortKey> sort, ScreenView view)
    {
        CheckVisible(columns, sort, view);
        if (Validate(columns, sort) is { } error)
        {
            throw new ConfigValidationException([error]);
        }
    }

    /// <summary>本人がその権限を持つか確かめる。なければ記録して 403 にする。</summary>
    public static async Task RequireAsync(OpenedScreen screen, HttpContext context, Right right)
    {
        var access = context.GetUserAccess();
        if (!access.Can(new Resource(ResourceType.Screen, screen.View.ScreenId), right).IsAllowed)
        {
            await context.RequestServices.GetRequiredService<AccessLogger>()
                .DeniedAsync(access.Profile.UserId, screen.View.Config.Path, ApiProblems.PermissionDenied);
            throw new ScreenRequestException(StatusCodes.Status403Forbidden, ApiProblems.PermissionDenied);
        }
    }

    /// <summary>選択肢の SQL を実行する。値が空の行は除き、表示名がなければ値を使う。</summary>
    /// <exception cref="ExternalDatabaseException">接続できない。</exception>
    /// <exception cref="SqlTemplateException">SQL の誤り。</exception>
    public static async Task<List<OptionItem>> QueryOptionsAsync(
        OpenedScreen screen, string sql, IExternalDatabase database, int maxRows, CancellationToken ct)
    {
        var result = await database.QueryAsync(screen.View.Config.ConnectionId, sql, screen.View.UserParameters, maxRows, ct);
        return [.. result.Rows
            .Select(x => (Value: UserProfileLoader.ToText(x[0]), Label: UserProfileLoader.ToText(x[^1])))
            .Where(x => !string.IsNullOrEmpty(x.Value))
            .Select(x => new OptionItem(x.Value!, string.IsNullOrEmpty(x.Label) ? x.Value! : x.Label))];
    }

    /// <summary>出力する列。選択肢は表示名に変えるため先に取る（DB から取れなければ、その列は値のまま出す）。</summary>
    public static async Task<IReadOnlyList<ExportColumn>> ExportColumnsAsync(
        OpenedScreen screen, IReadOnlyList<string> names, IExternalDatabase database, ILogger logger, CancellationToken ct)
    {
        var columns = new List<ExportColumn>();
        foreach (var name in names)
        {
            var definition = screen.View.FindColumn(name)!;
            IReadOnlyList<OptionItem>? items = definition.Options switch
            {
                null => null,
                { Sql.Length: > 0 } options => await TryQueryOptionsAsync(options.Sql),
                var options => options.Items,
            };
            var labels = items is null ? null : new Dictionary<string, string>(OptionComparer.For(definition.Type));
            foreach (var item in items ?? [])
            {
                labels!.TryAdd(item.Value, item.Label);
            }

            columns.Add(new ExportColumn(definition.Name, definition.Label, definition.Type, definition.Format, labels, definition.Width));
        }

        return columns;

        async Task<IReadOnlyList<OptionItem>?> TryQueryOptionsAsync(string sql)
        {
            try
            {
                return await QueryOptionsAsync(screen, sql, database, ScreensApi.MaxOptions, ct);
            }
            catch (Exception ex) when (ex is ExternalDatabaseException or SqlTemplateException)
            {
                LogOptionsFailed(logger, screen.View.Config.Name, ex.Message);
                return null;
            }
        }
    }

    [LoggerMessage(LogLevel.Warning, "出力の選択肢を取得できないため、値のまま出します。画面「{Screen}」：{Reason}")]
    private static partial void LogOptionsFailed(ILogger logger, string screen, string reason);

    /// <summary>選択肢の値と一覧の値を比べる。数値は「1」と「1.00」を同じとみなす。</summary>
    private sealed class OptionComparer : IEqualityComparer<string>
    {
        private static readonly OptionComparer Number = new();

        public static IEqualityComparer<string> For(ColumnType type) => type == ColumnType.Number ? Number : StringComparer.Ordinal;

        public bool Equals(string? x, string? y) => string.Equals(Key(x), Key(y), StringComparison.Ordinal);

        public int GetHashCode(string obj) => Key(obj)?.GetHashCode(StringComparison.Ordinal) ?? 0;

        private static string? Key(string? value)
            => decimal.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number)
                ? number.ToString("G29", System.Globalization.CultureInfo.InvariantCulture)
                : value;
    }
}
