using DataViewer.Core.Configuration;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;

namespace DataViewer.Core.Access;

/// <summary>グループの入力内容と、グループどうしの関係を確かめる。</summary>
public sealed class GroupValidator : IConfigValidator
{
    private static readonly string[] SqlParameters =
        [UserAttributes.UserId, UserAttributes.DisplayName, UserAttributes.Department, UserAttributes.Today];

    // 今日の日付だけでは、誰でも同じ結果になる
    private static readonly string[] PersonalParameters = [.. SqlParameters.Where(x => x != UserAttributes.Today)];

    /// <param name="attributes">条件に使える属性の名前。</param>
    public static IEnumerable<ConfigError> ValidateInput(GroupConfig group, IReadOnlyList<string> attributes, ConfigSnapshot snapshot)
    {
        if (group.Name.Length is 0 or > 100)
        {
            yield return new("name", "名前は 1〜100 文字で入力してください。");
        }

        for (var i = 0; i < group.Rules.Count; i++)
        {
            var error = group.Rules[i] switch
            {
                SqlPerUserRule x when SqlInput.Validate(x.Sql, snapshot.ProviderOf(x.ConnectionId), SqlParameters, PersonalParameters) is { } m => ("sql", m),
                SqlListRule x when SqlInput.Validate(x.Sql, snapshot.ProviderOf(x.ConnectionId), SqlParameters, []) is { } m => ("sql", m),
                AttributeRule x when x.Condition is null || x.Condition.IsEmpty => ("condition", "条件を 1 つ以上追加してください。"),
                AttributeRule x when FilterValidator.ValidateText(x.Condition, attributes) is { Count: > 0 } m => ("condition", m[0]),
                UserListRule { UserIds.Count: 0 } => ("userIds", "ユーザー ID を入力してください。"),
                NestedGroupRule { GroupIds.Count: 0 } => ("groupIds", "グループを選んでください。"),
                _ => default((string Field, string Message)?),
            };
            if (error is { } e)
            {
                yield return new($"rules[{i}].{e.Field}", e.Message);
            }
        }
    }

    public IEnumerable<ConfigError> Validate(ConfigSnapshot after)
    {
        var groups = after.All<GroupConfig>(ConfigType.Group).ToDictionary(x => x.Key, x => x.Value.Value);
        if (groups.Values.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(x => x.Count() > 1) is { } same)
        {
            yield return new("name", $"「{same.Key}」は、すでに使われている名前です。");
        }

        foreach (var (id, group) in groups)
        {
            for (var i = 0; i < group.Rules.Count; i++)
            {
                var connectionId = group.Rules[i] switch
                {
                    SqlPerUserRule x => x.ConnectionId ?? "",
                    SqlListRule x => x.ConnectionId ?? "",
                    _ => null,
                };
                if (connectionId is not null && after.Find<ConnectionConfig>(ConfigType.Connection, connectionId) is null)
                {
                    yield return new($"rules[{i}].connectionId", $"グループ「{group.Name}」の接続を選んでください。");
                }

                if (group.Rules[i] is NestedGroupRule nested && nested.GroupIds.Any(x => !groups.ContainsKey(x)))
                {
                    yield return new($"rules[{i}].groupIds", $"グループ「{group.Name}」が、存在しないグループを含んでいます。");
                }
            }
        }

        if (FindCycle(groups) is { } cycle)
        {
            yield return new("rules", $"グループが循環しています：{string.Join(" → ", cycle)}");
        }
    }

    private static List<string>? FindCycle(Dictionary<string, GroupConfig> groups)
    {
        var done = new HashSet<string>();
        var path = new List<string>();
        return groups.Keys.Select(Visit).FirstOrDefault(x => x is not null);

        List<string>? Visit(string id)
        {
            if (path.IndexOf(id) is var start and >= 0)
            {
                return [.. path.Skip(start).Append(id).Select(x => groups[x].Name)];
            }

            if (!groups.TryGetValue(id, out var group) || !done.Add(id))
            {
                return null;
            }

            path.Add(id);
            var cycle = group.Rules.OfType<NestedGroupRule>().SelectMany(x => x.GroupIds)
                .Select(Visit).FirstOrDefault(x => x is not null);
            path.RemoveAt(path.Count - 1);
            return cycle;
        }
    }
}
