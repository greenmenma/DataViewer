using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;

namespace DataViewer.Core.Access;

/// <summary>1 人分の判定結果。所属グループと、ある時点の設定から決まる。</summary>
public sealed class UserAccess
{
    private readonly ConfigSnapshot _snapshot;
    private readonly PermissionChain _chain;
    private readonly bool _isBootstrap;
    private readonly Dictionary<string, GroupMembership> _memberships;

    /// <param name="isBootstrap">サーバーの設定ファイルで指定した管理者。</param>
    public UserAccess(
        UserProfile profile, IReadOnlyList<GroupMembership> groups, ConfigSnapshot snapshot, bool isBootstrap)
    {
        Profile = profile;
        Groups = groups;
        _snapshot = snapshot;
        _chain = PermissionChain.For(snapshot);
        _isBootstrap = isBootstrap;
        _memberships = groups.ToDictionary(x => x.GroupId);
        System = EvaluateSystem();
        Administrator = isBootstrap
            ? new(true, "サーバーの設定ファイルで管理者に指定されているため")
            : Can(new Resource(ResourceType.Admin, Resource.All), Right.View);
    }

    public UserProfile Profile { get; }

    public IReadOnlyList<GroupMembership> Groups { get; }

    /// <summary>このシステムを利用できるか。</summary>
    public Decision System { get; }

    /// <summary>設定画面を利用できるか。</summary>
    public Decision Administrator { get; }

    /// <summary>メニューや検索画面を使えるか。</summary>
    public Decision Can(Resource resource, Right right)
    {
        if (!System.IsAllowed)
        {
            return new(false, "システムを利用できないため");
        }

        if (right != Right.View && Can(resource, Right.View) is { IsAllowed: false } view)
        {
            return new(false, $"閲覧できないため（{view.Reason}）");
        }

        return Find(resource, right)?.Decision ?? new(false, "この人に当てはまる設定がないため");
    }

    /// <summary>メニューに出してよいか。下に見られるものがあるフォルダーは、たどり着けるように出す。</summary>
    public bool CanSee(MenuNode menu)
    {
        var resource = new Resource(ResourceType.Menu, menu.Id);
        var own = _snapshot.Find<PermissionsConfig>(ConfigType.Permissions, resource.Key)?.Value;
        if (menu.Value.LinkType == MenuLinkType.Screen)
        {
            // 検索画面のボタンは、画面の権限で決まる。ボタンだけの設定は、以前の版で付けたものだけにある
            return Can(new Resource(ResourceType.Screen, menu.Value.Target), Right.View).IsAllowed
                && (own is null || Can(resource, Right.View).IsAllowed);
        }

        if (!System.IsAllowed)
        {
            return false;
        }

        // 引き継がないと決めたフォルダーと、拒否したフォルダーは、下の設定に関わらず出さない。
        // 「全体」の拒否はこのフォルダーを隠すためのものではないので、下に見られるものがあれば出す
        return Find(resource, Right.View) is { } found && (found.Decision.IsAllowed || found.Level != Resource.Overall)
            ? found.Decision.IsAllowed
            : own?.Inherits != false && _chain.Tree.Children(menu.Id).Any(CanSee);
    }

    /// <returns>判定と、それが決まった段階。どの段階にも当てはまる設定がなければ null。</returns>
    private (Decision Decision, Resource Level)? Find(Resource resource, Right right)
    {
        foreach (var level in _chain.Of(resource))
        {
            var entries = _snapshot.Find<PermissionsConfig>(ConfigType.Permissions, level.Key)?.Value.Entries
                .Where(x => x.Right == right)
                .Select(x => (x.Subject, x.Effect))
                .ToList() ?? [];
            // 本人への設定は、グループへの設定より優先する
            var decision = Judge(entries.Where(x => x.Subject.Type == SubjectType.User))
                ?? Judge(entries.Where(x => x.Subject.Type == SubjectType.Group));
            if (decision is not null)
            {
                var label = level == resource && level.Type == ResourceType.Screen && level.Id != Resource.All
                    ? "この検索画面" : ConfigUsage.LabelOf(_snapshot, level);
                return (decision with { Reason = $"{label}で、{decision.Reason}" }, level);
            }
        }

        return null;
    }

    private Decision EvaluateSystem()
    {
        if (_isBootstrap)
        {
            return new(true, "サーバーの設定ファイルで管理者に指定されているため");
        }

        var rules = _snapshot.Find<AccessRulesConfig>(ConfigType.AccessRules, AccessRulesConfig.Id)?.Value.Rules ?? [];
        return Judge(rules.Select(x => (x.Subject, x.Effect)))
            ?? new(false, "利用許可に、この人に当てはまる設定がないため");
    }

    /// <summary>同じ段階の設定をまとめて判定する。拒否を優先し、判定できない拒否も拒否とする。</summary>
    /// <returns>当てはまる設定がなければ null。</returns>
    private Decision? Judge(IEnumerable<(Subject Subject, Effect Effect)> entries)
    {
        var matched = entries.Select(x => (x.Subject, x.Effect, State: StateOf(x.Subject))).ToList();
        foreach (var (subject, effect, state) in matched.OrderByDescending(x => x.Effect == Effect.Deny))
        {
            if (state == Membership.Member)
            {
                return new(effect == Effect.Allow,
                    $"{NameOf(subject)}に{(effect == Effect.Allow ? "許可" : "拒否")}が設定されているため");
            }

            if (state == Membership.Unknown && effect == Effect.Deny)
            {
                return new(false,
                    $"拒否に使う{NameOf(subject)}を判定できないため（{_memberships.GetValueOrDefault(subject.Id)?.Reason}）");
            }
        }

        return null;
    }

    private Membership StateOf(Subject subject) => subject.Type == SubjectType.User
        ? subject.Id.Equals(Profile.UserId, StringComparison.OrdinalIgnoreCase) ? Membership.Member : Membership.NotMember
        : _memberships.GetValueOrDefault(subject.Id)?.State ?? Membership.Unknown;

    private string NameOf(Subject subject) => subject.Type == SubjectType.User
        ? "本人"
        : $"グループ「{_snapshot.Find<GroupConfig>(ConfigType.Group, subject.Id)?.Value.Name ?? subject.Id}」";
}
