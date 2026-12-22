using Microsoft.EntityFrameworkCore;

namespace DataViewer.Infrastructure.Storage;

/// <param name="Action">Insert、Update、Delete のどれか。</param>
public sealed record DataChange(string Action, string RowKeyJson, string ChangesJson);

/// <summary>外部 DB への更新の記録。外部 DB とは同じトランザクションにできないため、前後に分けて書く。</summary>
public sealed class DataChangeLogStore(Func<AppDbContext> open, TimeProvider time)
{
    public const string Pending = "Pending";
    public const string Succeeded = "Succeeded";
    public const string Failed = "Failed";

    /// <summary>更新の前に、結果の分からない記録として書く。</summary>
    /// <returns>結果を書くときに使う番号。</returns>
    public async Task<Guid> BeginAsync(string userId, string screenId, IReadOnlyList<DataChange> changes, CancellationToken ct)
    {
        var operationId = Guid.CreateVersion7();
        var at = time.GetUtcNow().ToString("O");
        await using var db = open();
        db.DataChangeLogs.AddRange(changes.Select(x => new DataChangeLogEntity
        {
            Id = Guid.CreateVersion7(), OperationId = operationId, UserId = userId, ScreenId = screenId, RowKeyJson = x.RowKeyJson,
            Action = x.Action, ChangesJson = x.ChangesJson, Result = Pending, At = at,
        }));
        await db.SaveChangesAsync(ct);
        return operationId;
    }

    public async Task FinishAsync(Guid operationId, bool succeeded, CancellationToken ct)
    {
        await using var db = open();
        await db.DataChangeLogs.Where(x => x.OperationId == operationId)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.Result, succeeded ? Succeeded : Failed), ct);
    }

    /// <summary>新しい順。</summary>
    public async Task<(IReadOnlyList<DataChangeLogEntity> Items, bool HasMore)> ListAsync(int skip, int take, CancellationToken ct)
    {
        await using var db = open();
        var rows = await db.DataChangeLogs.AsNoTracking().OrderByDescending(x => x.At).ThenBy(x => x.Id)
            .Skip(Math.Max(skip, 0)).Take(take + 1).ToListAsync(ct);
        return (rows.Take(take).ToList(), rows.Count > take);
    }
}
