using DataViewer.Core.Configuration;
using DataViewer.Core.Settings;
using DataViewer.Server.Authentication;

namespace DataViewer.Server.Api;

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
                body.Value?.ConfidentialText?.Trim()!,
                body.Value?.TimeZone ?? SystemSettings.DefaultTimeZone,
                body.Value?.PrintLimit ?? SystemSettings.DefaultPrintLimit,
                body.Value?.CsvFormulaGuard ?? false);
            if (Validate(value, body.Version) is { } error)
            {
                throw new ConfigValidationException([error]);
            }

            return new { version = await store.SaveAsync(SystemSettings.Key, value, body.Version, user.UserId, ct) };
        });
    }

    private static ConfigError? Validate(SystemSettings value, int version)
        => value switch
        {
            { SystemName.Length: 0 or > SystemNameMaxLength }
                => new("systemName", $"システム名は 1〜{SystemNameMaxLength} 文字で入力してください。"),
            { ConfidentialText: null or { Length: > ConfidentialTextMaxLength } }
                => new("confidentialText", $"機密表示の文字は {ConfidentialTextMaxLength} 文字以内で入力してください。"),
            { ShowConfidential: true, ConfidentialText.Length: 0 } => new("confidentialText", "機密表示の文字を入力してください。"),
            _ when !TimeZoneInfo.TryFindSystemTimeZoneById(value.TimeZone, out var _) => new("timeZone", "地域を一覧から選んでください。"),
            { PrintLimit: < SystemSettings.MinPrintLimit or > SystemSettings.MaxPrintLimit }
                => new("printLimit", string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"印刷の上限は {SystemSettings.MinPrintLimit:N0}〜{SystemSettings.MaxPrintLimit:N0} 行で入力してください。")),
            _ when version < 0 => new("version", "版番号が正しくありません。画面を開き直してください。"),
            _ => null,
        };
}
