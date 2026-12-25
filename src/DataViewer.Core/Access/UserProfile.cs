using DataViewer.Core.Configuration;

namespace DataViewer.Core.Access;

/// <summary>ユーザー属性の取得方法。上の取得元の値を優先する。</summary>
public sealed record UserSourceConfig(IReadOnlyList<UserSourceItem> Items)
{
    /// <summary>1 件だけ持つ設定なので、ID は固定。</summary>
    public const string Id = "default";

    public static UserSourceConfig Empty { get; } = new([]);

    public IReadOnlyList<UserSourceItem> Items { get; } = Items.WithoutNulls();
}

/// <param name="Mapping">SQL の列名と、属性名の対応。</param>
public sealed record UserSourceItem(string ConnectionId, string Sql, IReadOnlyDictionary<string, string> Mapping)
{
    public IReadOnlyDictionary<string, string> Mapping { get; } = Mapping ?? new Dictionary<string, string>();
}

/// <param name="DirectoryNote">Active Directory から取れなかった理由。管理者だけに見せる。</param>
/// <param name="IsComplete">false なら、取得に失敗した属性がある。</param>
public sealed record UserProfile(
    string UserId,
    string DisplayName,
    string Department,
    IReadOnlyDictionary<string, string?> Attributes,
    bool IsComplete,
    string? DirectoryNote = null)
{
    /// <summary>取得に失敗して、値が分からない属性の名前。空の値とは区別する。</summary>
    public IReadOnlyList<string> Unavailable { get; init; } = [];
}

public static class UserAttributes
{
    public const string UserId = "userId";
    public const string DisplayName = "displayName";
    public const string Department = "department";
    public const string Today = "today";

    /// <summary>管理者が書く SQL で使えるパラメーター。</summary>
    public static IReadOnlyList<string> SqlParameters { get; } = [UserId, DisplayName, Department, Today];

    /// <summary>グループの条件に使える属性の名前。</summary>
    public static IReadOnlyList<string> NamesOf(UserSourceConfig config)
        => [.. new[] { UserId, DisplayName, Department }
            .Concat(config.Items.SelectMany(x => x.Mapping.Values))
            .Distinct(StringComparer.OrdinalIgnoreCase)];
}
