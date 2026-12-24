using System.Globalization;
using System.Text.Json;
using DataViewer.Core.Configuration;
using DataViewer.Core.Settings;
using DataViewer.Core.Transfer;
using DataViewer.Infrastructure.Storage;
using DataViewer.Server.Access;
using DataViewer.Server.Authentication;
using Microsoft.EntityFrameworkCore;

namespace DataViewer.Server.Api.Admin;

public sealed record TransferExportInput(bool IncludeUserViews = true);

/// <summary>設定の書き出しと取り込み（確認と反映）、バックアップの一覧。</summary>
public static partial class TransferApi
{
    /// <summary>取り込むファイルの上限。アイコン（1 つ 256KB まで）を含めても十分な大きさ。</summary>
    internal const long MaxFileBytes = 20 * 1024 * 1024;

    private const string FileNamePrefix = "dataviewer-settings_";

    private static readonly string[] IconTypes = ["image/png", "image/svg+xml"];

    /// <param name="admin">管理者だけが使える API のまとまり。</param>
    public static void Map(IEndpointRouteBuilder admin)
    {
        var group = admin.MapGroup("/transfer");

        group.MapPost("/export", async (
            TransferExportInput? body, IConfigStore store, Func<AppDbContext> open, UserViewStore views,
            ICurrentUser user, TimeProvider time, HttpContext context, CancellationToken ct) =>
        {
            var snapshot = await store.GetSnapshotAsync(ct);
            var now = time.GetUtcNow();
            var package = await CreatePackageAsync(snapshot, open, views, body?.IncludeUserViews ?? true, user.UserId, now, ct);

            var buffer = new MemoryStream();
            SettingsPackageJson.Write(package, buffer);
            buffer.Position = 0;
            LogExported(Logger(context), user.UserId, package.Settings.Count, package.Icons.Count, package.UserViews?.Count);
            var local = TimeZoneInfo.ConvertTime(now, snapshot.GetTimeZone());
            var fileName = FileNamePrefix + local.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture) + ".json";
            return Results.File(buffer, "application/json", fileName);
        });

        group.MapPost("/import/preview", async (
            HttpRequest request, IEnumerable<ISettingsImporter> importers, IConfigStore store,
            IEnumerable<IConfigValidator> validators, ConfigWriter writer, CancellationToken ct) =>
        {
            var (source, problem) = await ReadAsync(request, importers, ct);
            if (problem is not null)
            {
                return problem;
            }

            var plan = ImportPlanner.Plan(source!, await store.GetSnapshotAsync(ct), validators, writer.ConvertImportedUserId);
            return Results.Ok(new
            {
                plan.BaseRevision,
                Summary = plan.Summary.Where(x => x.Type != ConfigType.AppSetting || x.Added + x.Changed + x.Deleted + x.Unchanged > 0),
                Icons = source!.Package.Icons.Count,
                UserViews = source.Package.UserViews?.Count,
                plan.Notes,
                plan.Errors,
                plan.CanApply,
            });
        }).DisableAntiforgery(); // トークンは UseCsrfCheck で確かめている

        group.MapPost("/import/apply", async (
            HttpRequest request, IEnumerable<ISettingsImporter> importers, IConfigStore store,
            IEnumerable<IConfigValidator> validators, ConfigWriter writer, Func<AppDbContext> open, UserViewStore views,
            ICurrentUser user, StorageTarget storage, TimeProvider time, HttpContext context, CancellationToken ct) =>
        {
            var (source, problem) = await ReadAsync(request, importers, ct);
            if (problem is not null)
            {
                return problem;
            }

            var form = await request.ReadFormAsync(ct);
            var current = await store.GetSnapshotAsync(ct);
            if (!long.TryParse(form["baseRevision"], CultureInfo.InvariantCulture, out var baseRevision) || baseRevision != current.Revision)
            {
                return ChangedProblem();
            }

            var plan = ImportPlanner.Plan(source!, current, validators, writer.ConvertImportedUserId);
            if (!plan.CanApply)
            {
                throw new ConfigValidationException(plan.Errors);
            }

            // 取り込みを取り消せるよう、置き換える前の設定（利用者の条件を含む）をファイルに残す
            var savedAs = await SaveCurrentAsync(current, open, views, storage, user.UserId, time.GetUtcNow(), ct);
            // アイコンは足すか上書きするだけで、設定より先に入れても害がない（メニューが欠けた画像を指さない）
            await SaveIconsAsync(open, source!.Package.Icons, ct);
            try
            {
                if (plan.Changes.Count > 0)
                {
                    await writer.ApplyAsync(plan.Changes, form["confirmed"] == "true", ct, via: "取り込み");
                }
            }
            catch (SettingsConflictException)
            {
                // 確認の後、反映までの間にほかの管理者が保存した
                return ChangedProblem();
            }

            if (source.Package.UserViews is { } userViews)
            {
                await views.ReplaceAllAsync([.. userViews.Select(ToRecord)], ct);
            }

            var after = await store.GetSnapshotAsync(ct);
            LogImported(Logger(context), user.UserId, plan.Changes.Count, source.Package.Icons.Count, source.Package.UserViews?.Count);
            return Results.Ok(new { revision = after.Revision, savedAs });
        }).DisableAntiforgery();

