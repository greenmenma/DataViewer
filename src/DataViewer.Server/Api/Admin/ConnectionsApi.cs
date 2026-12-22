using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;
using DataViewer.Infrastructure.External;
using DataViewer.Server.Authentication;

namespace DataViewer.Server.Api.Admin;

/// <param name="Password">null なら、今の値を残す。</param>
public sealed record AccountInput(string? UserName, string? Password);

public sealed record ConnectionInput(
    string? Name,
    DatabaseProvider Provider,
    string? Host,
    int? Port,
    string? Database,
    bool IntegratedSecurity,
    bool TrustServerCertificate,
    AccountInput? Read,
    AccountInput? Write);

public sealed record AccountOutput(string UserName, bool HasPassword);

public sealed record ConnectionOutput(
    string Name,
    DatabaseProvider Provider,
    string Host,
    int? Port,
    string Database,
    bool IntegratedSecurity,
    bool TrustServerCertificate,
    AccountOutput? Read,
    AccountOutput? Write)
{
    public static ConnectionOutput From(ConnectionConfig x)
        => new(x.Name, x.Provider, x.Host, x.Port, x.Database, x.IntegratedSecurity, x.TrustServerCertificate,
            From(x.Read), From(x.Write));

    private static AccountOutput? From(ConnectionAccount? x)
        => x is null ? null : new(x.UserName, x.ProtectedPassword is not null);
}

public sealed record ConnectionTestInput(string? Id, ConnectionInput Value);

public static class ConnectionsApi
{
    public static void Map(IEndpointRouteBuilder admin)
    {
        var group = admin.MapGroup("/connections");

        group.MapGet("/", async (IConfigStore store, CancellationToken ct) =>
            (await store.GetSnapshotAsync(ct)).All<ConnectionConfig>(ConfigType.Connection)
                .OrderBy(x => x.Value.Value.Name, StringComparer.CurrentCulture)
                .Select(x => new VersionedItem<ConnectionOutput>(x.Key, ConnectionOutput.From(x.Value.Value), x.Value.Version)));

        group.MapGet("/{id}", async (string id, IConfigStore store, CancellationToken ct) =>
            (await store.GetSnapshotAsync(ct)).Find<ConnectionConfig>(ConfigType.Connection, id) is { } x
                ? Results.Ok(new VersionedItem<ConnectionOutput>(id, ConnectionOutput.From(x.Value), x.Version))
                : ApiProblems.NotFound());

        group.MapGet("/{id}/tables", async (
            string id, string? search, IConfigStore store, IExternalDatabase database, CancellationToken ct) =>
        {
            if ((await store.GetSnapshotAsync(ct)).Find<ConnectionConfig>(ConfigType.Connection, id) is not { } x)
            {
                return ApiProblems.NotFound();
            }

            try
            {
                return Results.Ok(await TableCatalog.FindAsync(database, id, x.Value.Provider, search, ct));
            }
            catch (ExternalDatabaseException ex)
            {
                return ApiProblems.Create(StatusCodes.Status502BadGateway, ApiProblems.ExternalUnavailable, ex.Message);
            }
        });

        // 新しい接続は、まだどこからも使われていないため、締め出しの検査は不要
        group.MapPost("/", (NewItem<ConnectionInput> body, IConfigStore store, ConnectionSecrets secrets,
            ConfigWriter writer, CancellationToken ct)
            => SaveAsync(NewId(), body.Value, 0, store, secrets, writer, confirmed: true, ct));

        group.MapPut("/{id}", (string id, VersionedInput<ConnectionInput> body, IConfigStore store,
            ConnectionSecrets secrets, ConfigWriter writer, CancellationToken ct, bool confirmed = false)
            => SaveAsync(id, body.Value, body.Version, store, secrets, writer, confirmed, ct));

        group.MapDelete("/{id}", async (string id, int version, IConfigStore store, ICurrentUser user, CancellationToken ct) =>
        {
            var users = ConfigUsage.OfConnection(await store.GetSnapshotAsync(ct), id);
            if (users.Count > 0)
            {
                return ApiProblems.InUse(users);
            }

            await store.ApplyAsync([new DeleteConfig(ConfigType.Connection, id, version)], user.UserId, ct);
            return Results.NoContent();
        });

        group.MapPost("/test", async (ConnectionTestInput body, IConfigStore store, ConnectionSecrets secrets,
            IExternalDatabase database, CancellationToken ct) =>
        {
            var current = body.Id is null
                ? null
                : (await store.GetSnapshotAsync(ct)).Find<ConnectionConfig>(ConfigType.Connection, body.Id)?.Value;
            var config = ToConfig(body.Value, current, secrets);
            try
            {
                await database.TestAsync(config, ct);
                return Results.Ok(new { ok = true, message = "接続できました。" });
            }
            catch (ExternalDatabaseException ex)
            {
                return Results.Ok(new { ok = false, message = ex.Message });
            }
        });
    }

