using DataViewer.Server.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataViewer.Integration.Tests;

/// <summary>VS のデバッグで、画面のコードを直すと自動でビルドし直す。</summary>
public sealed class ClientWatcherTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("dv-watch-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ClientWatcher Create(string environment, string? command)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Client:WatchCommand"] = command,
            ["Client:Root"] = _directory,
        }).Build();
        return new ClientWatcher(configuration, new Env(environment), NullLogger<ClientWatcher>.Instance);
    }

    [Fact]
    public async Task 開発環境で指定があれば起動し_止めると終わらせる()
    {
        var watcher = Create(Environments.Development, "echo started > started.txt && sleep 30");

        await watcher.StartAsync(Ct);
        await WaitUntil(() => File.Exists(Path.Combine(_directory, "started.txt")));
        await watcher.StopAsync(Ct);

        Assert.True(watcher.HasExited);
    }

    [Fact]
    public async Task 本番では指定があっても起動しない()
    {
        var watcher = Create(Environments.Production, "echo started > started.txt");

        await watcher.StartAsync(Ct);
        await Task.Delay(500, Ct);

        Assert.False(File.Exists(Path.Combine(_directory, "started.txt")));
        await watcher.StopAsync(Ct);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(100, Ct);
        }

        Assert.True(condition());
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "test";

        public string ContentRootPath { get; set; } = "/";

        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}
