using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Settings;
using DataViewer.Infrastructure.Storage;
using DataViewer.Server.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;

namespace DataViewer.Integration.Tests;

public sealed class StorageStartupTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private static WebApplicationBuilder CreateBuilder(string dataDirectory)
        => WebApplication.CreateBuilder([$"--Storage:DataDirectory={dataDirectory}"]);

    [Fact]
    public void 置き場所がなければ作ってDBを用意する()
    {
        var path = Path.Combine(_temp.Path, "新しい場所");

        var actual = StorageStartup.Prepare(CreateBuilder(path));

        Assert.Equal(StorageTarget.Sqlite(path), actual);
        Assert.True(File.Exists(Path.Combine(path, "dataviewer.db")));
        Assert.Null(StorageStartup.ReadStored<SystemSettings>(path, SystemSettings.Key));
    }

    [Fact]
    public async Task 保存済みの設定を起動前に読める()
    {
        AppDatabase.Migrate(_temp.Path);
        var store = new SettingsStore(new EfConfigStore(() => AppDatabase.Open(_temp.Path), TimeProvider.System, []));
        await store.SaveAsync(SystemSettings.Key, new SystemSettings("保存済み"), 0, "U1", TestContext.Current.CancellationToken);

        Assert.Equal("保存済み", StorageStartup.ReadStored<SystemSettings>(_temp.Path, SystemSettings.Key)?.SystemName);
    }

    [Fact]
    public void サーバー固有の設定ファイルを最も優先する()
    {
        File.WriteAllText(Path.Combine(_temp.Path, "appsettings.local.json"), """{ "Sample": "サーバー固有" }""");
        var builder = WebApplication.CreateBuilder([$"--Storage:DataDirectory={_temp.Path}", "--Sample=引数"]);

        StorageStartup.Prepare(builder);

        Assert.Equal("サーバー固有", builder.Configuration["Sample"]);
    }

    [Fact]
    public void 置き場所に書き込めないと理由を示して止まる()
    {
        var file = Path.Combine(_temp.Path, "ファイル");
        File.WriteAllText(file, "");
        var path = Path.Combine(file, "data");

        var ex = Assert.Throws<InvalidOperationException>(() => StorageStartup.Prepare(CreateBuilder(path)));

        Assert.Contains(path, ex.Message);
        Assert.Contains("書き込み", ex.Message);
    }

    [Fact]
    public void SqlServerで接続文字列がなければ起動しない()
    {
        var builder = WebApplication.CreateBuilder([$"--Storage:DataDirectory={_temp.Path}", "--Storage:Provider=SqlServer"]);

        var ex = Assert.Throws<InvalidOperationException>(() => StorageStartup.Prepare(builder));

        Assert.Contains("ConnectionStrings:AppDatabase", ex.Message);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("366")]
    public void バックアップの世代が範囲外なら起動しない(string generations)
    {
        var builder = WebApplication.CreateBuilder([$"--Storage:DataDirectory={_temp.Path}", $"--Backup:Generations={generations}"]);

        var ex = Assert.Throws<InvalidOperationException>(() => StorageStartup.Prepare(builder));

        Assert.Contains("Backup:Generations", ex.Message);
    }

    [Fact]
    public async Task 引き継ぎのなかった版の権限を_起動時に一度だけ移す()
    {
        var ct = TestContext.Current.CancellationToken;
        AppDatabase.Migrate(_temp.Path);
        var store = new EfConfigStore(() => AppDatabase.Open(_temp.Path), TimeProvider.System, []);
        var allow = new PermissionsConfig([new(new(SubjectType.User, "U1"), Right.View, Effect.Allow)]);
        await store.ApplyAsync(
            [new SaveConfig(ConfigType.Permissions, "Menu:*", allow, 0), new SaveConfig(ConfigType.Permissions, "Screen:*", allow, 0)], "U1", ct);

        StorageStartup.Prepare(CreateBuilder(_temp.Path));

        async Task<ConfigSnapshot> ReadAsync()
            => await new EfConfigStore(() => AppDatabase.Open(_temp.Path), TimeProvider.System, []).GetSnapshotAsync(ct);
        var after = await ReadAsync();
        var permission = Assert.Single(after.All<PermissionsConfig>(ConfigType.Permissions));
        Assert.Equal(("Screen:*", true, 2), (permission.Key, permission.Value.Value.Inherits, permission.Value.Version));

        StorageStartup.Prepare(CreateBuilder(_temp.Path));

        Assert.Equal(after.Revision, (await ReadAsync()).Revision);
    }
}
