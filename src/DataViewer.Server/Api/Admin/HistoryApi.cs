using System.Text.Json;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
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
            var snapshot = await store.GetSnapshotAsync(ct);
            object value = type switch
            {
                ConfigType.Connection => RestoreConnection(entry, snapshot),
                // 昔の更新方法は今の DB と合わないことがある。保存し直すまで編集できないようにする
                ConfigType.Screen => WithoutPlan(entry.Json),
                ConfigType.Permissions => Permissions(entry.Json),
                _ => Parse(entry.Json),
            };
            // 権限に関わらない設定なら、締め出しの検査は不要
            var affectsAccess = type is not (ConfigType.AppSetting or ConfigType.Menu or ConfigType.Screen);
            var changes = new List<ConfigChange> { new SaveConfig(type, entry.EntityId, value, body.Version) };
            var permissions = ResourceDeletion.ResourceOf(type, entry.EntityId) is { } resource
                && !snapshot.Documents.Any(x => x.Type == type && x.Id == entry.EntityId)
                ? await FindDeletedPermissionsAsync(db, type, resource, ct)
                : null;
            if (permissions is not null)
            {
                changes.Add(new SaveConfig(ConfigType.Permissions, permissions.EntityId, Permissions(permissions.Json), 0));
            }

            ConfigSnapshot after;
            try
            {
                after = await writer.ApplyAsync(changes, confirmed || !affectsAccess, ct);
            }
            catch (ConfigValidationException ex) when (permissions is not null && ex.Errors.Any(x => x.Field == "entries"))
            {
                // 権限なしで本体だけを戻すと、見せたくない人に見えてしまう
                throw new ConfigValidationException([new("", "一緒に削除した権限に、今は存在しないグループが含まれているため、元に戻せません。新しく追加してください。")]);
            }

            return Results.Ok(new { version = after.Documents.Single(x => x.Type == type && x.Id == entry.EntityId).Version });
        });

        admin.MapGet("/data-changes", (DataChangeLogStore log, IConfigStore store, CancellationToken ct, int skip = 0)
            => DataChangesAsync(log, store, skip, ct));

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

    /// <summary>外部 DB への更新の記録。結果の分からないものは unknown として返す。</summary>
    private static async Task<object> DataChangesAsync(DataChangeLogStore log, IConfigStore store, int skip, CancellationToken ct)
    {
        var (items, hasMore) = await log.ListAsync(skip, PageSize, ct);
        var snapshot = await store.GetSnapshotAsync(ct);
        return new
        {
            Items = items.Select(x => new
            {
                x.Id, x.OperationId, x.UserId, x.ScreenId,
                ScreenName = snapshot.Find<ScreenConfig>(ConfigType.Screen, x.ScreenId)?.Value.Name ?? "（削除した画面）",
                Action = x.Action.ToLowerInvariant(),
                RowKey = Parse(x.RowKeyJson), Changes = Parse(x.ChangesJson),
                Result = x.Result switch { DataChangeLogStore.Succeeded => "succeeded", DataChangeLogStore.Failed => "failed", _ => "unknown" },
                x.At,
            }),
            HasMore = hasMore,
        };
    }

    /// <summary>メニューや検索画面の削除と同時に消した権限。先に消していたものは含めない。</summary>
    private static async Task<ConfigHistoryEntity?> FindDeletedPermissionsAsync(
        AppDbContext db, ConfigType owner, Resource resource, CancellationToken ct)
    {
        var deleted = await LatestAsync(owner, resource.Id);
        var permissions = await LatestAsync(ConfigType.Permissions, resource.Key);
        // 1 回の保存に含まれる変更には、同じ日時を記録している
        return permissions?.Action == "Delete" && permissions.ChangedAt == deleted?.ChangedAt ? permissions : null;

        Task<ConfigHistoryEntity?> LatestAsync(ConfigType type, string id)
            => db.ConfigHistories.AsNoTracking()
                .Where(x => x.EntityType == type.ToString() && x.EntityId == id)
                .OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
    }

    /// <summary>引き継ぎのなかった版の履歴は、引き継ぐものとして戻す。印がないまま残すと、次の起動で移行の対象になる。</summary>
    private static PermissionsConfig Permissions(string json)
    {
        var value = JsonSerializer.Deserialize<PermissionsConfig>(json, ConfigJson.Options)!;
        return new PermissionsConfig(value.Entries, value.Inherits ?? true);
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

    private static ScreenConfig WithoutPlan(string json)
    {
        var screen = JsonSerializer.Deserialize<ScreenConfig>(json, ConfigJson.Options)!;
        return screen with { Edit = screen.Edit with { Plan = null } };
    }
}
