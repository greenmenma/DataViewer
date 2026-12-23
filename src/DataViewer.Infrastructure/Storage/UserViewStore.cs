using Microsoft.Data.Sqlite;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace DataViewer.Infrastructure.Storage;

/// <summary>誰の、どの画面の、何か。</summary>
public sealed record UserViewScope(string UserId, string ScreenId, UserViewKind Kind);

public sealed record UserView(Guid Id, string Name, string Json);

/// <summary>誰の、どの画面の、何か、まで含めた 1 件。</summary>
public sealed record UserViewRecord(string UserId, string ScreenId, UserViewKind Kind, string Name, string Json);

public enum UserViewResult
{
    Saved,
    NotFound,
    NameExists,
}

/// <summary>利用者ごとの検索条件と表示設定。ほかの人のものには触れない。</summary>
public sealed class UserViewStore(Func<AppDbContext> open)
{
    private const int UniqueViolation = 2067;

    public async Task<IReadOnlyList<UserView>> ListAsync(UserViewScope scope, CancellationToken ct)
    {
        await using var db = open();
        return await In(db, scope).OrderBy(x => x.Name).Select(x => new UserView(x.Id, x.Name, x.Json)).ToListAsync(ct);
    }

    /// <returns>同じ名前がすでにあれば null。</returns>
    public async Task<Guid?> CreateAsync(UserViewScope scope, string name, string json, CancellationToken ct)
    {
        await using var db = open();
        var entity = new UserViewEntity
        {
            Id = Guid.CreateVersion7(), UserId = scope.UserId, ScreenId = scope.ScreenId, Kind = scope.Kind, Name = name, Json = json,
        };
        db.UserViews.Add(entity);
        try
        {
            await db.SaveChangesAsync(ct);
            return entity.Id;
        }
        catch (DbUpdateException ex) when (IsDuplicate(ex.InnerException))
        {
            return null;
        }
    }

    public async Task<UserViewResult> UpdateAsync(UserViewScope scope, Guid id, string name, string json, CancellationToken ct)
    {
        await using var db = open();
        try
        {
            var count = await In(db, scope).Where(x => x.Id == id)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.Name, name).SetProperty(y => y.Json, json), ct);
            return count > 0 ? UserViewResult.Saved : UserViewResult.NotFound;
        }
        catch (Exception ex) when (IsDuplicate(ex) || IsDuplicate(ex.InnerException))
        {
            return UserViewResult.NameExists;
        }
    }

    /// <summary>名前のない 1 件を、なければ作り、あれば置き換える。</summary>
    public async Task SetAsync(UserViewScope scope, string json, CancellationToken ct)
    {
        // 2 つのタブから同時に保存されても、どちらかが残るようにする
        if (await ReplaceAsync() == 0 && await CreateAsync(scope, "", json, ct) is null)
        {
            await ReplaceAsync();
        }

        async Task<int> ReplaceAsync()
        {
            await using var db = open();
            return await In(db, scope).ExecuteUpdateAsync(x => x.SetProperty(y => y.Json, json), ct);
        }
    }

    /// <param name="id">null なら、その種類のすべて。</param>
    /// <returns>消したものがあるか。</returns>
    public async Task<bool> DeleteAsync(UserViewScope scope, Guid? id, CancellationToken ct)
    {
        await using var db = open();
        return await In(db, scope).Where(x => id == null || x.Id == id).ExecuteDeleteAsync(ct) > 0;
    }

    /// <summary>全員の全件。設定の書き出しに使う。</summary>
    public async Task<IReadOnlyList<UserViewRecord>> ListAllAsync(CancellationToken ct)
    {
        await using var db = open();
        return await db.UserViews.AsNoTracking()
            .OrderBy(x => x.UserId).ThenBy(x => x.ScreenId).ThenBy(x => x.Kind).ThenBy(x => x.Name)
            .Select(x => new UserViewRecord(x.UserId, x.ScreenId, x.Kind, x.Name, x.Json))
            .ToListAsync(ct);
    }

    /// <summary>全員の全件を置き換える。設定の取り込みに使う。</summary>
    public async Task ReplaceAllAsync(IReadOnlyList<UserViewRecord> views, CancellationToken ct)
    {
        // SQL Server では一時的な失敗のときに丸ごとやり直す
        await using var probe = open();
        await probe.Database.CreateExecutionStrategy().ExecuteAsync(() => ReplaceAllOnceAsync(views, ct));
    }

    private async Task ReplaceAllOnceAsync(IReadOnlyList<UserViewRecord> views, CancellationToken ct)
    {
        await using var db = open();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.UserViews.ExecuteDeleteAsync(ct);
        db.UserViews.AddRange(views.Select(x => new UserViewEntity
        {
            Id = Guid.CreateVersion7(), UserId = x.UserId, ScreenId = x.ScreenId, Kind = x.Kind, Name = x.Name, Json = x.Json,
        }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private static IQueryable<UserViewEntity> In(AppDbContext db, UserViewScope scope)
        => db.UserViews.AsNoTracking()
            .Where(x => x.UserId == scope.UserId && x.ScreenId == scope.ScreenId && x.Kind == scope.Kind);

    private static bool IsDuplicate(Exception? ex)
        => ex is SqliteException { SqliteExtendedErrorCode: UniqueViolation }
            // 2601：一意の索引に重なる行、2627：一意の制約に重なる行
            or SqlException { Number: 2601 or 2627 };
}
