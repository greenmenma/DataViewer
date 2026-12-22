using System.Text.Json;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Queries;
using DataViewer.Core.Settings;
using DataViewer.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace DataViewer.Server.Api.Admin;

/// <param name="Version">画面で見ていた、今の版番号。削除済みなら 0。</param>
public sealed record RestoreInput(int Version);

/// <summary>設定の変更履歴と復元、拒否したアクセスの記録。</summary>
public static class HistoryApi
{
    private const int PageSize = 50;

    public static void Map(IEndpointRouteBuilder admin)
    {
        admin.MapGet("/history", async (
            Func<AppDbContext> open, IConfigStore store, CancellationToken ct, string? type = null, int skip = 0) =>
        {
            await using var db = open();
            var query = db.ConfigHistories.AsNoTracking();
            if (Enum.TryParse<ConfigType>(type, ignoreCase: true, out var parsed))
            {
                query = query.Where(x => x.EntityType == parsed.ToString());
            }

            var rows = await query.OrderByDescending(x => x.ChangedAt).ThenByDescending(x => x.Version).ThenBy(x => x.Id)
                .Skip(Math.Max(skip, 0)).Take(PageSize + 1).ToListAsync(ct);
            var snapshot = await store.GetSnapshotAsync(ct);
            return new { Items = rows.Take(PageSize).Select(x => Describe(x, snapshot)), HasMore = rows.Count > PageSize };
        });

        admin.MapGet("/history/{id:guid}", async (Guid id, Func<AppDbContext> open, IConfigStore store, CancellationToken ct) =>
        {
            await using var db = open();
            if (await db.ConfigHistories.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) is not { } entry)
            {
                return ApiProblems.NotFound();
            }

            var isDelete = entry.Action == "Delete";
            var previous = await db.ConfigHistories.AsNoTracking()
                .Where(x => x.EntityType == entry.EntityType && x.EntityId == entry.EntityId && x.Version < entry.Version)
                .OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
            var snapshot = await store.GetSnapshotAsync(ct);
            return Results.Ok(new
            {
                Entry = Describe(entry, snapshot),
                Before = isDelete ? Parse(entry.Json) : previous is null || previous.Action == "Delete" ? (JsonElement?)null : Parse(previous.Json),
                After = isDelete ? (JsonElement?)null : Parse(entry.Json),
                CurrentVersion = snapshot.Documents
                    .FirstOrDefault(x => x.Type == TypeOf(entry) && x.Id == entry.EntityId)?.Version ?? 0,
            });
        });

        admin.MapPost("/history/{id:guid}/restore", async (
            Guid id, RestoreInput body, Func<AppDbContext> open, IConfigStore store, ConfigWriter writer, CancellationToken ct,
            bool confirmed = false) =>
        {
            await using var db = open();
            if (await db.ConfigHistories.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) is not { } entry)
            {
                return ApiProblems.NotFound();
            }

            var type = TypeOf(entry);
            object value = type == ConfigType.Connection
                ? RestoreConnection(entry, await store.GetSnapshotAsync(ct))
                : Parse(entry.Json);
            // 権限に関わらない設定なら、締め出しの検査は不要
            var affectsAccess = type is ConfigType.UserSource or ConfigType.Group or ConfigType.AccessRules or ConfigType.Permissions;
            var after = await writer.ApplyAsync(
                [new SaveConfig(type, entry.EntityId, value, body.Version)], confirmed || !affectsAccess, ct);
            return Results.Ok(new { version = after.Documents.Single(x => x.Type == type && x.Id == entry.EntityId).Version });
        });

        admin.MapGet("/access-log", async (Func<AppDbContext> open, CancellationToken ct, int skip = 0) =>
        {
            await using var db = open();
            var rows = await db.AccessLogs.AsNoTracking().OrderByDescending(x => x.At).ThenBy(x => x.Id)
                .Skip(Math.Max(skip, 0)).Take(PageSize + 1).ToListAsync(ct);
            return new
            {
                Items = rows.Take(PageSize).Select(x => new { x.Id, x.UserId, x.Path, x.Reason, x.At }),
                HasMore = rows.Count > PageSize,
            };
        });
    }

    private static ConfigType TypeOf(ConfigHistoryEntity x) => Enum.Parse<ConfigType>(x.EntityType);

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    private static object Describe(ConfigHistoryEntity x, ConfigSnapshot snapshot)
        => new { x.Id, Type = TypeOf(x), Name = NameOf(x, snapshot), x.Version, Action = x.Action.ToLowerInvariant(), x.ChangedBy, x.ChangedAt };

    private static string NameOf(ConfigHistoryEntity x, ConfigSnapshot snapshot) => TypeOf(x) switch
    {
        ConfigType.AppSetting => x.EntityId == SystemSettings.Key ? "システム" : "認証",
        ConfigType.UserSource => "ユーザー情報",
        ConfigType.AccessRules => "利用許可",
        ConfigType.Permissions => ConfigUsage.LabelOf(snapshot, Resource.Parse(x.EntityId)) + "の権限",
        _ => Parse(x.Json).TryGetProperty("name", out var name) ? name.GetString() ?? "" : "",
    };

    /// <summary>履歴にパスワードはないため、接続先が今と同じときだけ今のパスワードを使う。</summary>
    private static ConnectionConfig RestoreConnection(ConfigHistoryEntity entry, ConfigSnapshot snapshot)
    {
        var old = JsonSerializer.Deserialize<ConnectionConfig>(entry.Json, ConfigJson.Options)!;
        var current = snapshot.Find<ConnectionConfig>(ConfigType.Connection, entry.EntityId)?.Value;
        return old with { Read = WithPassword(old.Read, current?.Read), Write = WithPassword(old.Write, current?.Write) };

        ConnectionAccount? WithPassword(ConnectionAccount? account, ConnectionAccount? now)
            => account is not null && now is not null && old.HasSameTarget(current!) && account.UserName == now.UserName
                ? account with { ProtectedPassword = now.ProtectedPassword }
                : account;
    }
}
