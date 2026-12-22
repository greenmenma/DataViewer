using System.Security.Cryptography;
using DataViewer.Core.Queries;
using Microsoft.AspNetCore.DataProtection;

namespace DataViewer.Infrastructure.External;

/// <summary>接続のパスワードを暗号化する。鍵はデータの置き場所の keys フォルダーにある。</summary>
public sealed class ConnectionSecrets(IDataProtectionProvider provider)
{
    private readonly IDataProtector _protector = provider.CreateProtector("Connection.Password");

    public string Protect(string password) => _protector.Protect(password);

    public string Unprotect(string? protectedPassword)
    {
        if (protectedPassword is null)
        {
            throw new ExternalDatabaseException("パスワードが入力されていません。接続の設定で入力してください。");
        }

        try
        {
            return _protector.Unprotect(protectedPassword);
        }
        catch (CryptographicException)
        {
            throw new ExternalDatabaseException(
                "保存済みのパスワードを読めません。暗号化の鍵が変わった可能性があります。接続の設定で入力し直してください。");
        }
    }
}
