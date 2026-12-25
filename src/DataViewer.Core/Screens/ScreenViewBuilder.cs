using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;

namespace DataViewer.Core.Screens;

/// <summary>検索画面の定義から、1 人分の見える範囲を決める。</summary>
public static class ScreenViewBuilder
{
    public static ScreenView Build(
        string screenId, ScreenConfig config, DatabaseProvider provider, UserAccess access, DateOnly today)
    {
        // 所属を判定できないときは、見せないほうへ倒す
        var outside = access.Groups.Where(x => x.State == Membership.NotMember).Select(x => x.GroupId).ToHashSet();
        var restrictions = config.Restrictions.Where(x => !outside.Contains(x.GroupId)).ToList();
        var hidden = restrictions.SelectMany(x => x.HiddenColumns).ToHashSet(StringComparer.Ordinal);
        return new(
            screenId,
            config,
            provider,
            [.. config.Columns.Where(x => !hidden.Contains(x.Name))],
            [.. restrictions.Select(x => x.RowFilterSql).OfType<string>().Where(x => !string.IsNullOrWhiteSpace(x))],
            UserParameters(access.Profile, today),
            restrictions.SelectMany(x => x.ReadOnlyColumns).ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>設定を試すための、列と行を制限しない範囲。</summary>
    public static ScreenView Unrestricted(ScreenConfig config, DatabaseProvider provider, UserProfile profile, DateOnly today)
        => new("", config, provider, config.Columns, [], UserParameters(profile, today));

    /// <summary>設定から検索画面を探し、本人の見える範囲を求める。</summary>
    /// <returns>画面がないか、閲覧できないか、見える列が 1 つもなければ null。</returns>
    public static ScreenView? Find(string screenId, ConfigSnapshot snapshot, UserAccess access, DateOnly today)
    {
        if (snapshot.Find<ScreenConfig>(ConfigType.Screen, screenId)?.Value is not { } config
            || !access.Can(new Resource(ResourceType.Screen, screenId), Right.View).IsAllowed)
        {
            return null;
        }

        var view = Build(screenId, config, snapshot.ProviderOf(config.ConnectionId), access, today);
        return view.Columns.Count > 0 ? view : null;
    }

    private static Dictionary<string, object?> UserParameters(UserProfile profile, DateOnly today)
    {
        var parameters = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            [UserAttributes.UserId] = profile.UserId,
            [UserAttributes.DisplayName] = profile.DisplayName,
            [UserAttributes.Department] = profile.Department,
            [UserAttributes.Today] = today.ToDateTime(TimeOnly.MinValue),
        };
        foreach (var name in profile.Unavailable)
        {
            parameters.Remove(name);
        }

        return parameters;
    }
}
