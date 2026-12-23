namespace DataViewer.Infrastructure.Storage;

public static class DataDirectoryResolver
{
    /// <summary>
    /// データの置き場所を決める。Windows のパスを Mac のテストでも判定できるよう、
    /// 実行中の OS に依存する Path クラスは使わない。
    /// </summary>
    /// <param name="home">App Service の永続の領域（環境変数 HOME）。App Service でなければ使わない。</param>
    public static string Resolve(
        StorageOptions options, string contentRoot, bool isWindows, string? programData, bool isAppService,
        string? home = null)
    {
        if (isAppService && options.Provider == StorageProvider.Sqlite)
        {
            throw new InvalidOperationException(
                "App Service では SQLite を使えません。保存領域がネットワーク共有のため、DB が壊れるおそれがあります。"
                + "Storage:Provider に SqlServer を指定してください。");
        }

        if (!string.IsNullOrWhiteSpace(options.DataDirectory))
        {
            return Validate(options.DataDirectory.Trim(), isWindows);
        }

        if (isAppService)
        {
            return !string.IsNullOrWhiteSpace(home)
                ? $@"{home.TrimEnd('\\', '/')}\data\DataViewer"
                : throw new InvalidOperationException(
                    "App Service の保存領域（環境変数 HOME）が分かりません。Storage:DataDirectory にデータの置き場所を指定してください。");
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
