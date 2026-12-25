using System.Globalization;
using System.Text.Json;
using DataViewer.Core.Access;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Server.Access;

/// <summary>列の値を、マスタや Active Directory の文字に置き換えるための対応表。</summary>
/// <remarks>対応表には見せない行の値も含まれるため、そのまま画面に渡さず、見せる行にある値の分だけを渡す。</remarks>
public sealed partial class ColumnDisplays(
    IExternalDatabase database, IDirectoryUsers directory, TimeProvider time, ILogger<ColumnDisplays> logger)
{
    /// <summary>マスタから読む行数の上限。</summary>
    public const int MaxRows = 50_000;

    private const int MaxEntries = 100;

    // 対応表が届かなくても、一覧は値のままで出す
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(12);

    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan DirectoryLifetime = TimeSpan.FromHours(1);

    private static readonly TimeSpan FailedLifetime = TimeSpan.FromSeconds(30);

    private readonly Dictionary<string, Entry> _entries = [];
    private readonly Lock _lock = new();

    /// <returns>置き換えない列か、対応表を取れなければ null。</returns>
    public async Task<IReadOnlyDictionary<string, string>?> FindAsync(ScreenView view, ScreenColumn column, CancellationToken ct)
    {
        if (column.Display is not { } display)
        {
            return null;
        }

        var connectionId = display.ConnectionId ?? view.Config.ConnectionId;
        var key = display.Source == DisplaySource.Sql
            ? JsonSerializer.Serialize(new { connectionId, display.Sql, column.Type, Parameters = UsedParameters(display.Sql ?? "", view) })
            : display.Source.ToString();
        var lifetime = display.Source == DisplaySource.Sql ? Lifetime : DirectoryLifetime;
        try
        {
            return await GetOrStart(key, lifetime, () => display.Source == DisplaySource.Sql
                ? QueryAsync(connectionId, display.Sql ?? "", view.UserParameters, new TrimmedComparer(OptionComparer.For(column.Type)))
                : ListAsync(display.Source)).WaitAsync(Wait, time, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            LogFailed(logger, view.Config.Name, column.Name, ex.Message);
            return null;
        }
    }

    /// <summary>SQL が使う本人の情報。使わないものまで見分けると、共通のマスタを利用者ごとに読んでしまう。</summary>
    private static Dictionary<string, object?> UsedParameters(string sql, ScreenView view)
        => view.UserParameters.Where(x => sql.Contains(":" + x.Key, StringComparison.OrdinalIgnoreCase)).ToDictionary();

    /// <summary>見せる行の分だけの対応表。列名ごとに、元の値と表示する文字。</summary>
    public async Task<Dictionary<string, Dictionary<string, string>>?> LabelsAsync(
        ScreenView view, IReadOnlyList<string> columns, IReadOnlyList<IReadOnlyList<string?>> rows, CancellationToken ct)
    {
        Dictionary<string, Dictionary<string, string>>? labels = null;
        for (var i = 0; i < columns.Count; i++)
        {
            if (rows.Count > 0 && await FindAsync(view, view.FindColumn(columns[i])!, ct) is { } map)
            {
                (labels ??= [])[columns[i]] = Pick(map, rows.Select(x => x[i]));
            }
        }

        return labels;
    }

    /// <summary>対応表から、指定した値の分だけを取り出す。</summary>
    public static Dictionary<string, string> Pick(IReadOnlyDictionary<string, string> map, IEnumerable<string?> values)
    {
        var picked = new Dictionary<string, string>();
        foreach (var value in values.OfType<string>().Distinct())
        {
            if (map.TryGetValue(value, out var label))
            {
                picked[value] = label;
            }
        }

        return picked;
    }

    private Task<IReadOnlyDictionary<string, string>> GetOrStart(
        string key, TimeSpan lifetime, Func<Task<IReadOnlyDictionary<string, string>>> load)
    {
        lock (_lock)
        {
            var now = time.GetUtcNow();
            if (_entries.TryGetValue(key, out var entry)
                && (!entry.Work.IsCompleted || now < entry.StartedAt + (entry.Work.IsCompletedSuccessfully ? lifetime : FailedLifetime)))
            {
                return entry.Work;
            }

            if (_entries.Count >= MaxEntries)
            {
                _entries.Clear();
            }

            // 1 つの要求が中止されても、まとめて待っているほかの要求のために続ける
            var work = Task.Run(load);
            _entries[key] = new Entry(now, work);
            return work;
        }
    }

    private async Task<IReadOnlyDictionary<string, string>> QueryAsync(
        string connectionId, string sql, IReadOnlyDictionary<string, object?> parameters, IEqualityComparer<string> comparer)
    {
        var result = await database.QueryAsync(connectionId, sql, parameters, MaxRows, CancellationToken.None);
        return ToMap(result.Rows.Select(x => (UserProfileLoader.ToText(x[0]), UserProfileLoader.ToText(x[^1]))), comparer);
    }

    private async Task<IReadOnlyDictionary<string, string>> ListAsync(DisplaySource source)
        => ToMap((await directory.ListAsync(CancellationToken.None)).Select(x => (
            (string?)x.Account, source == DisplaySource.DirectoryName ? x.DisplayName : x.Department)), new AccountComparer());

    private static Dictionary<string, string> ToMap(IEnumerable<(string? Value, string? Label)> items, IEqualityComparer<string> comparer)
    {
        var map = new Dictionary<string, string>(comparer);
        foreach (var (value, label) in items)
        {
            if (!string.IsNullOrEmpty(value) && !string.IsNullOrEmpty(label))
            {
                map.TryAdd(value, label);
            }
        }

        return map;
    }

    [LoggerMessage(LogLevel.Warning, "表示の置き換えを取得できないため、値のまま出します。画面「{Screen}」の列「{Column}」：{Reason}")]
    private static partial void LogFailed(ILogger logger, string screen, string column, string reason);

    private sealed record Entry(DateTimeOffset StartedAt, Task<IReadOnlyDictionary<string, string>> Work);

    /// <summary>固定長の列は後ろに空白が付くため、除いて比べる。</summary>
    private sealed class TrimmedComparer(IEqualityComparer<string> inner) : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) => inner.Equals(x?.TrimEnd(), y?.TrimEnd());

        public int GetHashCode(string obj) => inner.GetHashCode(obj.TrimEnd());
    }

    /// <summary>「DOMAIN\taro」「taro@example.co.jp」「TARO」を同じ人とみなす。</summary>
    private sealed class AccountComparer : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) => string.Equals(Key(x), Key(y), StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(string obj) => Key(obj)?.GetHashCode(StringComparison.OrdinalIgnoreCase) ?? 0;

        private static string? Key(string? value) => value?.Trim().Split('\\')[^1].Split('@')[0];
    }
}

