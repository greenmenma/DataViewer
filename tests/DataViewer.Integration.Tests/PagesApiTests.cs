using System.Net;
using DataViewer.Core.Access;
using DataViewer.Core.Menus;
using DataViewer.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace DataViewer.Integration.Tests;

public sealed class PagesApiTests() : MenuTestBase("U1")
{
    private static string Resolve(string path) => "/api/routes/resolve?path=" + Uri.EscapeDataString(path);

    private Task SetupAsync(params Core.Configuration.ConfigChange[] permissions)
        => SaveAsync([
            AllowAccess(U1),
            Menu("sales", null, "販売", "/sales", 1),
            Menu("secret", null, "極秘計画", "/secret", 0),
            Menu("orders", "sales", "受注", "/sales/orders"),
            Menu("portal", null, "ポータル", "https://portal.example/", 2, MenuLinkType.Url),
            .. permissions]);

    [Fact]
    public async Task 見られるメニューだけを返す()
    {
        await SetupAsync(View(Resource.All, Effect.Allow), View("secret", Effect.Deny));

        var root = await Client.GetJsonAsync("/api/menus/root");

        Assert.Equal(["販売", "ポータル"], root.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
        Assert.DoesNotContain("極秘計画", root.GetRawText());
        Assert.Equal("url", root.GetProperty("items")[1].GetProperty("linkType").GetString());
        var sales = await Client.GetJsonAsync("/api/menus/sales");
        Assert.Equal("/sales/orders", sales.GetProperty("items")[0].GetProperty("target").GetString());
    }

    [Fact]
    public async Task 見られないメニューのURLは403で名前を返さない()
    {
        await SetupAsync(View("sales", Effect.Allow));

        foreach (var path in new[] { Resolve("/secret"), "/api/menus/secret" })
        {
            var response = await Client.GetAsync(path, Ct);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("permission_denied", (await response.ReadJsonAsync()).GetProperty("code").GetString());
            Assert.DoesNotContain("極秘計画", await response.Content.ReadAsStringAsync(Ct));
        }

        await using var db = AppDatabase.Open(App.DataDirectory);
        Assert.Contains(await db.AccessLogs.ToListAsync(Ct), x => x is { Path: "/secret", Reason: "permission_denied" });
    }

    [Fact]
    public async Task 見られない親の名前はパンくずに出ない()
    {
        await SetupAsync(View("orders", Effect.Allow));

        var page = await Client.GetJsonAsync(Resolve("/sales/orders"));

        Assert.Equal(["受注"], page.GetProperty("crumbs").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
        Assert.DoesNotContain("販売", page.GetRawText());
    }

    [Fact]
    public async Task 大文字小文字の違うURLでも開ける()
    {
        await SetupAsync(View(Resource.All, Effect.Allow));

        var page = await Client.GetJsonAsync(Resolve("/SALES/Orders/"));

        Assert.Equal("orders", page.GetProperty("id").GetString());
        Assert.Equal(["/sales", "/sales/orders"], page.GetProperty("crumbs").EnumerateArray().Select(x => x.GetProperty("path").GetString()));
    }

    [Fact]
    public async Task 日本語のURLを開ける()
    {
        await SetupAsync(View(Resource.All, Effect.Allow), Menu("jp", null, "在庫", "/在庫/一覧"));

        Assert.Equal("在庫", (await Client.GetJsonAsync(Resolve("/在庫/一覧"))).GetProperty("name").GetString());
    }

    [Fact]
    public async Task トップは権限がなくても開ける()
    {
        await SetupAsync();

        Assert.Equal("root", (await Client.GetJsonAsync(Resolve("/"))).GetProperty("id").GetString());
        Assert.Empty((await Client.GetJsonAsync("/api/menus/root")).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task 登録のないURLは404になる()
    {
        await SetupAsync();

        var response = await Client.GetAsync(Resolve("/none"), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("page_not_found", (await response.ReadJsonAsync()).GetProperty("code").GetString());
    }
}
