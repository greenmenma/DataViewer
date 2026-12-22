using System.Security.Cryptography;
using System.Text.Json;
using DataViewer.Core.Editing;
using DataViewer.Core.Screens;
using Microsoft.AspNetCore.DataProtection;

namespace DataViewer.Server.Api;

/// <summary>行の印を、本人・画面・画面の版に結び付けて暗号化する。</summary>
public sealed class RowKeyProtector(IDataProtectionProvider provider)
{
    private readonly IDataProtector _protector = provider.CreateProtector("DataViewer.RowKey");

    public string Protect(string userId, string screenId, int screenVersion, RowKey key)
        => _protector.Protect(JsonSerializer.Serialize(new Payload(userId, screenId, screenVersion, key.Keys, key.Version)));

    /// <returns>ほかの人、画面、版のものか、壊れていれば null。</returns>
    public RowKey? Unprotect(string userId, string screenId, int screenVersion, string text)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(_protector.Unprotect(text));
            return payload is not null
                && payload.UserId.Equals(userId, StringComparison.OrdinalIgnoreCase)
                && payload.ScreenId == screenId
                && payload.ScreenVersion == screenVersion
                    ? new RowKey(payload.Keys, payload.Version)
                    : null;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
        {
            return null;
        }
    }

    private sealed record Payload(string UserId, string ScreenId, int ScreenVersion, IReadOnlyList<CursorValue> Keys, CursorValue? Version);
}
