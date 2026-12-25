using DataViewer.Core.Access;
using System.Text.RegularExpressions;
using DataViewer.Core.Configuration;
using DataViewer.Core.Identity;
using DataViewer.Core.Settings;
using DataViewer.Server.Authentication;

namespace DataViewer.Server.Api.Admin;

public sealed record UserIdConvertInput(UserIdRule? Rule, string? Sample);

public sealed record TenantCheckInput(string? TenantId);

/// <summary>
/// 認証の設定。保存した値はアプリの再起動後に有効になり、サーバーの設定ファイルの値が優先する。
/// クライアントシークレットなどの秘密の値は、画面からは保存しない。
/// </summary>
public static partial class AuthenticationSettingsApi
{
    /// <summary>Entra ID のテナントの公開情報を取る HTTP クライアントの名前。</summary>
    public const string MetadataClient = "entra-metadata";

    private const string Section = "Authentication";

    private static readonly string[] Claims = ["preferred_username", "oid"];

    /// <summary>設定ファイルの名前と、画面で使う名前。</summary>
    private static readonly (string Key, string Name)[] Overridable =
    [
        ("Mode", "mode"),
        ("UserIdRule:StripDomain", "userIdRule.stripDomain"),
        ("UserIdRule:StripUpnSuffix", "userIdRule.stripUpnSuffix"),
        ("UserIdRule:Casing", "userIdRule.casing"),
        ("EntraId:TenantId", "entraId.tenantId"),
        ("EntraId:ClientId", "entraId.clientId"),
        ("EntraId:UserIdClaim", "entraId.userIdClaim"),
    ];

    /// <param name="admin">管理者だけが使える API のまとまり。</param>
    public static void Map(IEndpointRouteBuilder admin)
    {
        var group = admin.MapGroup("/settings/authentication");

        group.MapGet("/", async (ISettingsStore store, AuthenticationSettings running, IConfiguration configuration, CancellationToken ct) =>
        {
            var stored = await store.GetAsync<AuthenticationSettings>(AuthenticationSettings.Key, ct);
            var section = configuration.GetSection(Section);
            return new
            {
                Value = stored?.Value ?? new AuthenticationSettings(AuthenticationMode.Windows, new UserIdRule(), null),
                Version = stored?.Version ?? 0,
                Running = new { running.Mode, running.UserIdRule },
                Overridden = Overridable.Where(x => section[x.Key] is { Length: > 0 }).Select(x => x.Name),
                ClientSecretConfigured = section["EntraId:ClientSecret"] is { Length: > 0 },
            };
        });

        group.MapPut("/", async (
            VersionedValue<AuthenticationSettings> body, ISettingsStore store, IConfigStore configs, ICurrentUser user,
            CancellationToken ct, bool confirmed = false) =>
        {
            var value = Normalize(body.Value);
            var errors = Validate(value).ToList();
            if (body.Version < 0)
            {
                errors.Add(new("version", "版番号が正しくありません。画面を開き直してください。"));
            }

            if (errors.Count > 0)
            {
                throw new ConfigValidationException(errors);
            }

            // 保存済みの本人の指定は今の規則で変換した ID。新しい規則で変わる ID があると、本人への拒否が効かなくなる
            var mismatched = MismatchedUserIds(await configs.GetSnapshotAsync(ct), value.UserIdRule);
            if (mismatched.Count > 0 && !confirmed)
            {
                var (from, to) = mismatched[0];
                return ApiProblems.Create(
                    StatusCodes.Status409Conflict, ApiProblems.UserIdsChanged,
                    $"本人を指定した許可・拒否のユーザー ID {mismatched.Count} 件が、新しい規則で変換したログイン後の ID と合わなくなります（{from} → {to}）。"
                    + "合わない拒否は効かなくなります。保存した後、「メニュー」（全体と、それぞれの権限）と「グループ」で ID を直してください。");
            }

            return Results.Ok(new { version = await store.SaveAsync(AuthenticationSettings.Key, value, body.Version, user.UserId, ct) });
        });

        group.MapPost("/convert", (UserIdConvertInput body) =>
        {
            try
            {
                return Results.Ok(new { userId = UserIdNormalizer.Normalize(body.Sample ?? "", body.Rule ?? new UserIdRule()) });
            }
            catch (ArgumentException)
            {
                return ApiProblems.Validation([new("sample", "このログイン名からは、ユーザー ID を取り出せません。")]);
            }
        });

        group.MapPost("/check", async (TenantCheckInput body, IHttpClientFactory factory, CancellationToken ct) =>
        {
            var tenantId = body.TenantId?.Trim() ?? "";
            if (!IsTenantId(tenantId))
            {
                return Results.Ok(new { ok = false, message = "テナント ID を、GUID かドメイン名（example.onmicrosoft.com など）で入力してください。" });
            }

            try
            {
                using var response = await factory.CreateClient(MetadataClient).GetAsync(
                    new Uri($"https://login.microsoftonline.com/{Uri.EscapeDataString(tenantId)}/v2.0/.well-known/openid-configuration"), ct);
                return response.IsSuccessStatusCode
                    ? Results.Ok(new { ok = true, message = (string?)null })
                    : Results.Ok(new { ok = false, message = (string?)"テナントが見つかりません。テナント ID を確かめてください。" });
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                return Results.Ok(new { ok = false, message = (string?)"Microsoft のサインインの場所に接続できません。サーバーからインターネットに出られるかを確かめてください。" });
            }
        });
    }

