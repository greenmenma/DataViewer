using System.Text.Json.Serialization;
using DataViewer.Core.Configuration;

namespace DataViewer.Core.Filtering;

public enum FilterOp
{
    And,
    Or,
}

public enum FilterOperator
{
    Eq,
    Ne,
    IsNull,
    IsNotNull,
    In,
    Contains,
    NotContains,
    StartsWith,
    NotStartsWith,
    EndsWith,
    NotEndsWith,
    Gte,
    Lte,
    Gt,
    Lt,
    Between,
    Today,
    ThisWeek,
    ThisMonth,
    LastDays,
    NextDays,
}

/// <summary>AND と OR を入れ子にできる条件。検索条件と、グループの属性の条件で共用する。</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(FilterGroup), "group")]
[JsonDerivedType(typeof(FilterCondition), "condition")]
public abstract record FilterNode
{
    /// <summary>条件を 1 つも含まない。</summary>
    [JsonIgnore]
    public abstract bool IsEmpty { get; }
}

public sealed record FilterGroup(FilterOp Op, IReadOnlyList<FilterNode> Items) : FilterNode
{
    public IReadOnlyList<FilterNode> Items { get; } = Items.WithoutNulls();

    [JsonIgnore]
    public override bool IsEmpty => Items.All(x => x.IsEmpty);
}

public sealed record FilterCondition(string Column, FilterOperator Operator, IReadOnlyList<string> Values) : FilterNode
{
    public string Column { get; } = Column ?? "";

    public IReadOnlyList<string> Values { get; } = Values.WithoutNulls();

    [JsonIgnore]
    public override bool IsEmpty => false;
}
