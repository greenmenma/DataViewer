using System.Security.Cryptography;
using System.Text.Json;
using DataViewer.Core.Editing;
using DataViewer.Core.Screens;
using Microsoft.AspNetCore.DataProtection;

namespace DataViewer.Server.Api;

/// <summary>行の印を、本人・画面・画面の版に結び付けて暗号化する。</summary>
/// <remarks>
/// 暗号化は呼ぶたびに違う文字になるため、画面が控えと行を結び付けるには、別に「行の番号」（<see cref="Id"/>）を使う。
/// </remarks>
public sealed class RowKeyProtector
{
    private readonly IDataProtector _protector;

    private readonly byte[] _idSecret;

    /// <param name="secretFile">行の番号の秘密を置くファイル。中身は暗号化して置く。</param>
    public RowKeyProtector(IDataProtectionProvider provider, string secretFile)
    {
        _protector = provider.CreateProtector("DataViewer.RowKey");
        _idSecret = LoadSecret(provider.CreateProtector("DataViewer.RowId"), secretFile);
    }

    /// <summary>
    /// 行の番号。同じ人・画面・版・キーなら、読み直しても同じになる。版の列の値は含めない（保存で変わるため）。
    /// キーの値は秘密を使った HMAC にするため、番号から読めない。
    /// </summary>
    public string Id(string userId, string screenId, int screenVersion, RowKey key)
    {
        var text = JsonSerializer.Serialize(new IdPayload(userId.ToUpperInvariant(), screenId, screenVersion, key.Keys));
        return Convert.ToBase64String(HMACSHA256.HashData(_idSecret, System.Text.Encoding.UTF8.GetBytes(text)), 0, 18)
            .Replace('+', '-').Replace('/', '_');
    }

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

    /// <summary>秘密を読む。なければ作り、読めなければ（鍵を失ったとき）作り直す。</summary>
    private static byte[] LoadSecret(IDataProtector protector, string path)
    {
        try
        {
            if (File.Exists(path))
            {
                return protector.Unprotect(Convert.FromBase64String(File.ReadAllText(path)));
            }
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            // 作り直す。編集中の画面は、行の番号が変わるため控えと行が結び付かなくなる
        }

        var secret = RandomNumberGenerator.GetBytes(32);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Convert.ToBase64String(protector.Protect(secret)));
        return secret;
    }

    private sealed record IdPayload(string UserId, string ScreenId, int ScreenVersion, IReadOnlyList<CursorValue> Keys);

    private sealed record Payload(string UserId, string ScreenId, int ScreenVersion, IReadOnlyList<CursorValue> Keys, CursorValue? Version);
}