    /// <summary>保存済みの本人の指定のうち、新しい規則で変換すると別の ID になるもの。</summary>
    private static List<(string From, string To)> MismatchedUserIds(ConfigSnapshot snapshot, UserIdRule rule)
    {
        var ids = snapshot.All<AccessRulesConfig>(ConfigType.AccessRules).Values.SelectMany(x => x.Value.Rules.Select(r => r.Subject))
            .Concat(snapshot.All<PermissionsConfig>(ConfigType.Permissions).Values.SelectMany(x => x.Value.Entries.Select(e => e.Subject)))
            .Where(x => x.Type == SubjectType.User).Select(x => x.Id)
            .Concat(snapshot.All<GroupConfig>(ConfigType.Group).Values
                .SelectMany(x => x.Value.Rules.OfType<UserListRule>()).SelectMany(x => x.UserIds))
            .Distinct(StringComparer.Ordinal);
        var result = new List<(string, string)>();
        foreach (var id in ids)
        {
            string to;
            try
            {
                to = UserIdNormalizer.Normalize(id, rule);
            }
            catch (ArgumentException)
            {
                to = "（変換できない）";
            }

            if (to != id)
            {
                result.Add((id, to));
            }
        }

        return result;
    }

    /// <summary>空白を除き、Windows 認証で Entra ID の欄が空なら持たない。</summary>
    private static AuthenticationSettings Normalize(AuthenticationSettings? value)
    {
        var entraId = value?.EntraId is { } x
            ? new EntraIdSettings(x.TenantId?.Trim() ?? "", x.ClientId?.Trim() ?? "", x.UserIdClaim?.Trim() ?? "preferred_username")
            : null;
        var mode = value?.Mode ?? AuthenticationMode.Windows;
        if (mode != AuthenticationMode.EntraId && entraId is { TenantId.Length: 0, ClientId.Length: 0 })
        {
            entraId = null;
        }

        return new AuthenticationSettings(mode, value?.UserIdRule ?? new UserIdRule(), entraId);
    }

    private static IEnumerable<ConfigError> Validate(AuthenticationSettings value)
    {
        if (value.Mode == AuthenticationMode.Development || !Enum.IsDefined(value.Mode))
        {
            yield return new("mode", "開発用ログインは画面からは選べません。Windows 認証か Entra ID を選んでください。");
        }

        if (!Enum.IsDefined(value.UserIdRule.Casing))
        {
            yield return new("userIdRule.casing", "大文字・小文字の扱いを選んでください。");
        }

        if (value.Mode != AuthenticationMode.EntraId && value.EntraId is null)
        {
            yield break;
        }

        var entraId = value.EntraId ?? new EntraIdSettings("", "");
        if (!IsTenantId(entraId.TenantId))
        {
            yield return new("entraId.tenantId", "テナント ID を、GUID かドメイン名（example.onmicrosoft.com など）で入力してください。");
        }

        if (!Guid.TryParse(entraId.ClientId, out _))
        {
            yield return new("entraId.clientId", "クライアント ID を GUID で入力してください。");
        }

        if (!Claims.Contains(entraId.UserIdClaim))
        {
            yield return new("entraId.userIdClaim", "ID に使う項目を選んでください。");
        }
    }

    private static bool IsTenantId(string value)
        => Guid.TryParse(value, out _) || (value.Contains('.', StringComparison.Ordinal) && DomainPattern().IsMatch(value));

    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?)+$")]
    private static partial Regex DomainPattern();
}
