using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataViewer.Core.Settings;
using Microsoft.EntityFrameworkCore;

namespace DataViewer.Infrastructure.Storage;

public sealed class EfSettingsStore(Func<AppDbContext> open, TimeProvider time) : ISettingsStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        // 履歴を人が読めるよう、日本語をそのまま保存する。HTML には埋め込まない
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public async Task<StoredSetting<T>?> GetAsync<T>(string key, CancellationToken ct) where T : class
    {
        await using var db = open();
        var entity = await db.AppSettings.AsNoTracking().SingleOrDefaultAsync(x => x.Key == key, ct);
        if (entity is null)
        {
            return null;
        }

        var value = JsonSerializer.Deserialize<T>(entity.ValueJson, Json)
            ?? throw new InvalidDataException($"設定「{key}」の内容が空です。");
        return new StoredSetting<T>(value, entity.Version);
    }

    public async Task<int> SaveAsync<T>(
        string key, T value, int expectedVersion, string changedBy, CancellationToken ct)
        where T : class
    {
        var json = JsonSerializer.Serialize(value, Json);
        var version = expectedVersion + 1;

        await using var db = open();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (expectedVersion == 0)
        {
            if (await db.AppSettings.AnyAsync(x => x.Key == key, ct))
            {
                throw new SettingsConflictException(key);
            }

            db.AppSettings.Add(new AppSettingEntity { Key = key, ValueJson = json, Version = version });
        }
        else
        {
            // 版番号の確認と更新を 1 文で行い、間に別の更新が入らないようにする
            var updated = await db.AppSettings
                .Where(x => x.Key == key && x.Version == expectedVersion)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(x => x.ValueJson, json).SetProperty(x => x.Version, version), ct);
            if (updated == 0)
            {
                throw new SettingsConflictException(key);
            }
        }

        db.ConfigHistories.Add(new ConfigHistoryEntity
        {
            Id = Guid.CreateVersion7(),
            EntityType = "AppSetting",
            EntityId = key,
            Version = version,
            Json = json,
            ChangedBy = changedBy,
            ChangedAt = time.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return version;
    }
}
