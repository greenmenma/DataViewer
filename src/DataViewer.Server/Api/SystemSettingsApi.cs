using DataViewer.Core.Screens;
using DataViewer.Core.Configuration;
using DataViewer.Core.Settings;
using DataViewer.Infrastructure.Storage;
using DataViewer.Server.Authentication;

namespace DataViewer.Server.Api;

public static class SystemSettingsApi
{
    /// <param name="admin">管理者だけが使える API のまとまり。</param>
    public static void Map(IEndpointRouteBuilder admin)
    {
        admin.MapGet("/settings/system", async (ISettingsStore store, CancellationToken ct) =>
        {
            var stored = await store.GetAsync<SystemSettings>(SystemSettings.Key, ct);
            return new VersionedValue<SystemSettings>(stored?.Value ?? new SystemSettings(), stored?.Version ?? 0);
        });

        admin.MapPut("/settings/system", async (
            VersionedValue<SystemSettings> body, ISettingsStore store, ICurrentUser user, Func<AppDbContext> open,
            CancellationToken ct) =>
        {
            // JSON では null を渡せるため、型が string でも確かめる
            var value = new SystemSettings(
                body.Value?.SystemName?.Trim() ?? "",
                body.Value?.ShowConfidential ?? true,
                body.Value?.ConfidentialText?.Trim()!,
                body.Value?.TimeZone ?? SystemSettings.DefaultTimeZone,
                body.Value?.PrintLimit ?? SystemSettings.DefaultPrintLimit,
                body.Value?.CsvFormulaGuard ?? false,
                body.Value?.DefaultPagingMode ?? PagingMode.Infinite,
                body.Value?.DefaultPageSize ?? ScreenValidator.DefaultPageSize,
                body.Value?.DefaultTimeoutSeconds ?? ScreenValidator.DefaultTimeoutSeconds,
                body.Value?.IconId ?? "",
                body.Value?.BaseColor ?? SystemSettings.DefaultBaseColor);
            if (Validate(value, body.Version) is { } error)
            {
                throw new ConfigValidationException([error]);
            }

            if (!await IconsApi.ExistsAsync(value.IconId, open, ct))
            {
                throw new ConfigValidationException([new("iconId", "選んだ画像は削除されています。アイコンを選び直してください。")]);
            }

            return new { version = await store.SaveAsync(SystemSettings.Key, value, body.Version, user.UserId, ct) };
        });
    }

    private static ConfigError? Validate(SystemSettings value, int version)
        => value.ValidateInput()
            ?? (version < 0 ? new("version", "版番号が正しくありません。画面を開き直してください。") : null);
}