    private static string NewId() => Guid.CreateVersion7().ToString();

    private static async Task<IResult> SaveAsync(
        string id, ConnectionInput input, int version, IConfigStore store, ConnectionSecrets secrets,
        ConfigWriter writer, bool confirmed, CancellationToken ct)
    {
        var current = (await store.GetSnapshotAsync(ct)).Find<ConnectionConfig>(ConfigType.Connection, id)?.Value;
        var after = await writer.ApplyAsync(
            [new SaveConfig(ConfigType.Connection, id, ToConfig(input, current, secrets), version)], confirmed, ct);
        var saved = after.Find<ConnectionConfig>(ConfigType.Connection, id)!;
        return Results.Ok(new VersionedItem<ConnectionOutput>(id, ConnectionOutput.From(saved.Value), saved.Version));
    }

    /// <exception cref="ConfigValidationException">入力に誤りがある。</exception>
    private static ConnectionConfig ToConfig(ConnectionInput input, ConnectionConfig? current, ConnectionSecrets secrets)
    {
        var config = new ConnectionConfig(
            input.Name?.Trim() ?? "",
            input.Provider,
            input.Host?.Trim() ?? "",
            input.Port,
            input.Database?.Trim() ?? "",
            input.IntegratedSecurity,
            input.TrustServerCertificate,
            input.IntegratedSecurity ? null : new(input.Read?.UserName?.Trim() ?? "", null),
            input.IntegratedSecurity || input.Write is null ? null : new(input.Write.UserName?.Trim() ?? "", null));
        var errors = ConnectionValidator.ValidateInput(config).ToList();
        config = config with
        {
            Read = WithPassword(config, config.Read, input.Read, current, current?.Read, "read", secrets, errors),
            Write = WithPassword(config, config.Write, input.Write, current, current?.Write, "write", secrets, errors),
        };
        return errors.Count == 0 ? config : throw new ConfigValidationException(errors);
    }

    private static ConnectionAccount? WithPassword(
        ConnectionConfig config, ConnectionAccount? account, AccountInput? input,
        ConnectionConfig? current, ConnectionAccount? currentAccount,
        string field, ConnectionSecrets secrets, List<ConfigError> errors)
    {
        if (account is null)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(input?.Password))
        {
            return account with { ProtectedPassword = secrets.Protect(input.Password) };
        }

        // 接続先だけを書き換えて、保存済みのパスワードを別のサーバーへ送らせることを防ぐ
        if (currentAccount?.ProtectedPassword is { } saved)
        {
            if (config.HasSameTarget(current!) && account.UserName == currentAccount.UserName)
            {
                return account with { ProtectedPassword = saved };
            }

            errors.Add(new($"{field}.password", "接続先かユーザー名を変えたため、パスワードを入力し直してください。"));
            return account;
        }

        errors.Add(new($"{field}.password", "パスワードを入力してください。"));
        return account;
    }
}
