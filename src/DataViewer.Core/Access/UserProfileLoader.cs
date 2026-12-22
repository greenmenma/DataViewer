using System.Globalization;
using DataViewer.Core.Queries;

namespace DataViewer.Core.Access;

/// <summary>取得元 1 つの結果。</summary>
/// <param name="Columns">SQL が返した列。</param>
/// <param name="Values">属性名と値。</param>
public sealed record UserSourceResult(
    IReadOnlyList<string> Columns, IReadOnlyDictionary<string, string?> Values, bool IsFound, string? Error);

/// <summary>外部 DB からユーザーの属性を取得する。失敗は例外にせず、結果に含める。</summary>
public sealed class UserProfileLoader(IExternalDatabase database, TimeProvider time)
{
    /// <param name="ct">時間切れを含む。中止されたら、残りは取得できなかったものとして扱う。</param>
    public async Task<UserProfile> LoadAsync(string userId, UserSourceConfig config, CancellationToken ct)
        => Combine(userId, await LoadSourcesAsync(userId, config, ct));

    public async Task<IReadOnlyList<UserSourceResult>> LoadSourcesAsync(
        string userId, UserSourceConfig config, CancellationToken ct)
        => await Task.WhenAll(config.Items.Select(x => LoadSourceAsync(userId, x, ct)));

    public static UserProfile Combine(string userId, IReadOnlyList<UserSourceResult> results)
    {
        var attributes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in results.SelectMany(x => x.Values))
        {
            if (string.IsNullOrEmpty(attributes.GetValueOrDefault(name)))
            {
                attributes[name] = value;
            }
        }

        // 取得した値で、ログイン中のユーザー ID を置き換えられないようにする
        attributes[UserAttributes.UserId] = userId;
        var displayName = attributes.GetValueOrDefault(UserAttributes.DisplayName);
        return new UserProfile(
            userId,
            string.IsNullOrEmpty(displayName) ? userId : displayName,
            attributes.GetValueOrDefault(UserAttributes.Department) ?? "",
            attributes,
            results.All(x => x.Error is null));
    }

    private async Task<UserSourceResult> LoadSourceAsync(string userId, UserSourceItem item, CancellationToken ct)
    {
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var result = await database.QueryAsync(
                item.ConnectionId,
                SqlTemplate.Parse(item.Sql),
                new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    [UserAttributes.UserId] = userId,
                    [UserAttributes.Today] = time.GetLocalNow().Date,
                },
                maxRows: 1,
                ct);
            var columns = result.Columns.ToList();
            foreach (var (column, attribute) in item.Mapping)
            {
                var index = columns.FindIndex(x => x.Equals(column, StringComparison.OrdinalIgnoreCase));
                if (index < 0)
                {
                    return new UserSourceResult(result.Columns, values, result.Rows.Count > 0, $"列「{column}」が結果にありません。");
                }

                if (result.Rows.Count > 0)
                {
                    values[attribute] = ToText(result.Rows[0][index]);
                }
            }

            return new UserSourceResult(result.Columns, values, result.Rows.Count > 0, null);
        }
        catch (Exception ex) when (ex is ExternalDatabaseException or SqlTemplateException or OperationCanceledException)
        {
            return new UserSourceResult([], values, false,
                ex is OperationCanceledException ? "時間内に応答がありませんでした。" : ex.Message);
        }
    }

    /// <summary>DB の値を、比較と表示に使う文字にする。</summary>
    public static string? ToText(object? value) => value switch
    {
        null => null,
        DateTime { TimeOfDay.Ticks: 0 } date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime date => date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        // 固定長の列は、後ろに空白が付く
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)?.TrimEnd(),
    };
}
