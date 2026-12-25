using System.Net;
using System.Text;
using System.Text.Json;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Integration.Tests;

public sealed class MenusApiTests() : MenuTestBase("admin")
{
    private const string Url = "/api/admin/menus";
    private const string Icons = "/api/admin/icons";

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private static object Input(string name, string target, string linkType = "page", string? parentId = null, string iconId = "builtin:folder")
        => new { parentId, name, description = "", backColor = "#2F7D5B", foreColor = "#FFFFFF", iconId, linkType, target };

    private Task<HttpResponseMessage> PostAsync(object value) => Client.SendWithTokenAsync(HttpMethod.Post, Url, new { value });

    private async Task<string> CreateAsync(string name, string target, string? parentId = null, string iconId = "builtin:folder")
    {
        var response = await PostAsync(Input(name, target, parentId: parentId, iconId: iconId));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.ReadJsonAsync()).GetProperty("id").GetString()!;
    }

    private Task<HttpResponseMessage> MoveAsync(string id, string? parentId, int index, int version)
        => Client.PutWithTokenAsync($"{Url}/{id}/position", new { parentId, index, version });

    private async Task<string[]> NamesAsync(string? parentId = null)
        => [.. (await SnapshotAsync()).All<MenuConfig>(ConfigType.Menu).Values.Select(x => x.Value)
            .Where(x => x.ParentId == parentId).OrderBy(x => x.SortOrder).Select(x => x.Name)];

    private Task<HttpResponseMessage> UploadAsync(byte[] content, string fileName)
        => Client.SendWithTokenAsync(HttpMethod.Post, Icons, new MultipartFormDataContent
        {
            { new ByteArrayContent(content), "file", fileName },
        });

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData(" javascript:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("//evil.example")]
    public async Task 危険なリンクは登録できない(string url)
    {
        var response = await PostAsync(Input("悪いリンク", url, "url"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("target", (await response.ReadJsonAsync()).GetProperty("errors")[0].GetProperty("field").GetString());
    }

    [Fact]
    public async Task 登録して変更できる()
    {
        var id = await CreateAsync("販売", "/sales/");

        var response = await Client.PutWithTokenAsync($"{Url}/{id}", new { value = Input("販売管理", "/sales"), version = 1 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var item = (await Client.GetJsonAsync(Url))[0];
        Assert.Equal(("販売管理", "/sales", 2),
            (item.GetProperty("value").GetProperty("name").GetString(), item.GetProperty("value").GetProperty("target").GetString(), item.GetProperty("version").GetInt32()));
    }

    [Fact]
    public async Task 重複するURLは登録できない()
    {
        await CreateAsync("販売", "/Sales");

        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(Input("別の販売", "/sales"))).StatusCode);
    }

    [Fact]
    public async Task 並べ替えの結果を保つ()
    {
        var a = await CreateAsync("A", "/a");
        await CreateAsync("B", "/b");
        var c = await CreateAsync("C", "/c");
        Assert.Equal(["A", "B", "C"], await NamesAsync());

        Assert.Equal(HttpStatusCode.OK, (await MoveAsync(c, null, 0, 1)).StatusCode);
        Assert.Equal(["C", "A", "B"], await NamesAsync());

        var version = (await SnapshotAsync()).Find<MenuConfig>(ConfigType.Menu, a)!.Version;
        Assert.Equal(HttpStatusCode.OK, (await MoveAsync(a, c, 5, version)).StatusCode);
        Assert.Equal(["C", "B"], await NamesAsync());
        Assert.Equal(["A"], await NamesAsync(c));
    }

    [Fact]
    public async Task 自分の下へは移動できない()
    {
        var parent = await CreateAsync("親", "/a");
        var child = await CreateAsync("子", "/a/b", parent);

        Assert.Equal(HttpStatusCode.BadRequest, (await MoveAsync(parent, child, 0, 1)).StatusCode);
    }

    [Fact]
    public async Task 削除すると下位と権限も消える()
    {
        var parent = await CreateAsync("親", "/a");
        var child = await CreateAsync("子", "/a/b", parent);
        var grandchild = await CreateAsync("孫", "/a/b/c", child);
        await CreateAsync("残る", "/z");
        await SaveAsync(View(grandchild, Effect.Allow), new SaveConfig(ConfigType.Permissions, "Screen:*", new PermissionsConfig([]), 0));

        var response = await Client.SendWithTokenAsync(HttpMethod.Delete, $"{Url}/{parent}?version=1");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(["残る"], (await SnapshotAsync()).All<MenuConfig>(ConfigType.Menu).Values.Select(x => x.Value.Name));
        Assert.Equal(["Screen:*"], (await SnapshotAsync()).All<PermissionsConfig>(ConfigType.Permissions).Keys);
    }

    [Fact]
    public async Task SVGのスクリプトが動かないヘッダが付く()
    {
        const string svg = """<?xml version="1.0"?><!DOCTYPE svg PUBLIC "-//W3C//DTD SVG 1.1//EN" "http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd"><svg xmlns="http://www.w3.org/2000/svg"><script>alert(1)</script></svg>""";
        var uploaded = await UploadAsync(Encoding.UTF8.GetBytes(svg), "絵.svg");
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        var id = (await uploaded.ReadJsonAsync()).GetProperty("id").GetString();

        var response = await Client.GetAsync($"/api/icons/{id}", Ct);

        Assert.Equal("image/svg+xml", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(["default-src 'none'; style-src 'unsafe-inline'; sandbox"], response.Headers.GetValues("Content-Security-Policy"));
        Assert.Equal(["nosniff"], response.Headers.GetValues("X-Content-Type-Options"));
        Assert.Equal(svg, await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task 画像でないファイルは登録できない()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync("<html><script>1</script></html>"u8.ToArray(), "a.png")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync("svg ではない"u8.ToArray(), "a.svg")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync([], "a.png")).StatusCode);
    }

    [Fact]
    public async Task 二五六KBを超える画像は登録できない()
    {
        Assert.Equal(HttpStatusCode.OK, (await UploadAsync([.. Png, .. new byte[(256 * 1024) - Png.Length]], "a.png")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync([.. Png, .. new byte[256 * 1024]], "b.png")).StatusCode);
    }

    [Fact]
    public async Task 使用中の画像は削除できない()
    {
        var icon = (await (await UploadAsync(Png, "箱.png")).ReadJsonAsync()).GetProperty("id").GetString();
        var menu = await CreateAsync("在庫", "/stock", iconId: $"asset:{icon}");

        var refused = await Client.SendWithTokenAsync(HttpMethod.Delete, $"{Icons}/{icon}");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var problem = await refused.ReadJsonAsync();
        Assert.Equal("in_use", problem.GetProperty("code").GetString());
        Assert.Contains("在庫", problem.GetProperty("detail").GetString());

        await Client.SendWithTokenAsync(HttpMethod.Delete, $"{Url}/{menu}?version=1");
        Assert.Equal(HttpStatusCode.NoContent, (await Client.SendWithTokenAsync(HttpMethod.Delete, $"{Icons}/{icon}")).StatusCode);
        Assert.Equal(JsonValueKind.Array, (await Client.GetJsonAsync(Icons)).ValueKind);
    }

    [Fact]
    public async Task ない画像は選べない()
        => Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(Input("A", "/a", iconId: "asset:none"))).StatusCode);

    private Task SaveScreenAsync(string id, string path)
        => SaveAsync(
            new SaveConfig(ConfigType.Connection, "c",
                new ConnectionConfig("基幹DB", DatabaseProvider.SqlServer, "h", null, "D", false, false, new("reader", null), null), 0),
            new SaveConfig(ConfigType.Screen, id,
                new ScreenConfig("受注一覧", path, "c", new(SourceMode.Table, Table: "T"), [new("ID", "番号", ColumnType.Number)]), 0));

    private async Task<string> ScreenPathAsync(string id)
        => (await SnapshotAsync()).Find<ScreenConfig>(ConfigType.Screen, id)!.Value.Path;

    private async Task<(string Target, int Version)> MenuAsync(string id)
    {
        var menu = (await SnapshotAsync()).Find<MenuConfig>(ConfigType.Menu, id)!;
        return (menu.Value.Target, menu.Version);
    }

    [Fact]
    public async Task フォルダーのURLは_親のURLから始める()
    {
        var parent = await CreateAsync("親", "/a");

        var response = await PostAsync(Input("子", "/b", parentId: parent));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("/a/", (await response.ReadJsonAsync()).GetProperty("errors")[0].GetProperty("message").GetString());
        // 外部の URL は、親に関わらない
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(Input("外", "https://example.co.jp/", "url", parent))).StatusCode);
    }

    [Fact]
    public async Task 親のURLを変えるか移すと_下のフォルダーと検索画面のURLも変わる()
    {
        await SaveScreenAsync("s1", "/orders");
        var parent = await CreateAsync("親", "/a");
        var child = await CreateAsync("子", "/a/b", parent);
        // まだ置いていない検索画面は、置いた場所の URL になる
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(Input("受注", "s1", "screen", child))).StatusCode);
        Assert.Equal("/a/b/orders", await ScreenPathAsync("s1"));

        var renamed = await Client.PutWithTokenAsync($"{Url}/{parent}", new { value = Input("親", "/x"), version = 1 });

        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal("/x/b", (await MenuAsync(child)).Target);
        Assert.Equal("/x/b/orders", await ScreenPathAsync("s1"));

        Assert.Equal(HttpStatusCode.OK, (await MoveAsync(child, null, 0, (await MenuAsync(child)).Version)).StatusCode);
        Assert.Equal("/b", (await MenuAsync(child)).Target);
        Assert.Equal("/b/orders", await ScreenPathAsync("s1"));
        Assert.Equal(["子", "親"], await NamesAsync());
    }

    [Fact]
    public async Task 移した後のURLが使えないときは_移さない()
    {
        await SaveScreenAsync("s1", "/api");
        var parent = await CreateAsync("親", "/a");
        var child = await CreateAsync("子", "/a/admin", parent);

        var moved = await MoveAsync(child, null, 0, 1);

        Assert.Equal(HttpStatusCode.BadRequest, moved.StatusCode);
        Assert.Contains("「/admin」", (await moved.ReadJsonAsync()).GetProperty("detail").GetString());
        Assert.Equal(("/a/admin", 1), await MenuAsync(child));

        // 親の URL を変えて、下の URL が長くなりすぎるときも断る
        var deep = "/a/" + string.Join('/', Enumerable.Repeat(new string('x', 48), 4));
        await CreateAsync("深い", deep, parent);
        var renamed = await Client.PutWithTokenAsync($"{Url}/{parent}", new { value = Input("親", "/abcdefghij"), version = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, renamed.StatusCode);
        Assert.Equal("/a", (await MenuAsync(parent)).Target);
    }

    [Fact]
    public async Task フォルダーを消すと_ほかから開けない検索画面も消える()
    {
        await SaveScreenAsync("s1", "/orders");
        var a = await CreateAsync("A", "/a");
        var b = await CreateAsync("B", "/b");
        await PostAsync(Input("受注", "s1", "screen", a));
        await PostAsync(Input("受注", "s1", "screen", b));
        await SaveAsync(new SaveConfig(ConfigType.Permissions, "Screen:s1", new PermissionsConfig([new(U1, Right.View, Effect.Allow)], true), 0));

        // B からまだ開けるため、残る
        await Client.SendWithTokenAsync(HttpMethod.Delete, $"{Url}/{a}?version=1");
        Assert.NotNull((await SnapshotAsync()).Find<ScreenConfig>(ConfigType.Screen, "s1"));

        Assert.Equal(HttpStatusCode.NoContent, (await Client.SendWithTokenAsync(HttpMethod.Delete, $"{Url}/{b}?version=1")).StatusCode);
        var after = await SnapshotAsync();
        Assert.Null(after.Find<ScreenConfig>(ConfigType.Screen, "s1"));
        Assert.Empty(after.All<PermissionsConfig>(ConfigType.Permissions));
    }

    [Fact]
    public async Task システムのアイコンに使っている画像は削除できない()
    {
        var icon = (await (await UploadAsync(Png, "社章.png")).ReadJsonAsync()).GetProperty("id").GetString();
        var settings = (await Client.GetJsonAsync("/api/admin/settings/system")).GetProperty("value");
        var value = settings.EnumerateObject().ToDictionary(x => x.Name, x => (object)x.Value);
        async Task<HttpStatusCode> PutAsync(string iconId, string baseColor, int version)
        {
            (value["iconId"], value["baseColor"]) = (iconId, baseColor);
            return (await Client.PutWithTokenAsync("/api/admin/settings/system", new { value, version })).StatusCode;
        }

        Assert.Equal(HttpStatusCode.BadRequest, await PutAsync("asset:none", "#1f4e8c", 0));
        Assert.Equal(HttpStatusCode.BadRequest, await PutAsync("", "red;}", 0));
        Assert.Equal(HttpStatusCode.OK, await PutAsync($"asset:{icon}", "#1f4e8c", 0));

        var session = await Client.GetJsonAsync("/api/session");
        Assert.Equal(($"asset:{icon}", "#1f4e8c"), (session.GetProperty("iconId").GetString(), session.GetProperty("baseColor").GetString()));
        var refused = await Client.SendWithTokenAsync(HttpMethod.Delete, $"{Icons}/{icon}");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("システムのアイコン", (await refused.ReadJsonAsync()).GetProperty("detail").GetString());
    }
}
