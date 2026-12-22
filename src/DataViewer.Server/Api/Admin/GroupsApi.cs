using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;
using DataViewer.Core.Settings;

namespace DataViewer.Server.Api.Admin;

/// <param name="Id">保存済みのグループなら、その ID。</param>
/// <param name="UserId">指定すると、この人が所属するかも返す。</param>
public sealed record GroupPreviewInput(string? Id, GroupConfig Value, string? UserId);

public static class GroupsApi
{
    private const int MaxMembers = 200;

    public static void Map(IEndpointRouteBuilder admin)
    {
        var group = admin.MapGroup("/groups");

        group.MapGet("/", async (IConfigStore store, CancellationToken ct) =>
            (await store.GetSnapshotAsync(ct)).All<GroupConfig>(ConfigType.Group)
                .OrderBy(x => x.Value.Value.Name, StringComparer.CurrentCulture)
                .Select(x => new VersionedItem<GroupConfig>(x.Key, x.Value.Value, x.Value.Version)));

        group.MapGet("/{id}", async (string id, IConfigStore store, CancellationToken ct) =>
            (await store.GetSnapshotAsync(ct)).Find<GroupConfig>(ConfigType.Group, id) is { } x
                ? Results.Ok(new VersionedItem<GroupConfig>(id, x.Value, x.Version))
                : ApiProblems.NotFound());

        group.MapPost("/", (NewItem<GroupConfig> body, IConfigStore store, ConfigWriter writer, CancellationToken ct)
            => SaveAsync(Guid.CreateVersion7().ToString(), body.Value, 0, true, store, writer, ct));

        group.MapPut("/{id}", (string id, VersionedInput<GroupConfig> body, IConfigStore store, ConfigWriter writer,
            CancellationToken ct, bool confirmed = false)
            => SaveAsync(id, body.Value, body.Version, confirmed, store, writer, ct));

        group.MapDelete("/{id}", async (string id, int version, IConfigStore store, ConfigWriter writer, CancellationToken ct) =>
        {
            var users = ConfigUsage.OfGroup(await store.GetSnapshotAsync(ct), id);
            if (users.Count > 0)
            {
                return ApiProblems.InUse(users);
            }

            // どこにも使われていないグループなので、消しても誰の権限も変わらない
            await writer.ApplyAsync([new DeleteConfig(ConfigType.Group, id, version)], confirmed: true, ct);
            return Results.NoContent();
        });

        group.MapPost("/members/preview", PreviewAsync);
    }

    private static async Task<IResult> SaveAsync(
        string id, GroupConfig value, int version, bool confirmed, IConfigStore store, ConfigWriter writer, CancellationToken ct)
    {
        value = Normalize(value, writer);
        Check(value, await store.GetSnapshotAsync(ct));
        var after = await writer.ApplyAsync([new SaveConfig(ConfigType.Group, id, value, version)], confirmed, ct);
        var saved = after.Find<GroupConfig>(ConfigType.Group, id)!;
        return Results.Ok(new VersionedItem<GroupConfig>(id, saved.Value, saved.Version));
    }

    private static GroupConfig Normalize(GroupConfig value, ConfigWriter writer)
        => new(value.Name, value.Description, [.. value.Rules.Select(x => x is UserListRule users
            ? new UserListRule([.. users.UserIds.Select(writer.NormalizeUserId).Distinct(StringComparer.OrdinalIgnoreCase)])
            : x)]);

    private static void Check(GroupConfig value, ConfigSnapshot snapshot)
    {
        var source = snapshot.Find<UserSourceConfig>(ConfigType.UserSource, UserSourceConfig.Id)?.Value ?? UserSourceConfig.Empty;
        var errors = GroupValidator.ValidateInput(value, UserAttributes.NamesOf(source), snapshot).ToList();
        if (errors.Count > 0)
        {
            throw new ConfigValidationException(errors);
        }
    }

    /// <summary>保存する前の内容で、所属者を確かめる。</summary>
    private static async Task<IResult> PreviewAsync(
        GroupPreviewInput body, IConfigStore store, ConfigWriter writer, IExternalDatabase database, TimeProvider time,
        CancellationToken ct)
    {
        const string temporaryId = "(preview)";
        var snapshot = await store.GetSnapshotAsync(ct);
        var today = snapshot.GetToday(time);
        var value = Normalize(body.Value, writer);
        Check(value, snapshot);

        var id = body.Id ?? temporaryId;
        var groups = snapshot.All<GroupConfig>(ConfigType.Group).ToDictionary(x => x.Key, x => x.Value.Value);
        groups[id] = value;

        var members = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var notes = new List<string>();
        var visited = new HashSet<string>();
        var userId = writer.NormalizeUserId(body.UserId);
        await CollectAsync(id);

        object? user = null;
        if (userId.Length > 0)
        {
            var source = snapshot.Find<UserSourceConfig>(ConfigType.UserSource, UserSourceConfig.Id)?.Value ?? UserSourceConfig.Empty;
            var profile = await new UserProfileLoader(database, today).LoadAsync(userId, source, ct);
            var membership = (await new GroupResolver(database, today).ResolveAsync(profile, groups, ct)).Single(x => x.GroupId == id);
            user = new { userId, membership.State, membership.Reason };
        }

        return Results.Ok(new
        {
            Members = members.Take(MaxMembers),
            HasMore = members.Count > MaxMembers,
            Notes = notes.Distinct(),
            User = user,
        });

        async Task CollectAsync(string groupId)
        {
            if (!visited.Add(groupId) || !groups.TryGetValue(groupId, out var group))
            {
                return;
            }

            foreach (var rule in group.Rules)
            {
                switch (rule)
                {
                    case UserListRule users:
                        members.UnionWith(users.UserIds);
                        break;
                    case NestedGroupRule nested:
                        foreach (var child in nested.GroupIds)
                        {
                            await CollectAsync(child);
                        }

                        break;
                    case SqlListRule list:
                        try
                        {
                            var result = await database.QueryAsync(
                                list.ConnectionId, list.Sql, SampleParameters(), MaxMembers + 1, ct);
                            members.UnionWith(result.Rows.Select(x => UserProfileLoader.ToText(x[0])).OfType<string>()
                                .Where(x => x.Length > 0));
                        }
                        catch (Exception ex) when (ex is ExternalDatabaseException or SqlTemplateException)
                        {
                            notes.Add($"SQL（一覧）を実行できません。{ex.Message}");
                        }

                        break;
                    case SqlPerUserRule:
                        notes.Add("「SQL（1 人ずつ）」の所属者は一覧にできません。ユーザー ID を指定して確認してください。");
                        break;
                    case AttributeRule:
                        notes.Add("「属性の条件」の所属者は一覧にできません。ユーザー ID を指定して確認してください。");
                        break;
                }
            }
        }

        Dictionary<string, object?> SampleParameters() => new(StringComparer.OrdinalIgnoreCase)
        {
            [UserAttributes.UserId] = userId,
            [UserAttributes.DisplayName] = "",
            [UserAttributes.Department] = "",
            [UserAttributes.Today] = today.ToDateTime(TimeOnly.MinValue),
        };
    }
}
