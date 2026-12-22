using DataViewer.Core.Identity;
using DataViewer.Server.Hosting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Identity.Web;

namespace DataViewer.Server.Authentication;

public static class AuthenticationStartup
{
    /// <param name="stored">設定画面で保存した内容。サーバーの設定ファイルがあれば、そちらを優先する。</param>
    public static AuthenticationSettings Add(WebApplicationBuilder builder, AuthenticationSettings? stored)
    {
        var section = builder.Configuration.GetSection("Authentication");
        var settings = Resolve(section, stored);

        switch (settings.Mode)
        {
            case AuthenticationMode.Development:
                AddDevelopment(builder, section["DevelopmentUserId"]);
                break;
            case AuthenticationMode.EntraId:
                AddEntraId(builder, settings.EntraId!, section["EntraId:ClientSecret"]);
                break;
            default:
                builder.Services.AddAuthentication(NegotiateDefaults.AuthenticationScheme).AddNegotiate();
                break;
        }

        builder.Services.AddAuthorization(o => o.FallbackPolicy = o.DefaultPolicy);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton<ICurrentUser, CurrentUser>();
        return settings;
    }

    /// <summary>項目ごとに、設定ファイル、保存した内容、既定値の順で決める。</summary>
    private static AuthenticationSettings Resolve(IConfigurationSection section, AuthenticationSettings? stored)
    {
        var mode = section.GetValue<AuthenticationMode?>("Mode") ?? stored?.Mode ?? AuthenticationMode.Windows;

        var baseRule = stored?.UserIdRule ?? new UserIdRule();
        var rule = new UserIdRule(
            section.GetValue<bool?>("UserIdRule:StripDomain") ?? baseRule.StripDomain,
            section.GetValue<bool?>("UserIdRule:StripUpnSuffix") ?? baseRule.StripUpnSuffix,
            section.GetValue<UserIdCasing?>("UserIdRule:Casing") ?? baseRule.Casing);

        if (mode != AuthenticationMode.EntraId)
        {
            return new AuthenticationSettings(mode, rule, stored?.EntraId);
        }

        var entraId = new EntraIdSettings(
            Require(section["EntraId:TenantId"] ?? stored?.EntraId?.TenantId, "TenantId"),
            Require(section["EntraId:ClientId"] ?? stored?.EntraId?.ClientId, "ClientId"),
            section["EntraId:UserIdClaim"] ?? stored?.EntraId?.UserIdClaim ?? "preferred_username");
        return new AuthenticationSettings(mode, rule, entraId);

        static string Require(string? value, string name)
            => !string.IsNullOrWhiteSpace(value)
                ? value
                : throw new InvalidOperationException(
                    $"Entra ID 認証には Authentication:EntraId:{name} の設定が必要です。");
    }

    private static void AddDevelopment(WebApplicationBuilder builder, string? userId)
    {
        if (!builder.Environment.IsDevelopment())
        {
            throw new InvalidOperationException(
                "Authentication:Mode の Development は、開発環境でだけ使えます。Windows または EntraId を指定してください。");
        }

        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new InvalidOperationException("開発用ログインには Authentication:DevelopmentUserId の設定が必要です。");
        }

        builder.Services.AddAuthentication(DevelopmentAuthenticationHandler.SchemeName)
            .AddScheme<DevelopmentAuthenticationOptions, DevelopmentAuthenticationHandler>(
                DevelopmentAuthenticationHandler.SchemeName, o => o.UserId = userId);
    }

    private static void AddEntraId(WebApplicationBuilder builder, EntraIdSettings settings, string? clientSecret)
    {
        builder.Services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)
            .AddMicrosoftIdentityWebApp(o =>
            {
                o.Instance = "https://login.microsoftonline.com/";
                o.TenantId = settings.TenantId;
                o.ClientId = settings.ClientId;
                o.ClientSecret = clientSecret;
                o.CallbackPath = "/signin-oidc";
                // 「oid」などの項目名を、Entra ID が返すとおりに扱う
                o.MapInboundClaims = false;
            });
        builder.Services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
            .Configure<InstanceId>((o, instance) => instance.Apply(o.Cookie, "Auth"));
        builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, ApiUnauthorizedResultHandler>();
    }
}
