using DataViewer.Core.Configuration;
using DataViewer.Core.Settings;
using DataViewer.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DataViewer.Integration.Tests;

public sealed class ConfigStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _temp.Dispose();

    private EfConfigStore CreateStore(params IConfigValidator[] validators)
    {
        AppDatabase.Migrate(_temp.Path);
        return new EfConfigStore(() => AppDatabase.Open(_temp.Path), TimeProvider.System, validators);
    }

    private static SaveConfig Save(string id, string name, int version)
        => new(ConfigType.AppSetting, id, new SystemSettings(name), version);

    private static string? NameOf(ConfigSnapshot snapshot, string id)
        => snapshot.Find<SystemSettings>(ConfigType.AppSetting, id)?.Value.SystemName;

    [Fact]
    public async Task ブラウザーが打ち切った要求でも例外を出さずに設定を読む()
    {
        // 手元の DB で数ミリ秒で終わるため、打ち切りでは止めない（VS のデバッグが毎回止まらないように）
        var store = CreateStore();
        await store.GetSnapshotAsync(Ct);

        var snapshot = await store.GetSnapshotAsync(new CancellationToken(canceled: true));

        Assert.NotNull(snapshot);
    }

    [Fact]
    public async Task 段階1で保存した設定を引き継ぐ()
    {
        await using (var db = AppDatabase.Open(_temp.Path))
        {
            await db.GetService<IMigrator>().MigrateAsync("Initial", Ct);
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO "AppSetting" ("Key", "ValueJson", "Version") VALUES ('system', '{{"systemName":"受注ビューアー"}}', 3);
                INSERT INTO "ConfigHistory" ("Id", "EntityType", "EntityId", "Version", "Json", "ChangedBy", "ChangedAt")
                VALUES ('0198A000-0000-7000-8000-000000000001', 'AppSetting', 'system', 3, '{{}}', 'U1', '2026-12-22T00:00:00Z');
                """,
                Ct);
        }

        var stored = (await CreateStore().GetSnapshotAsync(Ct)).Find<SystemSettings>(ConfigType.AppSetting, "system");

        Assert.Equal(("受注ビューアー", 3), (stored!.Value.SystemName, stored.Version));
        await using var after = AppDatabase.Open(_temp.Path);
        Assert.Equal("Save", (await after.ConfigHistories.SingleAsync(Ct)).Action);
    }

    [Fact]
    public async Task 複数の変更は全部成功か全部失敗になる()
    {
        var store = CreateStore();
        await store.ApplyAsync([Save("a", "最初", 0), Save("b", "最初", 0)], "U1", Ct);

        await Assert.ThrowsAsync<SettingsConflictException>(
            () => store.ApplyAsync([Save("a", "変更", 1), Save("b", "変更", 9)], "U1", Ct));

        Assert.Equal("最初", NameOf(await store.GetSnapshotAsync(Ct), "a"));
        await using var db = AppDatabase.Open(_temp.Path);
        Assert.Equal(2, await db.ConfigHistories.CountAsync(Ct));
    }

    private sealed class NoBadName : IConfigValidator
    {
        public IEnumerable<ConfigError> Validate(ConfigSnapshot after)
            => after.All<SystemSettings>(ConfigType.AppSetting).Values.Any(x => x.Value.SystemName == "不正")
                ? [new("systemName", "使えない名前です。")]
                : [];
    }

    [Fact]
    public async Task 検査に通らない変更は保存しない()
    {
        var store = CreateStore(new NoBadName());

        var ex = await Assert.ThrowsAsync<ConfigValidationException>(
            () => store.ApplyAsync([Save("a", "不正", 0)], "U1", Ct));

        Assert.Equal([new ConfigError("systemName", "使えない名前です。")], ex.Errors);
        Assert.Null(NameOf(await store.GetSnapshotAsync(Ct), "a"));
    }

    [Fact]
    public async Task ほかの処理が保存した変更に気づく()
    {
        var first = CreateStore();
        var second = CreateStore();
        await first.GetSnapshotAsync(Ct);

        await second.ApplyAsync([Save("a", "別の処理", 0)], "U1", Ct);

        Assert.Equal("別の処理", NameOf(await first.GetSnapshotAsync(Ct), "a"));
    }

    [Fact]
    public async Task 変更がなければ同じ写しを返す()
    {
        var store = CreateStore();
        var saved = await store.ApplyAsync([Save("a", "名前", 0)], "U1", Ct);

        Assert.Same(saved, await store.GetSnapshotAsync(Ct));
        Assert.Same(saved.Find<SystemSettings>(ConfigType.AppSetting, "a"),
            saved.Find<SystemSettings>(ConfigType.AppSetting, "a"));
    }

    [Fact]
    public async Task 削除すると削除前の内容が履歴に残る()
    {
        var store = CreateStore();
        await store.ApplyAsync([Save("a", "消す名前", 0)], "U1", Ct);

        var after = await store.ApplyAsync([new DeleteConfig(ConfigType.AppSetting, "a", 1)], "U2", Ct);

        Assert.Null(NameOf(after, "a"));
        await using var db = AppDatabase.Open(_temp.Path);
        var last = await db.ConfigHistories.OrderBy(x => x.Version).LastAsync(Ct);
        Assert.Equal(("Delete", 2, "U2"), (last.Action, last.Version, last.ChangedBy));
        Assert.Contains("消す名前", last.Json);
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
    public async Task 同時の保存は片方だけ成功する()
    {
        var first = CreateStore();
        var second = CreateStore();
        await first.ApplyAsync([Save("a", "最初", 0)], "U1", Ct);

        var results = await Task.WhenAll(new[] { first, second }.Select(store => Task.Run(async () =>
        {
            try
            {
                await store.ApplyAsync([Save("a", "変更", 1)], "U1", Ct);
                return "成功";
            }
            catch (SettingsConflictException)
            {
                return "競合";
            }
        })));

        Assert.Equal(["成功", "競合"], results.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task 保存する前に変更後の写しを作れる()
    {
        var store = CreateStore();
        var before = await store.ApplyAsync([Save("a", "前", 0), Save("b", "消す", 0)], "U1", Ct);

        var after = before.With([Save("a", "後", 1), new DeleteConfig(ConfigType.AppSetting, "b", 1)]);

        Assert.Equal(("後", null), (NameOf(after, "a"), NameOf(after, "b")));
        Assert.Equal(("前", "消す"), (NameOf(before, "a"), NameOf(before, "b")));
    }
}
