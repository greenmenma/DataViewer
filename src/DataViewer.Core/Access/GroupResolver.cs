using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;

namespace DataViewer.Core.Access;

/// <summary>1 人が所属するグループを決める。問い合わせの失敗は例外にせず「不明」とする。</summary>
public sealed class GroupResolver(IExternalDatabase database, TimeProvider time)
{
    /// <summary>SQL で一覧を返す規則の上限。これより多いと判定できない。</summary>
    public const int MaxListedUsers = 100_000;

    // 1 人の判定で、外部 DB への接続を使い切らないようにする
    private const int MaxParallelQueries = 8;

    /// <param name="ct">時間切れを含む。中止されたら、残りは不明とする。</param>
    public async Task<IReadOnlyList<GroupMembership>> ResolveAsync(
        UserProfile profile, IReadOnlyDictionary<string, GroupConfig> groups, CancellationToken ct)
    {
        using var slots = new SemaphoreSlim(MaxParallelQueries);
        var direct = await Task.WhenAll(groups.Select(async group =>
        {
            var results = await Task.WhenAll(group.Value.Rules
                .Where(x => x is not NestedGroupRule)
                .Select(x => EvaluateAsync(x, profile, slots, ct)));
            return (group.Key, Result: Combine(results));
        }));

        // 他のグループを含む規則は、問い合わせが終わってからたどる
        var known = direct.ToDictionary(x => x.Key, x => x.Result);
        var resolved = new Dictionary<string, (Membership State, string Reason)>();
        return [.. groups.Keys.Select(id =>
        {
            var (state, reason) = Resolve(id, []);
            return new GroupMembership(id, state, reason);
        })];

        (Membership State, string Reason) Resolve(string id, HashSet<string> path)
        {
            if (resolved.TryGetValue(id, out var done))
            {
                return done;
            }

            if (!groups.TryGetValue(id, out var group))
            {
                return (Membership.Unknown, "グループが見つかりません");
            }

            if (!path.Add(id))
            {
                // 循環は保存時に拒否している。万一あっても止まらないようにする
                return (Membership.Unknown, "グループが循環しています");
            }

            var nested = group.Rules.OfType<NestedGroupRule>().SelectMany(x => x.GroupIds).Select(child =>
            {
                var (state, reason) = Resolve(child, path);
                var name = groups.GetValueOrDefault(child)?.Name ?? child;
                return (state, state == Membership.Member
                    ? $"グループ「{name}」に所属"
                    : $"グループ「{name}」を判定できません（{reason}）");
            });
            var result = Combine([known[id], .. nested]);
            path.Remove(id);
            return resolved[id] = result;
        }
    }

    /// <summary>1 つでも所属なら所属、なければ 1 つでも不明なら不明とする。</summary>
    private static (Membership State, string Reason) Combine(IReadOnlyCollection<(Membership State, string Reason)> results)
    {
        foreach (var state in new[] { Membership.Member, Membership.Unknown })
        {
            if (results.Any(x => x.State == state))
            {
                return results.First(x => x.State == state);
            }
        }

        return (Membership.NotMember, "どの条件にも当てはまらない");
    }

    private async Task<(Membership State, string Reason)> EvaluateAsync(
        GroupRule rule, UserProfile profile, SemaphoreSlim slots, CancellationToken ct)
    {
        switch (rule)
        {
            case UserListRule users:
                return Result(users.UserIds.Contains(profile.UserId, StringComparer.OrdinalIgnoreCase), "ユーザーの直接指定");
            case AttributeRule { Condition: { IsEmpty: false } condition }:
                return profile.IsComplete
                    ? Result(FilterEvaluator.Matches(condition, profile.Attributes), "属性の条件")
                    : (Membership.Unknown, "ユーザー情報を取得できません");
            case SqlPerUserRule perUser:
                return await QueryAsync(perUser.ConnectionId, perUser.Sql, 1,
                    x => Result(x.Rows.Count > 0, "SQL（1 人ずつ）"));
            case SqlListRule list:
                return await QueryAsync(list.ConnectionId, list.Sql, MaxListedUsers, x =>
                    x.Rows.Any(row => row.Count > 0 && string.Equals(
                        UserProfileLoader.ToText(row[0]), profile.UserId, StringComparison.OrdinalIgnoreCase))
                        ? (Membership.Member, "SQL（一覧）")
                        : x.Rows.Count >= MaxListedUsers
                            ? (Membership.Unknown, $"SQL の結果が {MaxListedUsers:N0} 行を超えています")
                            : Result(false, ""));
            default:
                return Result(false, "");
        }

        async Task<(Membership, string)> QueryAsync(
            string connectionId, string sql, int maxRows, Func<QueryResult, (Membership, string)> judge)
        {
            try
            {
                var template = SqlTemplate.Parse(sql);
                if (!profile.IsComplete && (template.ParameterNames.Contains(UserAttributes.DisplayName)
                    || template.ParameterNames.Contains(UserAttributes.Department)))
                {
                    return (Membership.Unknown, "ユーザー情報を取得できません");
                }

                await slots.WaitAsync(ct);
                try
                {
                    return judge(await database.QueryAsync(connectionId, template, Parameters(profile), maxRows, ct));
                }
                finally
                {
                    slots.Release();
                }
            }
            catch (Exception ex) when (ex is ExternalDatabaseException or SqlTemplateException)
            {
                return (Membership.Unknown, ex.Message);
            }
            catch (OperationCanceledException)
            {
                return (Membership.Unknown, "時間内に応答がありませんでした。");
            }
        }
    }

    private Dictionary<string, object?> Parameters(UserProfile profile)
        => new(StringComparer.OrdinalIgnoreCase)
        {
            [UserAttributes.UserId] = profile.UserId,
            [UserAttributes.DisplayName] = profile.DisplayName,
            [UserAttributes.Department] = profile.Department,
            [UserAttributes.Today] = time.GetLocalNow().Date,
        };

    private static (Membership, string) Result(bool isMember, string reason)
        => isMember ? (Membership.Member, reason) : (Membership.NotMember, "どの条件にも当てはまらない");
}
