using DataViewer.Core.Configuration;
using DataViewer.Core.Settings;
using DataViewer.Infrastructure.Storage;
using Microsoft.AspNetCore.DataProtection;
using Serilog;

namespace DataViewer.Server.Hosting;

/// <summary>データの置き場所、DB、鍵、ログを起動時に準備する。</summary>
public static class StorageStartup
{
    /// <returns>決定したデータの置き場所。</returns>
    public static string Prepare(WebApplicationBuilder builder)
    {
        var options = builder.Configuration.GetSection(StorageOptions.Section).Get<StorageOptions>() ?? new();
        var directory = DataDirectoryResolver.Resolve(
            options,
            builder.Environment.ContentRootPath,
            OperatingSystem.IsWindows(),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            isAppService: Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME") is not null);
        EnsureWritable(directory);

        // 発行で上書きされない、このサーバーだけの設定
        builder.Configuration.AddJsonFile(Path.Combine(directory, "appsettings.local.json"), optional: true);

        AppDatabase.Migrate(directory);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<Func<AppDbContext>>(() => AppDatabase.Open(directory));
        builder.Services.AddSingleton<IConfigStore>(s => new EfConfigStore(
            s.GetRequiredService<Func<AppDbContext>>(),
            s.GetRequiredService<TimeProvider>(),
            s.GetServices<IConfigValidator>()));
        builder.Services.AddSingleton<ISettingsStore, SettingsStore>();

        var protection = builder.Services.AddDataProtection()
            .SetApplicationName("DataViewer")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(directory, "keys")));
        if (OperatingSystem.IsWindows())
        {
            protection.ProtectKeysWithDpapi(protectToLocalMachine: true);
        }

        builder.Services.AddSerilog((services, logger) => logger
            .ReadFrom.Configuration(builder.Configuration)
            .ReadFrom.Services(services)
            .WriteTo.Console(formatProvider: null)
            .WriteTo.File(
                Path.Combine(directory, "logs", "dataviewer-.log"),
                formatProvider: null,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 30,
                // IIS の再起動時は、新旧の処理が短時間重なって書き込む
                shared: true));
        return directory;
    }

    /// <summary>アプリの組み立て前に、保存済みの設定を読む。</summary>
    public static T? ReadStored<T>(string dataDirectory, string key) where T : class
        => new SettingsStore(new EfConfigStore(() => AppDatabase.Open(dataDirectory), TimeProvider.System, []))
            .GetAsync<T>(key, CancellationToken.None).GetAwaiter().GetResult()?.Value;

    private static void EnsureWritable(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, $".write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(
                $"データの置き場所に書き込めません：{directory}。フォルダーを作り、アプリを動かすアカウントに書き込みの権限を付けてください。",
                ex);
        }
    }
}
