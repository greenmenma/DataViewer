using System.Net;
using System.Text;
using System.Text.Json;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Menus;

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
        await SaveAsync(View(grandchild, Effect.Allow), View(Resource.All, Effect.Allow));

        var response = await Client.SendWithTokenAsync(HttpMethod.Delete, $"{Url}/{parent}?version=1");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(["残る"], (await SnapshotAsync()).All<MenuConfig>(ConfigType.Menu).Values.Select(x => x.Value.Name));
        Assert.Equal(["Menu:*"], (await SnapshotAsync()).All<PermissionsConfig>(ConfigType.Permissions).Keys);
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
}
