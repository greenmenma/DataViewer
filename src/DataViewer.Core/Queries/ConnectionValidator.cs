using System.Text.RegularExpressions;
using DataViewer.Core.Configuration;

namespace DataViewer.Core.Queries;

/// <summary>接続の入力内容と、名前の重複を確かめる。</summary>
public sealed partial class ConnectionValidator : IConfigValidator
{
    public IEnumerable<ConfigError> Validate(ConfigSnapshot after)
    {
        var names = after.All<ConnectionConfig>(ConfigType.Connection).Values.Select(x => x.Value.Name);
        if (names.GroupBy(x => x, StringComparer.OrdinalIgnoreCase).FirstOrDefault(x => x.Count() > 1) is { } same)
        {
            yield return new ConfigError("name", $"「{same.Key}」は、すでに使われている名前です。");
        }
    }

    public static IEnumerable<ConfigError> ValidateInput(ConnectionConfig value)
    {
        if (value.Name.Length is 0 or > 100)
        {
            yield return new("name", "名前は 1〜100 文字で入力してください。");
        }

        if (!Host().IsMatch(value.Host))
        {
            yield return new("host", "サーバー名は、英数字と「. - _ \\」で入力してください。");
        }

        if (value.Port is < 1 or > 65535)
        {
            yield return new("port", "ポートは 1〜65535 で入力してください。");
        }

        if (!Database().IsMatch(value.Database))
        {
            yield return new("database", "データベース名を、記号（; = / ( ) \" '）を使わずに入力してください。");
        }

        if (value.IntegratedSecurity)
        {
            if (value.Provider != DatabaseProvider.SqlServer)
            {
                yield return new("integratedSecurity", "Windows 認証での接続は SQL Server だけで使えます。");
            }

            yield break;
        }

        if (string.IsNullOrEmpty(value.Read?.UserName))
        {
            yield return new("read.userName", "参照用のユーザー名を入力してください。");
        }

        if (value.Write is { UserName.Length: 0 })
        {
            yield return new("write.userName", "更新用のユーザー名を入力してください。");
        }
    }

    [GeneratedRegex(@"^[\p{L}\p{N}][\p{L}\p{N}._\-]{0,252}(\\[\p{L}\p{N}_$]{1,50})?\z")]
    private static partial Regex Host();

    [GeneratedRegex("^[^;=/()\"'\\p{C}]{1,128}\\z")]
    private static partial Regex Database();
}
