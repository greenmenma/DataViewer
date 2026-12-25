using System.Xml;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Settings;
using DataViewer.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace DataViewer.Server.Api;

/// <summary>メニューとシステムのアイコンに使う画像の登録と配信。</summary>
public static class IconsApi
{
    internal const int MaxBytes = 256 * 1024;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static void Map(IEndpointRouteBuilder api)
        => api.MapGet("/icons/{id:guid}", async (Guid id, HttpContext context, Func<AppDbContext> open, CancellationToken ct) =>
        {
            await using var db = open();
            if (await db.IconAssets.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) is not { } icon)
            {
                return ApiProblems.NotFound();
            }

            // SVG を直接開かれても、中のスクリプトが動かないようにする
            context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
            // 同じ ID の内容は変わらない
            context.Response.Headers.CacheControl = "private, max-age=86400";
            return Results.Bytes(icon.Data, icon.ContentType);
        });

    public static void MapAdmin(IEndpointRouteBuilder admin)
    {
        var group = admin.MapGroup("/icons");

        group.MapGet("/", async (Func<AppDbContext> open, CancellationToken ct) =>
        {
            await using var db = open();
            return await db.IconAssets.OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(ct);
        });

        group.MapPost("/", async (IFormFile file, Func<AppDbContext> open, CancellationToken ct) =>
        {
            if (file.Length > MaxBytes)
            {
                throw Invalid($"画像は {MaxBytes / 1024}KB 以下にしてください。");
            }

            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, ct);
            var data = buffer.ToArray();
            var name = Path.GetFileName(file.FileName);
            var icon = new IconAssetEntity
            {
                Id = Guid.CreateVersion7(),
                Name = name.Length > 100 ? name[..100] : name,
                ContentType = DetectType(data) ?? throw Invalid("PNG か SVG の画像を選んでください。"),
                Data = data,
            };
            await using var db = open();
            db.IconAssets.Add(icon);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { icon.Id, icon.Name });
        }).DisableAntiforgery(); // トークンは UseCsrfCheck で確かめている

        group.MapDelete("/{id:guid}", async (Guid id, Func<AppDbContext> open, IConfigStore store, ISettingsStore settings,
            CancellationToken ct) =>
        {
            var iconId = $"{BuiltinIcons.AssetPrefix}{id}";
            var users = (await store.GetSnapshotAsync(ct)).All<MenuConfig>(ConfigType.Menu).Values
                .Where(x => x.Value.IconId == iconId).Select(x => $"メニュー「{x.Value.Name}」").ToList();
            if ((await settings.GetAsync<SystemSettings>(SystemSettings.Key, ct))?.Value.IconId == iconId)
            {
                users.Add("システムのアイコン");
            }

            if (users.Count > 0)
            {
                return ApiProblems.InUse(users);
            }

            await using var db = open();
            return await db.IconAssets.Where(x => x.Id == id).ExecuteDeleteAsync(ct) > 0
                ? Results.NoContent()
                : ApiProblems.NotFound();
        });
    }

    /// <summary>メニューに指定したアイコンが使えるか。</summary>
    public static async Task<bool> ExistsAsync(string iconId, Func<AppDbContext> open, CancellationToken ct)
    {
        if (!iconId.StartsWith(BuiltinIcons.AssetPrefix, StringComparison.Ordinal))
        {
            return true;
        }

        await using var db = open();
        return Guid.TryParse(iconId.AsSpan(BuiltinIcons.AssetPrefix.Length), out var id)
            && await db.IconAssets.AnyAsync(x => x.Id == id, ct);
    }

    /// <summary>拡張子は当てにせず、中身で種類を決める。</summary>
    internal static string? DetectType(byte[] data)
    {
        if (data.AsSpan().StartsWith(PngSignature))
        {
            return "image/png";
        }

        try
        {
            using var reader = XmlReader.Create(new MemoryStream(data), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
            });
            return reader.MoveToContent() == XmlNodeType.Element
                && reader is { LocalName: "svg", NamespaceURI: "http://www.w3.org/2000/svg" }
                ? "image/svg+xml"
                : null;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static ConfigValidationException Invalid(string message) => new([new ConfigError("file", message)]);
}
