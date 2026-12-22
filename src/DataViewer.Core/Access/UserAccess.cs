using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;

namespace DataViewer.Core.Access;

/// <summary>1 人分の判定結果。所属グループと、ある時点の設定から決まる。</summary>
public sealed class UserAccess
{
    private readonly ConfigSnapshot _snapshot;
    private readonly bool _isBootstrap;
    private readonly Dictionary<string, GroupMembership> _memberships;

    /// <param name="isBootstrap">サーバーの設定ファイルで指定した管理者。</param>
    public UserAccess(
        UserProfile profile, IReadOnlyList<GroupMembership> groups, ConfigSnapshot snapshot, bool isBootstrap)
    {
        Profile = profile;
        Groups = groups;
        _snapshot = snapshot;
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

        foreach (var (key, label) in Levels(resource))
        {
            var entries = _snapshot.Find<PermissionsConfig>(ConfigType.Permissions, key)?.Value.Entries
                .Where(x => x.Right == right)
                .Select(x => (x.Subject, x.Effect))
                .ToList() ?? [];
            // 本人への設定は、グループへの設定より優先する
            var decision = Judge(entries.Where(x => x.Subject.Type == SubjectType.User))
                ?? Judge(entries.Where(x => x.Subject.Type == SubjectType.Group));
            if (decision is not null)
            {
                return decision with { Reason = $"{label}で、{decision.Reason}" };
            }
        }

        return new(false, "この人に当てはまる設定がないため");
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

    /// <summary>自身から上へ、設定を探す順番。</summary>
    private IEnumerable<(string Key, string Label)> Levels(Resource resource)
    {
        var seen = new HashSet<string>();
        for (var id = resource.Id; resource.Type == ResourceType.Menu && id != Resource.All && seen.Add(id);)
        {
            if (_snapshot.Find<MenuConfig>(ConfigType.Menu, id)?.Value is not { } menu)
            {
                break;
            }

            yield return (new Resource(ResourceType.Menu, id).Key, $"メニュー「{menu.Name}」");
            id = menu.ParentId ?? Resource.All;
        }

        if (resource.Type == ResourceType.Screen && resource.Id != Resource.All)
        {
            yield return (resource.Key, "この検索画面");
        }

        yield return (new Resource(resource.Type, Resource.All).Key, resource.Type switch
        {
            ResourceType.Menu => "「すべてのメニュー」",
            ResourceType.Screen => "「すべての検索画面」",
            _ => "「設定画面の利用」",
        });
    }
}
