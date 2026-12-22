using DataViewer.Core.Access;
using DataViewer.Core.Queries;

namespace DataViewer.Core.Screens;

/// <summary>検索画面の定義から、1 人分の見える範囲を決める。</summary>
public static class ScreenViewBuilder
{
    public static ScreenView Build(
        string screenId, ScreenConfig config, DatabaseProvider provider, UserAccess access, DateOnly today)
        => new(screenId, config, provider, config.Columns, [], UserParameters(access.Profile, today));

    private static Dictionary<string, object?> UserParameters(UserProfile profile, DateOnly today)
        => new(StringComparer.OrdinalIgnoreCase)
        {
            [UserAttributes.UserId] = profile.UserId,
            [UserAttributes.DisplayName] = profile.DisplayName,
            [UserAttributes.Department] = profile.Department,
            [UserAttributes.Today] = today.ToDateTime(TimeOnly.MinValue),
        };
}
