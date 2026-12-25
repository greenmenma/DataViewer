using DataViewer.Server.Access;
using DataViewer.Core.Settings;
using DataViewer.Server.Authentication;
using Microsoft.AspNetCore.Antiforgery;

namespace DataViewer.Server.Api;

public sealed record SessionResponse(
    string UserId,
    string DisplayName,
    string Department,
    string SystemName,
    bool ShowConfidential,
    string ConfidentialText,
    bool IsAdministrator,
    string CsrfToken,
    int PrintLimit,
    string IconId,
    string BaseColor);

public static class SessionApi
{
    public static void Map(IEndpointRouteBuilder api)
        => api.MapGet("/session", async (
            HttpContext context, ICurrentUser user, ISettingsStore store, IAntiforgery antiforgery, CancellationToken ct) =>
        {
            var system = (await store.GetAsync<SystemSettings>(SystemSettings.Key, ct))?.Value ?? new SystemSettings();
            var access = context.GetUserAccess();
            return new SessionResponse(
                user.UserId,
                access.Profile.DisplayName,
                access.Profile.Department,
                system.SystemName,
                system.ShowConfidential,
                system.ConfidentialText,
                access.Administrator.IsAllowed,
                antiforgery.GetAndStoreTokens(context).RequestToken!,
                system.PrintLimit,
                system.IconId,
                system.BaseColor);
        });
}
