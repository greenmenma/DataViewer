using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Tests;

public sealed class ScreenViewBuilderTests
{
    private static ScreenView Build(params (string Id, Membership State)[] groups)
    {
        var config = new ScreenConfig("x", "/x", "c", new(SourceMode.Table, Table: "T", KeyColumns: ["A"]),
            [.. new[] { "A", "B", "C", "D" }.Select(x => new ScreenColumn(x, x, ColumnType.Text))],
            Restrictions: [new("g1", ["B"], ["C"], RowFilterSql: "X = 1"), new("g2", ["C", "B"], ["D", "C"], RowFilterSql: "Y = :userId"), new("g3", ["D"], ["A"], RowFilterSql: " ")]);
        var access = new UserAccess(new UserProfile("U1", "佐藤", "営業部", new Dictionary<string, string?>(), true),
            [.. groups.Select(x => new GroupMembership(x.Id, x.State, ""))], ConfigSnapshot.Empty, isBootstrap: true);
        return ScreenViewBuilder.Build("s", config, DatabaseProvider.Oracle, access, new DateOnly(2026, 12, 22));
    }

    private static string Columns(ScreenView view) => string.Concat(view.Columns.Select(x => x.Name));

    [Fact]
    public void 所属しないグループの制限は適用しない()
    {
        var view = Build(("g1", Membership.NotMember), ("g2", Membership.NotMember), ("g3", Membership.NotMember));

        Assert.Equal("ABCD", Columns(view));
        Assert.Empty(view.RowFilters);
        Assert.Equal(("U1", "佐藤", "営業部", new DateTime(2026, 12, 22)),
            (view.UserParameters["USERID"], view.UserParameters["displayName"], view.UserParameters["department"], view.UserParameters["today"]));
    }

    [Fact]
    public void 取得できなかった本人の情報を使うSQLは_空の値で実行しない()
    {
        var config = new ScreenConfig("x", "/x", "c", new(SourceMode.Table, Table: "T", KeyColumns: ["A"]), [new("A", "A", ColumnType.Text)]);
        var profile = new UserProfile("U1", "U1", "", new Dictionary<string, string?>(), true) { Unavailable = [UserAttributes.Department] };
        var view = ScreenViewBuilder.Unrestricted(config, DatabaseProvider.Oracle, profile, new DateOnly(2026, 12, 22));
        SqlStatement Count(string rowFilter) => new ScreenQuery(
            view with { RowFilters = [rowFilter] }, new FilterGroup(FilterOp.And, []), new DateOnly(2026, 12, 22)).Count();

        Assert.Contains("所属名", Assert.Throws<UserAttributeUnavailableException>(() => Count("DEPT = :Department")).Message);
        Assert.NotEmpty(Count("OWNER = :userId").Text);
    }

    [Fact]
    public void 複数のグループの制限をすべて合わせる()
    {
        var view = Build(("g1", Membership.Member), ("g2", Membership.Member), ("g3", Membership.NotMember));

        Assert.Equal("AD", Columns(view));
        Assert.Equal(["X = 1", "Y = :userId"], view.RowFilters);
    }

    [Fact]
    public void 複数のグループの編集させない列をすべて合わせる()
    {
        var view = Build(("g1", Membership.Member), ("g2", Membership.Member), ("g3", Membership.NotMember));

        Assert.Equal(["C", "D"], view.ReadOnlyColumns.Order());
        Assert.Empty(Build(("g1", Membership.NotMember), ("g2", Membership.NotMember), ("g3", Membership.NotMember)).ReadOnlyColumns);
    }

    [Fact]
    public void 所属を判定できないグループの制限も適用する()
    {
        // g3 は判定の結果そのものがない
        var view = Build(("g1", Membership.NotMember), ("g2", Membership.Unknown));

        Assert.Equal("A", Columns(view));
        Assert.Equal(["Y = :userId"], view.RowFilters);
    }
}
