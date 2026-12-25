using DataViewer.Core.Configuration;
using DataViewer.Core.Settings;
using DataViewer.Infrastructure.Storage;
using Microsoft.AspNetCore.DataProtection;
using Serilog;

namespace DataViewer.Server.Hosting;

/// <summary>データの置き場所、DB、鍵、ログを起動時に準備する。</summary>
public static class StorageStartup
{
    /// <returns>決定した保存先。</returns>
    public static StorageTarget Prepare(WebApplicationBuilder builder)
    {
        var options = builder.Configuration.GetSection(StorageOptions.Section).Get<StorageOptions>() ?? new();
        var isAppService = Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME") is not null;
        var directory = DataDirectoryResolver.Resolve(
            options,
            builder.Environment.ContentRootPath,
            OperatingSystem.IsWindows(),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            isAppService,
            Environment.GetEnvironmentVariable("HOME"));
        EnsureWritable(directory);

        // 発行で上書きされない、このサーバーだけの設定
        builder.Configuration.AddJsonFile(Path.Combine(directory, "appsettings.local.json"), optional: true);

        var target = new StorageTarget(options.Provider, directory, null);
        if (options.Provider == StorageProvider.SqlServer)
        {
            var connectionString = builder.Configuration.GetConnectionString("AppDatabase");
            target = target with
            {
                ConnectionString = !string.IsNullOrWhiteSpace(connectionString)
                    ? connectionString
                    : throw new InvalidOperationException(
                        "Storage:Provider が SqlServer のときは、ConnectionStrings:AppDatabase に接続文字列を指定してください。"),
            };
        }

        AppDatabase.Migrate(target);
        PermissionMigrationStartup.Run(target);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(target);
        var backup = builder.Configuration.GetSection(BackupOptions.Section).Get<BackupOptions>() ?? new();
        if (backup.Generations is < 1 or > BackupOptions.MaxGenerations)
        {
            throw new InvalidOperationException(
                $"Backup:Generations には 1〜{BackupOptions.MaxGenerations} を指定してください：{backup.Generations}");
        }

        builder.Services.AddSingleton(backup);
        builder.Services.AddHostedService<BackupScheduler>();
        builder.Services.AddSingleton<Func<AppDbContext>>(() => AppDatabase.Open(target));
        builder.Services.AddSingleton<IConfigStore>(s => new EfConfigStore(
            s.GetRequiredService<Func<AppDbContext>>(),
            s.GetRequiredService<TimeProvider>(),
            s.GetServices<IConfigValidator>()));
        builder.Services.AddSingleton<ISettingsStore, SettingsStore>();

        var protection = builder.Services.AddDataProtection()
            .SetApplicationName("DataViewer")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(directory, "keys")));
        // App Service では台ごとに DPAPI の鍵が違い、台が変わると読めなくなるため使わない
        if (OperatingSystem.IsWindows() && !isAppService)
        {
            protection.ProtectKeysWithDpapi(protectToLocalMachine: true);
        }

        // 問い合わせ番号（Number）を括弧で書き、画面に出した番号で探せるようにする
        const string template = "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] ({Number}) {Message:lj}{NewLine}{Exception}";
        builder.Services.AddSerilog((services, logger) => logger
            .ReadFrom.Configuration(builder.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext()
            .WriteTo.Console(outputTemplate: template, formatProvider: null)
            .WriteTo.File(
                Path.Combine(directory, "logs", "dataviewer-.log"),
                outputTemplate: template,
                formatProvider: null,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 30,
                // IIS の再起動時は、新旧の処理が短時間重なって書き込む
                shared: true),
            // 共有の Log.Logger を使わず、このアプリだけのロガーにする（同じ処理の中で複数のアプリを動かすテストで混ざらない）
            preserveStaticLogger: true);
        return target;
    }

    /// <summary>アプリの組み立て前に、保存済みの設定を読む。</summary>
    public static T? ReadStored<T>(string dataDirectory, string key) where T : class
        => ReadStored<T>(StorageTarget.Sqlite(dataDirectory), key);

    /// <summary>アプリの組み立て前に、保存済みの設定を読む。</summary>
    public static T? ReadStored<T>(StorageTarget target, string key) where T : class
        => new SettingsStore(new EfConfigStore(() => AppDatabase.Open(target), TimeProvider.System, []))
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
