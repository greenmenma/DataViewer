using DataViewer.Core.Settings;
using DataViewer.Server.Authentication;

namespace DataViewer.Server.Api;

public sealed record VersionedValue<T>(T? Value, int Version) where T : class;

public static class SystemSettingsApi
{
    private const int SystemNameMaxLength = 100;
    private const int ConfidentialTextMaxLength = 50;

    /// <param name="admin">管理者だけが使える API のまとまり。</param>
    public static void Map(IEndpointRouteBuilder admin)
    {
        admin.MapGet("/settings/system", async (ISettingsStore store, CancellationToken ct) =>
        {
            var stored = await store.GetAsync<SystemSettings>(SystemSettings.Key, ct);
            return new VersionedValue<SystemSettings>(stored?.Value ?? new SystemSettings(), stored?.Version ?? 0);
        });

        admin.MapPut("/settings/system", async (
            VersionedValue<SystemSettings> body, ISettingsStore store, ICurrentUser user, CancellationToken ct) =>
        {
            // JSON では null を渡せるため、型が string でも確かめる
            var value = new SystemSettings(
                body.Value?.SystemName?.Trim() ?? "",
                body.Value?.ShowConfidential ?? true,
                body.Value?.ConfidentialText?.Trim()!);
            if (Validate(value, body.Version) is { } error)
            {
                return ApiProblems.Create(StatusCodes.Status400BadRequest, ApiProblems.ValidationFailed, error);
            }

            try
            {
                var version = await store.SaveAsync(SystemSettings.Key, value, body.Version, user.UserId, ct);
                return Results.Ok(new { version });
            }
            catch (SettingsConflictException ex)
            {
                return ApiProblems.Create(StatusCodes.Status409Conflict, ApiProblems.SettingsConflict, ex.Message);
            }
        });
    }

    private static string? Validate(SystemSettings value, int version)
        => value switch
        {
            { SystemName.Length: 0 or > SystemNameMaxLength }
                => $"システム名は 1〜{SystemNameMaxLength} 文字で入力してください。",
            { ConfidentialText: null or { Length: > ConfidentialTextMaxLength } }
                => $"機密表示の文字は {ConfidentialTextMaxLength} 文字以内で入力してください。",
            { ShowConfidential: true, ConfidentialText.Length: 0 } => "機密表示の文字を入力してください。",
            _ when version < 0 => "版番号が正しくありません。画面を開き直してください。",
            _ => null,
        };
}
