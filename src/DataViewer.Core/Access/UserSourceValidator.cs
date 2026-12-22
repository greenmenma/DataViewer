using DataViewer.Core.Configuration;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;

namespace DataViewer.Core.Access;

/// <summary>ユーザー情報の取得元の入力内容と、ほかの設定との関係を確かめる。</summary>
public sealed class UserSourceValidator : IConfigValidator
{
    public static IEnumerable<ConfigError> ValidateInput(UserSourceConfig config, ConfigSnapshot snapshot)
    {
        for (var i = 0; i < config.Items.Count; i++)
        {
            var item = config.Items[i];
            if (SqlInput.Validate(item.Sql, snapshot.ProviderOf(item.ConnectionId), [UserAttributes.UserId, UserAttributes.Today], [UserAttributes.UserId]) is { } message)
            {
                yield return new($"items[{i}].sql", message);
            }

            if (item.Mapping.Count == 0)
            {
                yield return new($"items[{i}].mapping", "列と属性の対応を 1 つ以上追加してください。");
            }
            else if (item.Mapping.Any(x => string.IsNullOrWhiteSpace(x.Key) || string.IsNullOrWhiteSpace(x.Value) || x.Value.Length > 50))
            {
                yield return new($"items[{i}].mapping", "列名と属性名（50 文字以内）を入力してください。");
            }
            else if (item.Mapping.Values.Contains(UserAttributes.UserId, StringComparer.OrdinalIgnoreCase))
            {
                yield return new($"items[{i}].mapping", "ユーザー ID はログインで決まるため、対応先に選べません。");
            }
        }
    }

    public IEnumerable<ConfigError> Validate(ConfigSnapshot after)
    {
        var config = after.Find<UserSourceConfig>(ConfigType.UserSource, UserSourceConfig.Id)?.Value ?? UserSourceConfig.Empty;
        for (var i = 0; i < config.Items.Count; i++)
        {
            if (after.Find<ConnectionConfig>(ConfigType.Connection, config.Items[i].ConnectionId ?? "") is null)
            {
                yield return new($"items[{i}].connectionId", "ユーザー情報の接続を選んでください。");
            }
        }

        var known = UserAttributes.NamesOf(config).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var group in after.All<GroupConfig>(ConfigType.Group).Values.Select(x => x.Value))
        {
            var missing = group.Rules.OfType<AttributeRule>().SelectMany(x => Columns(x.Condition)).FirstOrDefault(x => !known.Contains(x));
            if (missing is not null)
            {
                yield return new("items", $"グループ「{group.Name}」の条件が使っている属性「{missing}」がありません。");
            }
        }
    }

    private static IEnumerable<string> Columns(FilterNode node) => node switch
    {
        FilterGroup group => group.Items.SelectMany(Columns),
        FilterCondition condition => [condition.Column],
        _ => [],
    };
}
