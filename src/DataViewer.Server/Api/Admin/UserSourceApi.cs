using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;
using DataViewer.Core.Settings;

namespace DataViewer.Server.Api.Admin;

public sealed record UserSourcePreviewInput(UserSourceConfig Config, string? UserId);

public static class UserSourceApi
{
    public static void Map(IEndpointRouteBuilder admin)
    {
        var group = admin.MapGroup("/user-source");

        group.MapGet("/", async (IConfigStore store, CancellationToken ct) =>
        {
            var stored = (await store.GetSnapshotAsync(ct)).Find<UserSourceConfig>(ConfigType.UserSource, UserSourceConfig.Id);
            return new VersionedValue<UserSourceConfig>(stored?.Value ?? UserSourceConfig.Empty, stored?.Version ?? 0);
        });

        group.MapPut("/", async (
            VersionedInput<UserSourceConfig> body, IConfigStore store, ConfigWriter writer, CancellationToken ct, bool confirmed = false) =>
        {
            Check(body.Value, await store.GetSnapshotAsync(ct));
            var after = await writer.ApplyAsync(
                [new SaveConfig(ConfigType.UserSource, UserSourceConfig.Id, body.Value, body.Version)], confirmed, ct);
            return new { version = after.Find<UserSourceConfig>(ConfigType.UserSource, UserSourceConfig.Id)!.Version };
        });

        group.MapPost("/preview", async (
            UserSourcePreviewInput body, IConfigStore store, ConfigWriter writer, IExternalDatabase database, TimeProvider time,
            CancellationToken ct) =>
        {
            var snapshot = await store.GetSnapshotAsync(ct);
            Check(body.Config, snapshot);
            var userId = writer.NormalizeUserId(body.UserId);
            if (userId.Length == 0)
            {
                throw new ConfigValidationException([new("userId", "確認するユーザー ID を入力してください。")]);
            }

            var sources = await new UserProfileLoader(database, snapshot.GetToday(time)).LoadSourcesAsync(userId, body.Config, ct);
            var profile = UserProfileLoader.Combine(userId, sources);
            return new
            {
                profile.UserId,
                profile.DisplayName,
                profile.Department,
                Attributes = profile.Attributes.Select(x => new { Name = x.Key, x.Value }),
                Sources = sources.Select(x => new { x.Columns, x.IsFound, x.Error }),
            };
        });
    }

    private static void Check(UserSourceConfig config, ConfigSnapshot snapshot)
    {
        var errors = UserSourceValidator.ValidateInput(config, snapshot).ToList();
        if (errors.Count > 0)
        {
            throw new ConfigValidationException(errors);
        }
    }
}
