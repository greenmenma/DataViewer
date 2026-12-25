using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Screens;
using DataViewer.Core.Settings;
using DataViewer.Server.Access;

namespace DataViewer.Server.Api.Admin;

public sealed record EvaluateInput(string? UserId);

/// <param name="Rules">利用（システムに入れるか）。</param>
/// <param name="Entries">フォルダーと検索画面に引き継ぐ権限。</param>
/// <param name="Admins">設定画面の利用。</param>
/// <param name="Versions">3 つの設定それぞれの、画面を開いたときの版番号。</param>
public sealed record OverallPermissions(
    IReadOnlyList<AccessRule> Rules, IReadOnlyList<PermissionEntry> Entries, IReadOnlyList<PermissionEntry> Admins,
    OverallVersions Versions)
{
    public IReadOnlyList<AccessRule> Rules { get; } = Rules.WithoutNulls();

    public IReadOnlyList<PermissionEntry> Entries { get; } = Entries.WithoutNulls();

    public IReadOnlyList<PermissionEntry> Admins { get; } = Admins.WithoutNulls();
}

public sealed record OverallVersions(int Rules, int Entries, int Admins);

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

        admin.MapGet("/permissions/overall", async (IConfigStore store, CancellationToken ct) => OverallOf(await store.GetSnapshotAsync(ct)));

        admin.MapPut("/permissions/overall", async (
            VersionedInput<OverallPermissions> body, IConfigStore store, ConfigWriter writer, CancellationToken ct,
            bool confirmed = false) =>
        {
            var (value, now) = (body.Value, OverallOf(await store.GetSnapshotAsync(ct)).Value!);
            var versions = value.Versions ?? new(0, 0, 0);
            if (versions != now.Versions)
            {
                throw new SettingsConflictException("permissions/overall");
            }

            IReadOnlyList<PermissionEntry> Normalize(IReadOnlyList<PermissionEntry> entries)
                => [.. entries.Select(x => x with { Subject = writer.Normalize(x.Subject) })];
            var (rules, entries, admins) = (
                value.Rules.Select(x => x with { Subject = writer.Normalize(x.Subject) }).ToList(), Normalize(value.Entries), Normalize(value.Admins));
            // 変えたものだけを、履歴に残す
            var changes = new List<ConfigChange>();
            if (!rules.SequenceEqual(now.Rules))
            {
                changes.Add(new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig(rules), versions.Rules));
            }

            if (!entries.SequenceEqual(now.Entries))
            {
                changes.Add(new SaveConfig(ConfigType.Permissions, Resource.Overall.Key, new PermissionsConfig(entries, true), versions.Entries));
            }

            if (!admins.SequenceEqual(now.Admins))
            {
                changes.Add(new SaveConfig(ConfigType.Permissions, Administration.Key, new PermissionsConfig(admins, true), versions.Admins));
            }

            return OverallOf(changes.Count == 0
                ? await store.GetSnapshotAsync(ct)
                : await writer.ApplyAsync(changes, confirmed, ct));
        });

        // 設定がある対象の一覧。画面で印を付けるために使う
        admin.MapGet("/permissions", async (IConfigStore store, CancellationToken ct) =>
            (await store.GetSnapshotAsync(ct)).All<PermissionsConfig>(ConfigType.Permissions)
                .Where(x => x.Value.Value.Entries.Count > 0 || x.Value.Value.Inherits == false).Select(x => x.Key));

        admin.MapGet("/permissions/{resource}", async (string resource, IConfigStore store, CancellationToken ct) =>
        {
            if (Resource.Parse(resource) is not { } target)
            {
                return ApiProblems.NotFound();
            }

            var snapshot = await store.GetSnapshotAsync(ct);
            var stored = snapshot.Find<PermissionsConfig>(ConfigType.Permissions, resource);
            var chain = PermissionChain.For(snapshot);
            // 以前の版で、検索画面を開くボタンだけに付けた権限
            var button = target.Type == ResourceType.Screen && chain.PlaceOf(target.Id) is { } place
                ? new Resource(ResourceType.Menu, place.Id).Key : null;
            return Results.Ok(new
            {
                Value = new PermissionsConfig(stored?.Value.Entries ?? [], stored?.Value.Inherits ?? true),
                Version = stored?.Version ?? 0,
                Button = button is not null && snapshot.Find<PermissionsConfig>(ConfigType.Permissions, button) is not null ? button : null,
                Inherited = chain.Above(target)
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
                [.. body.Value.Entries.Select(x => x with { Subject = writer.Normalize(x.Subject) })],
                body.Value.Inherits ?? true);
            var after = await writer.ApplyAsync(
                [new SaveConfig(ConfigType.Permissions, resource, value, body.Version)], confirmed, ct);
            return new { version = after.Find<PermissionsConfig>(ConfigType.Permissions, resource)!.Version };
        });

        admin.MapDelete("/permissions/{resource}", async (
            string resource, IConfigStore store, ConfigWriter writer, CancellationToken ct, bool confirmed = false) =>
        {
            if ((await store.GetSnapshotAsync(ct)).Find<PermissionsConfig>(ConfigType.Permissions, resource) is not { } stored)
            {
                return ApiProblems.NotFound();
            }

            await writer.ApplyAsync([new DeleteConfig(ConfigType.Permissions, resource, stored.Version)], confirmed, ct);
            return Results.NoContent();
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
            var tree = PermissionChain.For(snapshot).Tree;
            var places = tree.Places();
            return new
            {
                access.Profile.UserId,
                access.Profile.DisplayName,
                access.Profile.Department,
                access.Profile.IsComplete,
                access.Profile.DirectoryNote,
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
                    View = ViewOf(access, x),
                    Rights = x.Value.LinkType == MenuLinkType.Screen ? RightsOf(access, x.Value.Target) : null,
                }).Concat(snapshot.All<ScreenConfig>(ConfigType.Screen).Where(x => !places.ContainsKey(x.Key)).Select(x => new
                {
                    Id = x.Key,
                    Name = $"{x.Value.Value.Name}（メニューにない検索画面）",
                    Depth = 0,
                    View = access.Can(new Resource(ResourceType.Screen, x.Key), Right.View),
                    Rights = RightsOf(access, x.Key),
                })),
            };
        });

        admin.MapPost("/permissions/cache/clear", (IUserAccessService service) =>
        {
            service.Clear();
            return Results.NoContent();
        });
    }

    private static Resource Administration { get; } = new(ResourceType.Admin, Resource.All);

    /// <summary>メニューに出るかと、その理由。</summary>
    private static Decision ViewOf(UserAccess access, MenuNode menu)
    {
        var button = access.Can(new Resource(ResourceType.Menu, menu.Id), Right.View);
        var target = menu.Value.LinkType == MenuLinkType.Screen
            ? access.Can(new Resource(ResourceType.Screen, menu.Value.Target), Right.View)
            : button;
        return access.CanSee(menu) == target.IsAllowed ? target
            : target.IsAllowed ? button
            : new(true, "下に見られるものがあるため");
    }

    private static IReadOnlyList<Right>? RightsOf(UserAccess access, string screenId)
        => [.. Enum.GetValues<Right>().Where(x => access.Can(new Resource(ResourceType.Screen, screenId), x).IsAllowed)];

    private static VersionedValue<OverallPermissions> OverallOf(ConfigSnapshot snapshot)
    {
        var rules = snapshot.Find<AccessRulesConfig>(ConfigType.AccessRules, AccessRulesConfig.Id);
        var entries = snapshot.Find<PermissionsConfig>(ConfigType.Permissions, Resource.Overall.Key);
        var admins = snapshot.Find<PermissionsConfig>(ConfigType.Permissions, Administration.Key);
        var versions = new OverallVersions(rules?.Version ?? 0, entries?.Version ?? 0, admins?.Version ?? 0);
        // 画面が新旧を見分けられるよう、どれかを保存すると増える番号にする
        return new(new(rules?.Value.Rules ?? [], entries?.Value.Entries ?? [], admins?.Value.Entries ?? [], versions),
            versions.Rules + versions.Entries + versions.Admins);
    }
}
