using System.Net;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using DataViewer.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace DataViewer.Integration.Tests;

public sealed class PagesApiTests() : MenuTestBase("U1")
{
    private static string Resolve(string path) => "/api/routes/resolve?path=" + Uri.EscapeDataString(path);

    private Task SetupAsync(params ConfigChange[] permissions)
        => SaveAsync([
            AllowAccess(U1),
            Menu("sales", null, "販売", "/sales", 1),
            Menu("secret", null, "極秘計画", "/secret", 0),
            Menu("orders", "sales", "受注", "/sales/orders"),
            Menu("portal", null, "ポータル", "https://portal.example/", 2, MenuLinkType.Url),
            .. permissions]);

    /// <summary>「全体」で閲覧を許可する。</summary>
    private static readonly SaveConfig Overall = new(ConfigType.Permissions, Resource.Overall.Key,
        new PermissionsConfig([new(U1, Right.View, Effect.Allow)], true), 0);

    [Fact]
    public async Task 見られるメニューだけを返す()
    {
        await SetupAsync(Overall, View("secret", Effect.Deny));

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
        await SetupAsync(View("orders", Effect.Allow), View("sales", Effect.Deny));

        var page = await Client.GetJsonAsync(Resolve("/sales/orders"));

        Assert.Equal(["受注"], page.GetProperty("crumbs").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
        Assert.DoesNotContain("販売", page.GetRawText());
    }

    [Fact]
    public async Task 下に見られるものがあるフォルダーは_たどり着けるように出す()
    {
        await SetupAsync(View("orders", Effect.Allow));

        var root = await Client.GetJsonAsync("/api/menus/root");

        Assert.Equal(["販売"], root.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
        Assert.Equal(["販売", "受注"], Crumbs(await Client.GetJsonAsync(Resolve("/sales/orders"))));
    }

    [Fact]
    public async Task 大文字小文字の違うURLでも開ける()
    {
        await SetupAsync(Overall);

        var page = await Client.GetJsonAsync(Resolve("/SALES/Orders/"));

        Assert.Equal("orders", page.GetProperty("id").GetString());
        Assert.Equal(["/sales", "/sales/orders"], page.GetProperty("crumbs").EnumerateArray().Select(x => x.GetProperty("path").GetString()));
    }

    [Fact]
    public async Task 日本語のURLを開ける()
    {
        await SetupAsync(Overall, Menu("jp", null, "在庫", "/在庫/一覧"));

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

    private static readonly SaveConfig ScreenPermission = new(ConfigType.Permissions,
        new Resource(ResourceType.Screen, "s1").Key, new PermissionsConfig([new(U1, Right.View, Effect.Allow)]), 0);

    /// <summary>同じ検索画面を、「販売」と「在庫」の下に置く。</summary>
    private Task SetupScreenAsync(params ConfigChange[] permissions)
        => SaveAsync([
            AllowAccess(U1),
            new SaveConfig(ConfigType.Connection, "c",
                new ConnectionConfig("基幹DB", DatabaseProvider.SqlServer, "h", null, "D", false, false, new("reader", null), null), 0),
            new SaveConfig(ConfigType.Screen, "s1",
                new ScreenConfig("受注検索", "/orders", "c", new(SourceMode.Table, Table: "T"), [new("ID", "番号", ColumnType.Number)]), 0),
            Menu("sales", null, "販売", "/sales", 1),
            Menu("stock", null, "在庫", "/stock", 2),
            Menu("m1", "sales", "受注を探す", "s1", 1, MenuLinkType.Screen),
            Menu("m2", "stock", "引当を探す", "s1", 1, MenuLinkType.Screen),
            .. permissions]);

    private static IEnumerable<string?> Crumbs(System.Text.Json.JsonElement page)
        => page.GetProperty("crumbs").EnumerateArray().Select(x => x.GetProperty("name").GetString());

    [Fact]
    public async Task リンク先を見られないメニューは表示しない()
    {
        await SetupScreenAsync(Overall, new SaveConfig(ConfigType.Permissions,
            new Resource(ResourceType.Screen, "s1").Key, new PermissionsConfig([new(U1, Right.View, Effect.Deny)], true), 0));
        Assert.Empty((await Client.GetJsonAsync("/api/menus/sales")).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await Client.GetAsync(Resolve("/orders"), Ct)).StatusCode);

        await SaveAsync(ScreenPermission with { ExpectedVersion = 1 });

        var item = Assert.Single((await Client.GetJsonAsync("/api/menus/sales")).GetProperty("items").EnumerateArray());
        Assert.Equal(("m1", "screen", "/orders"),
            (item.GetProperty("id").GetString(), item.GetProperty("linkType").GetString(), item.GetProperty("target").GetString()));
    }

    [Fact]
    public async Task メニューを隠しても検索画面自体の権限で開ける()
    {
        await SetupScreenAsync(ScreenPermission, View("sales", Effect.Deny), View("stock", Effect.Deny));

        var page = await Client.GetJsonAsync(Resolve("/Orders/"));

        Assert.Equal(("screen", "s1", "受注検索"),
            (page.GetProperty("type").GetString(), page.GetProperty("id").GetString(), page.GetProperty("name").GetString()));
        Assert.Equal(["受注検索"], Crumbs(page));
        Assert.DoesNotContain("販売", page.GetRawText());
    }

    [Fact]
    public async Task たどってきたメニューのパンくずになる()
    {
        await SetupScreenAsync(ScreenPermission, Overall);

        Assert.Equal(["在庫", "受注検索"], Crumbs(await Client.GetJsonAsync(Resolve("/orders") + "&menu=m2")));
        Assert.Equal(["販売", "受注検索"], Crumbs(await Client.GetJsonAsync(Resolve("/orders"))));
        // 別の画面のメニューや、知らない ID は無視する
        Assert.Equal(["販売", "受注検索"], Crumbs(await Client.GetJsonAsync(Resolve("/orders") + "&menu=stock")));
        Assert.Equal(["販売", "受注検索"], Crumbs(await Client.GetJsonAsync(Resolve("/orders") + "&menu=x")));
    }
}
