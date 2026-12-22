using System.Text.Json.Serialization;
using DataViewer.Core.Configuration;
using DataViewer.Core.Filtering;

namespace DataViewer.Core.Access;

/// <summary>権限を設定する相手のまとまり。どれかの規則に当てはまれば所属とする。</summary>
public sealed record GroupConfig(string Name, string Description, IReadOnlyList<GroupRule> Rules)
{
    public string Name { get; } = Name?.Trim() ?? "";

    public string Description { get; } = Description?.Trim() ?? "";

    public IReadOnlyList<GroupRule> Rules { get; } = Rules.WithoutNulls();
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(SqlPerUserRule), "sqlPerUser")]
[JsonDerivedType(typeof(SqlListRule), "sqlList")]
[JsonDerivedType(typeof(AttributeRule), "attribute")]
[JsonDerivedType(typeof(UserListRule), "users")]
[JsonDerivedType(typeof(NestedGroupRule), "groups")]
public abstract record GroupRule;

/// <summary>1 行以上返れば所属とする SQL。</summary>
public sealed record SqlPerUserRule(string ConnectionId, string Sql) : GroupRule;

/// <summary>所属者のユーザー ID を、最初の列に返す SQL。</summary>
public sealed record SqlListRule(string ConnectionId, string Sql) : GroupRule;

public sealed record AttributeRule(FilterNode Condition) : GroupRule;

public sealed record UserListRule(IReadOnlyList<string> UserIds) : GroupRule
{
    public IReadOnlyList<string> UserIds { get; } =
        [.. UserIds.WithoutNulls().Select(x => x.Trim()).Where(x => x.Length > 0)];
}

public sealed record NestedGroupRule(IReadOnlyList<string> GroupIds) : GroupRule
{
    public IReadOnlyList<string> GroupIds { get; } = GroupIds.WithoutNulls();
}

public enum Membership
{
    NotMember,
    Member,

    /// <summary>問い合わせに失敗し、判定できない。</summary>
    Unknown,
}

public sealed record GroupMembership(string GroupId, Membership State, string Reason);