        var isDevelopment = admin.ServiceProvider.GetRequiredService<IWebHostEnvironment>().IsDevelopment();
        group.MapGet("/backups", (StorageTarget storage, BackupOptions options) => new
        {
            // 設定の確かめ用に、まっさらな状態へ戻すボタンを出す
            CanResetAll = isDevelopment,
            options.Enabled,
            options.Generations,
            Provider = storage.Provider == StorageProvider.Sqlite ? "sqlite" : "sqlServer",
            Items = SqliteBackup.List(storage.DataDirectory),
        });

        // 誤って押すと全設定が消えるため、本番では API そのものを置かない
        if (isDevelopment)
        {
            group.MapPost("/reset", async (
                HttpContext context, ICurrentUser user, Func<AppDbContext> open, IUserAccessService access, CancellationToken ct) =>
            {
                await AppDataReset.ResetAsync(open, ct);
                access.Clear();
                LogReset(Logger(context), user.UserId);
                return Results.NoContent();
            });
        }
    }

    private static async Task<SettingsPackage> CreatePackageAsync(
        ConfigSnapshot snapshot, Func<AppDbContext> open, UserViewStore views, bool includeUserViews, string userId,
        DateTimeOffset now, CancellationToken ct)
    {
        await using var db = open();
        var icons = await db.IconAssets.AsNoTracking().OrderBy(x => x.Name)
            .Select(x => new PackagedIcon(x.Id, x.Name, x.ContentType, x.Data)).ToListAsync(ct);
        IReadOnlyList<PackagedUserView>? userViews = includeUserViews
            ? [.. (await views.ListAllAsync(ct)).Select(x => new PackagedUserView(x.UserId, x.ScreenId, x.Kind.ToString(), x.Name, x.Json))]
            : null;
        return SettingsPackageJson.Create(snapshot, icons, userViews, userId, now);
    }

    /// <summary>
    /// 今の設定を、バックアップの場所に before-import_{日時}.json として書き出す。このファイルを取り込めば元に戻せる。
    /// 日ごとのバックアップはフォルダーなので、世代には数えない。
    /// </summary>
    private static async Task<string> SaveCurrentAsync(
        ConfigSnapshot current, Func<AppDbContext> open, UserViewStore views, StorageTarget storage, string userId,
        DateTimeOffset now, CancellationToken ct)
    {
        var package = await CreatePackageAsync(current, open, views, includeUserViews: true, userId, now, ct);
        var directory = Path.Combine(storage.DataDirectory, SqliteBackup.DirectoryName);
        Directory.CreateDirectory(directory);
        var local = TimeZoneInfo.ConvertTime(now, current.GetTimeZone());
        var stem = "before-import_" + local.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        // 同じ秒に 2 回反映しても、先の控え（元に戻すためのファイル）を上書きしない
        for (var i = 1; ; i++)
        {
            var name = i == 1 ? stem + ".json" : $"{stem}_{i}.json";
            FileStream file;
            try
            {
                file = new FileStream(Path.Combine(directory, name), FileMode.CreateNew, FileAccess.Write);
            }
            catch (IOException) when (File.Exists(Path.Combine(directory, name)) && i < 100)
            {
                continue;
            }

            await using (file)
            {
                SettingsPackageJson.Write(package, file);
            }

            return name;
        }
    }

    private static IResult ChangedProblem()
        => ApiProblems.Create(
            StatusCodes.Status409Conflict, ApiProblems.SettingsChanged,
            "確認の後にほかの管理者が設定を変えました。もう一度ファイルを選んで確認してください。");

    /// <summary>フォームのファイルを、選んだ形式の変換部品で読み、内容を確かめる。</summary>
    private static async Task<(ImportSource? Source, IResult? Problem)> ReadAsync(
        HttpRequest request, IEnumerable<ISettingsImporter> importers, CancellationToken ct)
    {
        if (!request.HasFormContentType)
        {
            return (null, FormatProblem("ファイルを選んでください。"));
        }

        var form = await request.ReadFormAsync(ct);
        if (form.Files["file"] is not { } file)
        {
            return (null, FormatProblem("ファイルを選んでください。"));
        }

        if (file.Length > MaxFileBytes)
        {
            return (null, ApiProblems.Create(
                StatusCodes.Status413PayloadTooLarge, ApiProblems.ImportTooLarge,
                $"ファイルが大きすぎます。{MaxFileBytes / 1024 / 1024}MB までのファイルを選んでください。"));
        }

        var format = form["format"].ToString();
        if (importers.FirstOrDefault(x => x.Format == format) is not { } importer)
        {
            return (null, FormatProblem("取り込む形式を選んでください。"));
        }

        try
        {
            await using var stream = file.OpenReadStream();
            var source = await importer.ReadAsync(stream, ct);
            Check(source.Package);
            return (source, null);
        }
        catch (ImportFormatException ex)
        {
            return (null, FormatProblem(ex.Message));
        }
    }

    private static IResult FormatProblem(string message)
        => ApiProblems.Create(StatusCodes.Status400BadRequest, ApiProblems.ImportFormat, message);

    /// <summary>設定のほかに含まれるもの（アイコン、利用者の条件）を、反映の前に確かめる。</summary>
    private static void Check(SettingsPackage package)
    {
        foreach (var icon in package.Icons)
        {
            // ファイルに書かれた種類は当てにせず、中身で確かめる
            if (icon.Data.Length > IconsApi.MaxBytes || IconsApi.DetectType(icon.Data) is not { } type
                || !IconTypes.Contains(type) || icon.Name.Length is 0 or > 100)
            {
                throw new ImportFormatException($"アイコン「{icon.Name}」は取り込めません。PNG か SVG で、{IconsApi.MaxBytes / 1024}KB 以下の画像にしてください。");
            }
        }

        // SQL Server の保存先は大文字と小文字を区別しないため、どの項目も区別せずに重なりを確かめる
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var view in package.UserViews ?? [])
        {
            if (!Enum.TryParse<UserViewKind>(view.Kind, out var kind) || !Enum.IsDefined(kind) || !char.IsAsciiLetter(view.Kind.FirstOrDefault()))
            {
                throw new ImportFormatException($"分からない表示設定の種類があります：{view.Kind}");
            }

            // 保存先の列の長さ（AppDbContext の HasMaxLength）に合わせる
            if (view.UserId.Length is 0 or > 256 || view.ScreenId.Length is 0 or > 100 || view.Name.Length > 100)
            {
                throw new ImportFormatException($"利用者が保存した条件の名前か ID が長すぎます：{view.UserId}");
            }

            try
            {
                using var _ = JsonDocument.Parse(view.Json);
            }
            catch (JsonException)
            {
                throw new ImportFormatException($"利用者が保存した条件「{view.Name}」（{view.UserId}）の内容が読めません。");
            }

            if (!seen.Add($"{view.UserId}\u0000{view.ScreenId}\u0000{kind}\u0000{view.Name}"))
            {
                throw new ImportFormatException($"利用者が保存した条件が重なっています：{view.UserId} の「{view.Name}」");
            }
        }
    }

    private static UserViewRecord ToRecord(PackagedUserView x)
        => new(x.UserId, x.ScreenId, Enum.Parse<UserViewKind>(x.Kind), x.Name, x.Json);

    /// <summary>ID ごとに足すか置き換える。ファイルにないアイコンは消さない。</summary>
    private static async Task SaveIconsAsync(Func<AppDbContext> open, IReadOnlyList<PackagedIcon> icons, CancellationToken ct)
    {
        if (icons.Count == 0)
        {
            return;
        }

        await using var db = open();
        var ids = icons.Select(x => x.Id).ToList();
        var existing = await db.IconAssets.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        foreach (var icon in icons)
        {
            var type = IconsApi.DetectType(icon.Data)!;
            if (existing.TryGetValue(icon.Id, out var entity))
            {
                entity.Name = icon.Name;
                entity.ContentType = type;
                entity.Data = icon.Data;
            }
            else
            {
                db.IconAssets.Add(new IconAssetEntity { Id = icon.Id, Name = icon.Name, ContentType = type, Data = icon.Data });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private static ILogger Logger(HttpContext context)
        => context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(TransferApi));

    [LoggerMessage(LogLevel.Information, "設定の書き出し {UserId} 設定{Settings}件 アイコン{Icons}件 利用者の条件{UserViews}件")]
    private static partial void LogExported(ILogger logger, string userId, int settings, int icons, int? userViews);

    [LoggerMessage(LogLevel.Warning, "設定の取り込み {UserId} 変更{Changes}件 アイコン{Icons}件 利用者の条件{UserViews}件")]
    private static partial void LogImported(ILogger logger, string userId, int changes, int icons, int? userViews);

    [LoggerMessage(LogLevel.Warning, "すべての設定を消しました {UserId}")]
    private static partial void LogReset(ILogger logger, string userId);
}
