namespace DataViewer.Infrastructure.Storage;

public static class DataDirectoryResolver
{
    /// <summary>
    /// データの置き場所を決める。Windows のパスを Mac のテストでも判定できるよう、
    /// 実行中の OS に依存する Path クラスは使わない。
    /// </summary>
    public static string Resolve(
        StorageOptions options, string contentRoot, bool isWindows, string? programData, bool isAppService)
    {
        if (options.Provider == StorageProvider.SqlServer)
        {
            throw new NotSupportedException("Storage:Provider の SqlServer には、まだ対応していません。");
        }

        if (isAppService)
        {
            throw new InvalidOperationException(
                "App Service では SQLite を使えません。保存領域がネットワーク共有のため、DB が壊れるおそれがあります。");
        }

        if (!string.IsNullOrWhiteSpace(options.DataDirectory))
        {
            return Validate(options.DataDirectory.Trim(), isWindows);
        }

        if (!isWindows)
        {
            return $"{contentRoot.TrimEnd('/')}/App_Data";
        }

        if (string.IsNullOrEmpty(programData))
        {
            throw new InvalidOperationException(
                "ProgramData の場所が分かりません。Storage:DataDirectory にデータの置き場所を指定してください。");
        }

        var siteName = contentRoot.TrimEnd('\\', '/').Split('\\', '/')[^1];
        return $@"{programData.TrimEnd('\\')}\DataViewer\{siteName}";
    }

    private static string Validate(string path, bool isWindows)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Storage:DataDirectory にネットワーク共有は指定できません。サーバーのローカルディスクを指定してください：{path}");
        }

        var isAbsolute = isWindows
            ? path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && (path[2] is '\\' or '/')
            : path[0] == '/';
        return isAbsolute
            ? path
            : throw new InvalidOperationException($"Storage:DataDirectory には絶対パスを指定してください：{path}");
    }
}
