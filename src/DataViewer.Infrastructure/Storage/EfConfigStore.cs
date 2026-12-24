using System.Globalization;
using DataViewer.Core.Configuration;
using DataViewer.Core.Settings;
using Microsoft.EntityFrameworkCore;

namespace DataViewer.Infrastructure.Storage;

/// <summary>全設定をアプリ専用 DB に保存し、読んだ写しをメモリに保つ。</summary>
public sealed class EfConfigStore(
    Func<AppDbContext> open, TimeProvider time, IEnumerable<IConfigValidator> validators) : IConfigStore
{
    private readonly IConfigValidator[] _validators = [.. validators];
    private volatile ConfigSnapshot? _current;

    public async ValueTask<ConfigSnapshot> GetSnapshotAsync(CancellationToken ct)
    {
        // アプリ専用の DB は手元にあり数ミリ秒で読めるため、ブラウザーが要求を打ち切っても止めない。
        // 止めると TaskCanceledException になり、VS のデバッグではそのたびに止まってしまう
        ct = CancellationToken.None;
        await using var db = open();
        // IIS の再起動中は新旧の処理が重なるため、ほかの処理の保存にも番号で気づけるようにする
        var revision = await ReadRevisionAsync(db, ct);
        while (true)
        {
            if (_current is { } current && current.Revision == revision)
            {
                return current;
            }

            var documents = await ReadDocumentsAsync(db, ct);
            var after = await ReadRevisionAsync(db, ct);
            if (after == revision)
            {
                return _current = new ConfigSnapshot(revision, documents);
            }

            // 読んでいる間に保存された。新旧が混ざらないよう読み直す
            revision = after;
        }
    }

    public async Task<ConfigSnapshot> ApplyAsync(
        IReadOnlyList<ConfigChange> changes, string changedBy, CancellationToken ct)
    {
        // SQL Server では一時的な失敗のときに丸ごとやり直す。やり直すたびに新しい DbContext で読み直す
        await using var probe = open();
        return await probe.Database.CreateExecutionStrategy().ExecuteAsync(() => ApplyOnceAsync(changes, changedBy, ct));
    }

    private async Task<ConfigSnapshot> ApplyOnceAsync(
        IReadOnlyList<ConfigChange> changes, string changedBy, CancellationToken ct)
    {
        await using var db = open();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // 更新番号の行を書き換えて、書き込みのロックを取る。以降にほかの保存は入らない。
        // SQLite はトランザクションの開始でロックを取るが、SQL Server はここで初めて取る
        await db.ConfigRevisions.ExecuteUpdateAsync(x => x.SetProperty(r => r.Value, r => r.Value), ct);
        var revision = await db.ConfigRevisions.SingleAsync(ct);
        var entities = await db.ConfigDocuments.ToDictionaryAsync(x => (x.Type, x.Id), ct);
        var changedAt = time.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

        foreach (var change in changes)
        {
            var type = change.Type.ToString();
            entities.TryGetValue((type, change.Id), out var entity);
            if ((entity?.Version ?? 0) != change.ExpectedVersion || (entity is null && change is DeleteConfig))
            {
                throw new SettingsConflictException($"{change.Type}:{change.Id}");
            }

            // 削除した設定を同じ ID で作り直しても、履歴の版番号が重ならないようにする
            var version = 1 + (entity?.Version ?? await db.ConfigHistories
                .Where(x => x.EntityType == type && x.EntityId == change.Id)
                .MaxAsync(x => (int?)x.Version, ct) ?? 0);
            string json;
            if (change is SaveConfig save)
            {
                json = save.ToDocument(version).Json;
                if (entity is null)
                {
                    entity = new ConfigDocumentEntity { Type = type, Id = change.Id, Json = json };
                    db.ConfigDocuments.Add(entity);
                    entities.Add((type, change.Id), entity);
                }

                entity.Json = json;
                entity.Version = version;
            }
            else
            {
                json = entity!.Json;
                db.ConfigDocuments.Remove(entity);
                entities.Remove((type, change.Id));
            }

            db.ConfigHistories.Add(new ConfigHistoryEntity
            {
                Id = Guid.CreateVersion7(),
                EntityType = type,
                EntityId = change.Id,
                Version = version,
                Action = change is SaveConfig ? "Save" : "Delete",
                Json = ConfigSecrets.Remove(change.Type, json),
                ChangedBy = changedBy,
                ChangedAt = changedAt,
            });
        }

        revision.Value++;
        var after = new ConfigSnapshot(revision.Value, entities.Values.Select(ToDocument));
        var errors = _validators.SelectMany(x => x.Validate(after)).ToList();
        if (errors.Count > 0)
        {
            throw new ConfigValidationException(errors);
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return _current = after;
    }

    private static Task<long> ReadRevisionAsync(AppDbContext db, CancellationToken ct)
        => db.ConfigRevisions.Select(x => x.Value).SingleAsync(ct);

    private static async Task<List<ConfigDocument>> ReadDocumentsAsync(AppDbContext db, CancellationToken ct)
        => [.. (await db.ConfigDocuments.AsNoTracking().ToListAsync(ct)).Select(ToDocument)];

    private static ConfigDocument ToDocument(ConfigDocumentEntity x)
        => new(Enum.Parse<ConfigType>(x.Type), x.Id, x.Json, x.Version);
}
