using System.Text.Json;
using System.Text.Json.Nodes;
using DataViewer.Core.Configuration;
using DataViewer.Core.Filtering;

namespace DataViewer.Core.Tests;

public sealed class FilterEvaluatorTests
{
    private static readonly Dictionary<string, string?> Attributes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["department"] = "営業1部",
        ["code"] = "AbC",
        ["empty"] = null,
    };

    private static bool Matches(FilterNode node) => FilterEvaluator.Matches(node, Attributes);

    [Theory]
    [InlineData(FilterOperator.Eq, "abc", true)]
    [InlineData(FilterOperator.Eq, "ab", false)]
    [InlineData(FilterOperator.Ne, "abc", false)]
    [InlineData(FilterOperator.Ne, "ab", true)]
    [InlineData(FilterOperator.Contains, "B", true)]
    [InlineData(FilterOperator.Contains, "x", false)]
    [InlineData(FilterOperator.NotContains, "B", false)]
    [InlineData(FilterOperator.NotContains, "x", true)]
    [InlineData(FilterOperator.StartsWith, "aB", true)]
    [InlineData(FilterOperator.StartsWith, "b", false)]
    [InlineData(FilterOperator.NotStartsWith, "aB", false)]
    [InlineData(FilterOperator.NotStartsWith, "b", true)]
    [InlineData(FilterOperator.EndsWith, "bC", true)]
    [InlineData(FilterOperator.EndsWith, "b", false)]
    [InlineData(FilterOperator.NotEndsWith, "bC", false)]
    [InlineData(FilterOperator.NotEndsWith, "b", true)]
    [InlineData(FilterOperator.In, "x,ABC", true)]
    [InlineData(FilterOperator.In, "x,y", false)]
    [InlineData(FilterOperator.IsNull, "", false)]
    [InlineData(FilterOperator.IsNotNull, "", true)]
    public void 文字の比較(FilterOperator op, string values, bool expected)
        => Assert.Equal(expected, Matches(new FilterCondition("code", op, values.Split(','))));

    [Theory]
    [InlineData(FilterOperator.Eq, false)]
    [InlineData(FilterOperator.Contains, false)]
    [InlineData(FilterOperator.In, false)]
    [InlineData(FilterOperator.Ne, true)]
    [InlineData(FilterOperator.NotContains, true)]
    [InlineData(FilterOperator.NotStartsWith, true)]
    [InlineData(FilterOperator.NotEndsWith, true)]
    [InlineData(FilterOperator.IsNull, true)]
    [InlineData(FilterOperator.IsNotNull, false)]
    public void 値がない属性は否定の条件に当てはまる(FilterOperator op, bool expected)
    {
        Assert.Equal(expected, Matches(new FilterCondition("empty", op, ["x"])));
        Assert.Equal(expected, Matches(new FilterCondition("存在しない", op, ["x"])));
    }

    [Fact]
    public void 条件を入れ子にできる()
    {
        var no = new FilterCondition("code", FilterOperator.Eq, ["x"]);
        var yes = new FilterCondition("department", FilterOperator.StartsWith, ["営業"]);

        Assert.True(Matches(new FilterGroup(FilterOp.And, [yes, new FilterGroup(FilterOp.Or, [no, yes])])));
        Assert.False(Matches(new FilterGroup(FilterOp.And, [yes, no])));
        Assert.False(Matches(new FilterGroup(FilterOp.Or, [no, no])));
    }

    [Fact]
    public void 空のグループは無視する()
    {
        var empty = new FilterGroup(FilterOp.Or, [new FilterGroup(FilterOp.And, [])]);
        var no = new FilterCondition("code", FilterOperator.Eq, ["x"]);

        Assert.False(Matches(new FilterGroup(FilterOp.Or, [empty, no])));
        Assert.True(Matches(empty));
        Assert.True(empty.IsEmpty);
    }

    [Fact]
    public void 設計どおりのJSONで読み書きする()
    {
        const string json =
            """{"kind":"group","op":"and","items":[{"kind":"condition","column":"department","operator":"notStartsWith","values":["営業"]}]}""";

        var node = JsonSerializer.Deserialize<FilterNode>(json, ConfigJson.Options)!;

        Assert.False(Matches(node));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), JsonSerializer.SerializeToNode(node, ConfigJson.Options)));
    }

    [Fact]
    public void 深さと条件の形を検査する()
    {
        FilterNode deep = new FilterCondition("code", FilterOperator.Eq, ["x"]);
        for (var i = 0; i < 5; i++)
        {
            deep = new FilterGroup(FilterOp.And, [deep]);
        }

        Assert.Empty(FilterValidator.ValidateText(deep, ["code"]));
        Assert.NotEmpty(FilterValidator.ValidateText(new FilterGroup(FilterOp.And, [deep]), ["code"]));
        Assert.NotEmpty(FilterValidator.ValidateText(new FilterCondition("ない列", FilterOperator.Eq, ["x"]), ["code"]));
        Assert.NotEmpty(FilterValidator.ValidateText(new FilterCondition("code", FilterOperator.Eq, []), ["code"]));
        Assert.NotEmpty(FilterValidator.ValidateText(new FilterCondition("code", FilterOperator.Today, []), ["code"]));
    }
}