/// <summary>
/// 値の比べ方。数値は「1」と「1.00」を、日付は「2026-04-01」と「2026-04-01T00:00:00」を、
/// はい/いいえは「1」と「True」と「true」を同じとみなす。
/// </summary>
internal sealed class OptionComparer : IEqualityComparer<string>
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static readonly OptionComparer Number = new(NumberKey);

    private static readonly OptionComparer Date = new(DateKey);

    private static readonly OptionComparer Boolean = new(BooleanKey);

    private readonly Func<string?, string?> _key;

    private OptionComparer(Func<string?, string?> key) => _key = key;

    public static IEqualityComparer<string> For(ColumnType type) => type switch
    {
        ColumnType.Number => Number,
        ColumnType.Date or ColumnType.DateTime => Date,
        ColumnType.Boolean => Boolean,
        _ => StringComparer.Ordinal,
    };

    public bool Equals(string? x, string? y) => string.Equals(_key(x), _key(y), StringComparison.Ordinal);

    public int GetHashCode(string obj) => _key(obj)?.GetHashCode(StringComparison.Ordinal) ?? 0;

    private static string? NumberKey(string? value)
        => decimal.TryParse(value, NumberStyles.Float, Invariant, out var number) ? number.ToString("G29", Invariant) : value;

    // 時差の付いた値は、どの地域の時刻か決められないため、文字のまま比べる
    private static string? DateKey(string? value)
        => DateTime.TryParse(value, Invariant, DateTimeStyles.None, out var date) && date.Kind == DateTimeKind.Unspecified
            ? date.ToString("yyyy-MM-ddTHH:mm:ss", Invariant)
            : value;

    private static string? BooleanKey(string? value) => value?.ToUpperInvariant() switch
    {
        "1" or "TRUE" => "true",
        "0" or "FALSE" => "false",
        _ => value,
    };
}
