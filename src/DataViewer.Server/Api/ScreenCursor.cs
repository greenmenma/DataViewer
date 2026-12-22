using System.Security.Cryptography;
using System.Text.Json;
using DataViewer.Core.Screens;
using Microsoft.AspNetCore.DataProtection;

namespace DataViewer.Server.Api;

/// <summary>続きの位置を、画面に渡せる文字にする。見せない列の値を含むことがあるため暗号化する。</summary>
public sealed class ScreenCursor(IDataProtectionProvider provider)
{
    private readonly IDataProtector _protector = provider.CreateProtector("DataViewer.ScreenCursor");

    public string Protect(string userId, string screenId, string queryHash, CursorPosition position)
        => _protector.Protect(JsonSerializer.Serialize(new Payload(userId, screenId, queryHash, position.Values)));

    /// <returns>ほかの人、画面、条件のものか、壊れていれば null。</returns>
    public CursorPosition? Unprotect(string userId, string screenId, string queryHash, string text)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(_protector.Unprotect(text));
            return payload is not null
                && payload.UserId.Equals(userId, StringComparison.OrdinalIgnoreCase)
                && payload.ScreenId == screenId
                && payload.QueryHash == queryHash
                    ? new CursorPosition(payload.Values)
                    : null;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
        {
            return null;
        }
    }

    private sealed record Payload(string UserId, string ScreenId, string QueryHash, IReadOnlyList<CursorValue> Values);
}
