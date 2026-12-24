using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;

namespace DataViewer.Core.Tests;

public sealed class MenuPathTests
{
    [Theory]
    [InlineData("/sales", true)]
    [InlineData("/sales/orders-2026_a", true)]
    [InlineData("/販売/受注", true)]
    [InlineData("/administration", true)]
    [InlineData("", false)]
    [InlineData("/", false)]
    [InlineData("sales", false)]
    [InlineData("/sales//orders", false)]
    [InlineData("/v1.0", false)]
    [InlineData("/..", false)]
    [InlineData("/a b", false)]
    [InlineData("/a　b", false)]
    [InlineData("/a%20", false)]
    [InlineData("/a?b", false)]
    [InlineData("/a#b", false)]
    [InlineData("/a\\b", false)]
    [InlineData("/a:b", false)]
    [InlineData("/a*b", false)]
    [InlineData("/a\"b", false)]
    [InlineData("/a<b", false)]
    [InlineData("/a|b", false)]
    [InlineData("/a\tb", false)]
    [InlineData("/admin", false)]
    [InlineData("/Admin/x", false)]
    [InlineData("/api/x", false)]
    [InlineData("/print", false)]
    [InlineData("/assets", false)]
    [InlineData("/signin-oidc", false)]
    public void URLの規則(string path, bool isValid) => Assert.Equal(isValid, MenuPath.Validate(path) is null);

    [Fact]
    public void 長さの上限()
    {
        Assert.Null(MenuPath.Validate("/" + new string('a', 50)));
        Assert.NotNull(MenuPath.Validate("/" + new string('a', 51)));
        Assert.NotNull(MenuPath.Validate(string.Concat(Enumerable.Repeat("/" + new string('a', 49), 5))));
    }

    [Fact]
    public void 末尾の記号と文字の合成をそろえる()
    {
        Assert.Equal("/sales", MenuPath.Normalize(" /sales/ "));
        Assert.Equal("/", MenuPath.Normalize("/"));
        // 「か」と濁点に分かれた文字を、1 文字の「が」にそろえる
        Assert.Equal("/\u304C", MenuPath.Normalize("/\u304B\u3099"));
    }

    private static MenuConfig Menu(string? parent, string name, string target, MenuLinkType type = MenuLinkType.Page)
        => new(parent, 0, name, "", "#2F7D5B", "#FFFFFF", "builtin:folder", type, target);

    private static string[] Validate(params (string Id, MenuConfig Menu)[] menus)
        => [.. new MenuValidator().Validate(ConfigSnapshot.Empty.With(
            menus.Select(x => new SaveConfig(ConfigType.Menu, x.Id, x.Menu, 0)))).Select(x => x.Field)];

    [Fact]
    public void メニューどうしの関係を検査する()
    {
        Assert.Empty(Validate(("a", Menu(null, "A", "/a")), ("b", Menu("a", "B", "https://example.com", MenuLinkType.Url))));
        Assert.Equal(["target"], Validate(("a", Menu(null, "A", "/Sales")), ("b", Menu(null, "B", "/sales"))));
        Assert.Equal(["parentId"], Validate(("a", Menu("ない", "A", "/a"))));
        Assert.Equal(["parentId"], Validate(("a", Menu("b", "A", "/a")), ("b", Menu(null, "B", "https://example.com", MenuLinkType.Url))));
        Assert.Equal(["parentId"], Validate(("a", Menu("b", "A", "/a")), ("b", Menu("a", "B", "/b"))));
    }

    [Theory]
    [InlineData("https://example.com/a?b=c", true)]
    [InlineData("http://portal/", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData(" javascript:alert(1)", false)]
    [InlineData("java\nscript:alert(1)", false)]
    [InlineData("data:text/html,x", false)]
    [InlineData("//evil.example", false)]
    [InlineData("/sales", false)]
    [InlineData("file:///etc/passwd", false)]
    public void 外部リンクはhttpとhttpsだけ(string url, bool isValid)
        => Assert.Equal(isValid, !MenuValidator.ValidateInput(Menu(null, "A", url, MenuLinkType.Url)).Any());

    [Fact]
    public void 色とアイコンを検査する()
    {
        var menu = Menu(null, "A", "/a");

        Assert.Equal(["backColor"], MenuValidator.ValidateInput(menu with { BackColor = "red;}" }).Select(x => x.Field));
        Assert.Equal(["foreColor"], MenuValidator.ValidateInput(menu with { ForeColor = "" }).Select(x => x.Field));
        Assert.Equal(["iconId"], MenuValidator.ValidateInput(menu with { IconId = "builtin:none" }).Select(x => x.Field));
        Assert.Equal(["name"], MenuValidator.ValidateInput(menu with { Name = "" }).Select(x => x.Field));
        Assert.Equal(72, BuiltinIcons.Names.Count);
    }
}
