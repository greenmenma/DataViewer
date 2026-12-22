using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace DataViewer.Server.Authentication;

public sealed class DevelopmentAuthenticationOptions : AuthenticationSchemeOptions
{
    public string UserId { get; set; } = "";
}

/// <summary>
/// 設定したユーザーで常にログイン済みにする。開発環境でだけ登録される。
/// Cookie があれば、そのユーザーに切り替えて権限の違いを確かめられる。
/// </summary>
public sealed class DevelopmentAuthenticationHandler(
    IOptionsMonitor<DevelopmentAuthenticationOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<DevelopmentAuthenticationOptions>(options, logger, encoder)
{
    public const string SchemeName = "Development";

    public const string UserCookie = "DataViewer.DevelopmentUser";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var userId = Request.Cookies[UserCookie] is { Length: > 0 } other ? other : Options.UserId;
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, userId)], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
