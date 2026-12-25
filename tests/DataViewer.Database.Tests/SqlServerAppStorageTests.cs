using DataViewer.Core.Configuration;
using DataViewer.Core.Settings;
using DataViewer.Infrastructure.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace DataViewer.Database.Tests;

/// <summary>アプリ専用 DB を SQL Server に置いたときの動き。テストごとに新しい DB を作る。</summary>
public sealed class SqlServerAppStorageTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>, IAsyncLifetime
{
    private readonly string _database = $"dv_app_{Guid.NewGuid():N}";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private StorageTarget Target => new(StorageProvider.SqlServer, Path.GetTempPath(), fixture.AppConnectionString(_database));

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (fixture.Unavailable is not null)
        {
            return;
        }

        SqlConnection.ClearAllPools();
        await using var connection = new SqlConnection(fixture.AppConnectionString("master"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"IF DB_ID('{_database}') IS NOT NULL BEGIN ALTER DATABASE [{_database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_database}]; END";
        await command.ExecuteNonQueryAsync();
    }

    private EfConfigStore CreateStore()
    {
        Assert.SkipWhen(fixture.Unavailable is not null, fixture.Unavailable ?? "");
        AppDatabase.Migrate(Target);
        return new EfConfigStore(() => AppDatabase.Open(Target), TimeProvider.System, []);
    }

    private static SaveConfig Save(string id, string name, int version)
        => new(ConfigType.AppSetting, id, new SystemSettings(name), version);

    [Fact]
    public async Task 新しいDBに最新の構造を作れる()
    {
        CreateStore();

        AppDatabase.Migrate(Target);

        await using var db = AppDatabase.Open(Target);
        Assert.IsType<SqlServerAppDbContext>(db);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
    }

    [Fact]
    public async Task 設定を保存して読める()
    {
        var store = CreateStore();

        await store.ApplyAsync([Save("a", "受注ビューアー", 0)], "U1", Ct);

        var stored = (await CreateStore().GetSnapshotAsync(Ct)).Find<SystemSettings>(ConfigType.AppSetting, "a");
        Assert.Equal(("受注ビューアー", 1), (stored!.Value.SystemName, stored.Version));
        await using var db = AppDatabase.Open(Target);
        Assert.Equal(1, await db.ConfigHistories.CountAsync(Ct));
    }

    [Fact]
    public async Task 同時の保存は片方だけ成功する()
    {
        var first = CreateStore();
        var second = CreateStore();
        await first.ApplyAsync([Save("a", "最初", 0)], "U1", Ct);

        for (var round = 0; round < 5; round++)
        {
            var version = (await first.GetSnapshotAsync(Ct)).Find<SystemSettings>(ConfigType.AppSetting, "a")!.Version;
            var results = await Task.WhenAll(new[] { first, second }.Select(store => Task.Run(async () =>
            {
                try
                {
                    await store.ApplyAsync([Save("a", "変更", version)], "U1", Ct);
                    return "成功";
                }
                catch (SettingsConflictException)
                {
                    return "競合";
                }
            })));

            Assert.Equal(["成功", "競合"], results.Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public async Task 利用者の条件の名前が重なると作らない()
    {
        CreateStore();
        var views = new UserViewStore(() => AppDatabase.Open(Target));
        var scope = new UserViewScope("U1", "s1", UserViewKind.Filter);

        Assert.NotNull(await views.CreateAsync(scope, "今月", "{}", Ct));
        Assert.Null(await views.CreateAsync(scope with { UserId = "u1" }, "今月", "{}", Ct));
    }

    [Fact]
    public async Task 全角と半角やかなの違うユーザーIDは別の人として扱う()
    {
        CreateStore();
        var views = new UserViewStore(() => AppDatabase.Open(Target));
        var scope = new UserViewScope("U1", "s1", UserViewKind.Filter);

        // 大文字・小文字は区別しないが、全角・半角とひらがな・カタカナは区別する（SQLite の NOCASE と同じ考え方）
        Assert.NotNull(await views.CreateAsync(scope, "今月", "{}", Ct));
        Assert.NotNull(await views.CreateAsync(scope with { UserId = "Ｕ１" }, "今月", "{}", Ct));
        Assert.NotNull(await views.CreateAsync(scope with { UserId = "やまだ" }, "今月", "{}", Ct));
        Assert.NotNull(await views.CreateAsync(scope with { UserId = "ヤマダ" }, "今月", "{}", Ct));
    }

    [Fact]
    public async Task 全角と半角やかなの違う名前の条件は別の条件として保存できる()
    {
        CreateStore();
        var views = new UserViewStore(() => AppDatabase.Open(Target));
        var scope = new UserViewScope("U1", "s1", UserViewKind.Filter);

        // 取り込みの確認（大文字・小文字だけを同じとみなす）と、保存先の一意の決まりをそろえる
        Assert.NotNull(await views.CreateAsync(scope, "テスト", "{}", Ct));
        Assert.NotNull(await views.CreateAsync(scope, "ﾃｽﾄ", "{}", Ct));
        Assert.NotNull(await views.CreateAsync(scope, "てすと", "{}", Ct));
        Assert.NotNull(await views.CreateAsync(scope with { ScreenId = "ｓ１" }, "テスト", "{}", Ct));
        Assert.Null(await views.CreateAsync(scope, "てすと", "{}", Ct));
    }

    [Fact]
    public void Azure_SQLの一時的な接続の失敗をやり直す()
    {
        // 設定だけを見て接続はしないため、実物の DB がなくても確かめられる
        using var db = AppDatabase.Open(new StorageTarget(StorageProvider.SqlServer, Path.GetTempPath(), "Server=unused;Database=unused"));

        Assert.True(db.Database.CreateExecutionStrategy().RetriesOnFailure);
    }

    [Fact]
    public async Task やり直しを有効にしても利用者の条件をまとめて置き換えられる()
    {
        CreateStore();
        var views = new UserViewStore(() => AppDatabase.Open(Target));
        await views.CreateAsync(new UserViewScope("U1", "s1", UserViewKind.Filter), "古い", "{}", Ct);

        await views.ReplaceAllAsync([new UserViewRecord("U2", "s1", UserViewKind.Filter, "新しい", "{}")], Ct);

        Assert.Equal(["新しい"], (await views.ListAllAsync(Ct)).Select(x => x.Name));
    }

    [Fact]
    public async Task 削除した後に同じIDで作り直すと版番号が続く()
    {
        var store = CreateStore();
        await store.ApplyAsync([Save("a", "一", 0)], "U1", Ct);
        await store.ApplyAsync([new DeleteConfig(ConfigType.AppSetting, "a", 1)], "U1", Ct);

        var after = await store.ApplyAsync([Save("a", "二", 0)], "U1", Ct);

        Assert.Equal(3, after.Find<SystemSettings>(ConfigType.AppSetting, "a")!.Version);
    }

    [Fact]
    public async Task SqlServerを保存先にしてアプリが起動する()
    {
        Assert.SkipWhen(fixture.Unavailable is not null, fixture.Unavailable ?? "");
        var directory = Directory.CreateTempSubdirectory("dv-app-");
        try
        {
            Directory.CreateDirectory(Path.Combine(directory.FullName, "wwwroot"));
            File.WriteAllText(Path.Combine(directory.FullName, "wwwroot", "index.html"), """<html><head><base href="/"></head></html>""");
            await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
                .UseWebRoot(Path.Combine(directory.FullName, "wwwroot"))
                .UseSetting("Storage:DataDirectory", directory.FullName)
                .UseSetting("Storage:Provider", "SqlServer")
                .UseSetting("ConnectionStrings:AppDatabase", fixture.AppConnectionString(_database))
                .UseSetting("Authentication:Mode", "Development")
                .UseSetting("Authentication:DevelopmentUserId", "U1")
                .UseSetting("Access:BootstrapAdministrators:0", "U1"));
            using var client = app.CreateClient();

            Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync("/api/health", Ct)).StatusCode);
            Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync("/api/session", Ct)).StatusCode);
            Assert.False(File.Exists(Path.Combine(directory.FullName, AppDatabase.FileName)));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
