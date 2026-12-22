using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Server.Access;

namespace DataViewer.Server.Api.Admin;

public sealed record EvaluateInput(string? UserId);

/// <summary>利用許可、メニューと検索画面の権限、判定の確認。</summary>
public static class PermissionsApi
{
    public static void Map(IEndpointRouteBuilder admin)
    {
        admin.MapGet("/access-rules", async (IConfigStore store, CancellationToken ct) =>
        {
            var stored = (await store.GetSnapshotAsync(ct)).Find<AccessRulesConfig>(ConfigType.AccessRules, AccessRulesConfig.Id);
            return new VersionedValue<AccessRulesConfig>(stored?.Value ?? AccessRulesConfig.Empty, stored?.Version ?? 0);
        });

        admin.MapPut("/access-rules", async (
            VersionedInput<AccessRulesConfig> body, ConfigWriter writer, CancellationToken ct, bool confirmed = false) =>
        {
            var value = new AccessRulesConfig([.. body.Value.Rules.Select(x => x with { Subject = writer.Normalize(x.Subject) })]);
            var after = await writer.ApplyAsync(
                [new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, value, body.Version)], confirmed, ct);
            return new { version = after.Find<AccessRulesConfig>(ConfigType.AccessRules, AccessRulesConfig.Id)!.Version };
        });

        // 設定がある対象の一覧。画面で印を付けるために使う
        admin.MapGet("/permissions", async (IConfigStore store, CancellationToken ct) =>
            (await store.GetSnapshotAsync(ct)).All<PermissionsConfig>(ConfigType.Permissions)
                .Where(x => x.Value.Value.Entries.Count > 0).Select(x => x.Key));

        admin.MapGet("/permissions/{resource}", async (string resource, IConfigStore store, CancellationToken ct) =>
        {
            if (Resource.Parse(resource) is not { } target)
            {
                return ApiProblems.NotFound();
            }

            var snapshot = await store.GetSnapshotAsync(ct);
            var stored = snapshot.Find<PermissionsConfig>(ConfigType.Permissions, resource);
            return Results.Ok(new
            {
                Value = stored?.Value ?? PermissionsConfig.Empty,
                Version = stored?.Version ?? 0,
                Inherited = Parents(snapshot, target)
                    .Select(x => new
                    {
                        x.Key,
                        Label = ConfigUsage.LabelOf(snapshot, x),
                        Entries = snapshot.Find<PermissionsConfig>(ConfigType.Permissions, x.Key)?.Value.Entries ?? [],
                    })
                    .Where(x => x.Entries.Count > 0),
            });
        });

        admin.MapPut("/permissions/{resource}", async (
            string resource, VersionedInput<PermissionsConfig> body, ConfigWriter writer, CancellationToken ct,
            bool confirmed = false) =>
        {
            var value = new PermissionsConfig(
                [.. body.Value.Entries.Select(x => x with { Subject = writer.Normalize(x.Subject) })]);
            var after = await writer.ApplyAsync(
                [new SaveConfig(ConfigType.Permissions, resource, value, body.Version)], confirmed, ct);
            return new { version = after.Find<PermissionsConfig>(ConfigType.Permissions, resource)!.Version };
        });

        admin.MapPost("/permissions/evaluate", async (
            EvaluateInput body, IConfigStore store, IUserAccessService service, ConfigWriter writer, CancellationToken ct) =>
        {
            var userId = writer.NormalizeUserId(body.UserId);
            if (userId.Length == 0)
            {
                throw new ConfigValidationException([new("userId", "確認するユーザー ID を入力してください。")]);
            }

            var snapshot = await store.GetSnapshotAsync(ct);
            var access = await service.EvaluateFreshAsync(userId, snapshot, ct);
            var tree = new MenuTree(snapshot);
            var allScreens = new Resource(ResourceType.Screen, Resource.All);
            return new
            {
                access.Profile.UserId,
                access.Profile.DisplayName,
                access.Profile.Department,
                access.Profile.IsComplete,
                access.System,
                access.Administrator,
                Groups = access.Groups.Select(x => new
                {
                    Id = x.GroupId,
                    snapshot.Find<GroupConfig>(ConfigType.Group, x.GroupId)!.Value.Name,
                    x.State,
                    x.Reason,
                }),
                Menus = tree.Children(null).SelectMany(tree.Subtree).Select(x => new
                {
                    x.Id,
                    x.Value.Name,
                    Depth = tree.PathTo(x).Count - 1,
                    View = access.Can(new Resource(ResourceType.Menu, x.Id), Right.View),
                }),
                Screens = Enum.GetValues<Right>().Select(x => new { Right = x, Decision = access.Can(allScreens, x) }),
            };
        });

        admin.MapPost("/permissions/cache/clear", (IUserAccessService service) =>
        {
            service.Clear();
            return Results.NoContent();
        });
    }

    /// <summary>設定を引き継ぐ元を、近い順に返す。</summary>
    private static IEnumerable<Resource> Parents(ConfigSnapshot snapshot, Resource target)
    {
        if (target.Id == Resource.All)
        {
            yield break;
        }

        var tree = new MenuTree(snapshot);
        if (target.Type == ResourceType.Menu && tree.Find(target.Id) is { } menu)
        {
            foreach (var parent in tree.PathTo(menu).SkipLast(1).Reverse())
            {
                yield return new(ResourceType.Menu, parent.Id);
            }
        }

        yield return target with { Id = Resource.All };
    }
}
