using System.Security.Cryptography;
using System.Text;

namespace DataViewer.Server.Hosting;

/// <summary>
/// 同じサーバーで複数のアプリを動かしても Cookie が混ざらないようにする識別子。
/// IIS の URL は大文字と小文字を区別しないが Cookie のパスは区別するため、
/// パスは「/」に固定し、代わりに名前で分ける。
/// </summary>
public sealed record InstanceId(string Value)
{
    public static InstanceId FromDataDirectory(string directory)
        => new(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(directory)))[..8]);

    public void Apply(CookieBuilder cookie, string purpose)
    {
        cookie.Name = $".DataViewer.{purpose}.{Value}";
        cookie.Path = "/";
        cookie.HttpOnly = true;
        cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    }
}
