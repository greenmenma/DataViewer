using DataViewer.Core.Access;
using DataViewer.Core.Settings;
using DataViewer.Server.Authentication;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;

namespace DataViewer.Server.Api;

public sealed record SessionResponse(
    string UserId,
    string DisplayName,
    string Department,
    string SystemName,
    bool ShowConfidential,
    string ConfidentialText,
    bool IsAdministrator,
    string CsrfToken);

public static class SessionApi
{
    public static void Map(IEndpointRouteBuilder api)
        => api.MapGet("/session", async (
            HttpContext context, ICurrentUser user, ISettingsStore store, IAntiforgery antiforgery, CancellationToken ct) =>
        {
            var system = (await store.GetAsync<SystemSettings>(SystemSettings.Key, ct))?.Value ?? new SystemSettings();
            var access = context.Features.GetRequiredFeature<AccessDecision>();
            return new SessionResponse(
                user.UserId,
                // 氏名と所属の取得は段階 2 で追加する
                DisplayName: user.UserId,
                Department: "",
                system.SystemName,
                system.ShowConfidential,
                system.ConfidentialText,
                access.IsAdministrator,
                antiforgery.GetAndStoreTokens(context).RequestToken!);
        });
}
