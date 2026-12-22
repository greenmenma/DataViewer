namespace DataViewer.Core.Identity;

public enum AuthenticationMode
{
    Windows,
    EntraId,

    /// <summary>開発中だけ使う仮のログイン。本番では起動しない。</summary>
    Development,
}

public enum UserIdCasing
{
    Keep,
    Upper,
    Lower,
}

/// <summary>ログイン結果の名前を、共通のユーザー ID に変換する規則。</summary>
public sealed record UserIdRule(
    bool StripDomain = true,
    bool StripUpnSuffix = false,
    UserIdCasing Casing = UserIdCasing.Upper);

public sealed record EntraIdSettings(string TenantId, string ClientId, string UserIdClaim = "preferred_username");

public sealed record AuthenticationSettings(AuthenticationMode Mode, UserIdRule UserIdRule, EntraIdSettings? EntraId)
{
    public const string Key = "authentication";
}
