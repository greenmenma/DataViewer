using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Identity;
using DataViewer.Server.Access;
using DataViewer.Server.Authentication;

namespace DataViewer.Server.Api.Admin;

/// <summary>保存すると、保存した本人が設定画面に入れなくなる。</summary>
public sealed class SelfLockoutException(string reason)
    : Exception($"保存すると、あなたは設定画面に入れなくなります。理由：{reason}");

/// <summary>権限に関わる設定を、自分を締め出さないか確かめてから保存する。</summary>
public sealed class ConfigWriter(
    IConfigStore store,
    IUserAccessService access,
    ICurrentUser user,
    BootstrapAdministrators administrators,
    AuthenticationSettings authentication,
    IEnumerable<IConfigValidator> validators)
{
    /// <param name="confirmed">入れなくなることを、本人が確認した。</param>
    /// <param name="via">画面での保存以外の経路（「取り込み」など）。履歴の「変更した人」に添えて、見分けられるようにする。</param>
    /// <exception cref="SelfLockoutException">確認が必要。</exception>
    public async Task<ConfigSnapshot> ApplyAsync(
        IReadOnlyList<ConfigChange> changes, bool confirmed, CancellationToken ct, string? via = null)
    {
        if (!confirmed && !administrators.Contains(user.UserId))
        {
            var after = (await store.GetSnapshotAsync(ct)).With(changes);
            // 誤りのある設定では、締め出しより先に誤りを知らせる
            var errors = validators.SelectMany(x => x.Validate(after)).ToList();
            if (errors.Count > 0)
            {
                throw new ConfigValidationException(errors);
            }

            var decision = (await access.EvaluateFreshAsync(user.UserId, after, ct)).Administrator;
            if (!decision.IsAllowed)
            {
                throw new SelfLockoutException(decision.Reason);
            }
        }

        return await store.ApplyAsync(changes, via is null ? user.UserId : $"{user.UserId}（{via}）", ct);
    }

    /// <summary>入力されたユーザー ID を、ログイン時と同じ規則で変換する。</summary>
    /// <exception cref="ConfigValidationException">「DOMAIN\」のように、ユーザー ID の部分がない。</exception>
    public string NormalizeUserId(string? userId)
    {
        try
        {
            return string.IsNullOrWhiteSpace(userId) ? "" : UserIdNormalizer.Normalize(userId.Trim(), authentication.UserIdRule);
        }
        catch (ArgumentException)
        {
            throw new ConfigValidationException([new("userId", $"「{userId}」には、ユーザー ID の部分がありません。")]);
        }
    }

    /// <summary>取り込むファイルのユーザー ID を変換する。ID の部分がなければ ArgumentException。</summary>
    public string ConvertImportedUserId(string userId) => UserIdNormalizer.Normalize(userId.Trim(), authentication.UserIdRule);

    public Subject Normalize(Subject subject)
        => subject is { Type: SubjectType.User } ? subject with { Id = NormalizeUserId(subject.Id) } : subject;
}
