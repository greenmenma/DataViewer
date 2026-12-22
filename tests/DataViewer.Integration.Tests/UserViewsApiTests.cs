using System.Net;
using System.Text.Json;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using DataViewer.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DataViewer.Integration.Tests;

public sealed class UserViewsApiTests() : MenuTestBase("U1")
{
    private const string Filters = "/api/screens/s1/filters";
    private const string Layouts = "/api/screens/s1/layouts";

    private static readonly ScreenConfig Screen = new(
        "受注", "/orders", "c", new(SourceMode.Table, Table: "T"), [new("ID", "番号", ColumnType.Number), new("NAME", "名前", ColumnType.Text)]);

    private Task SetupAsync() => SaveAsync(
        new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id,
            new AccessRulesConfig([new(U1, Effect.Allow), new(new(SubjectType.User, "U2"), Effect.Allow)]), 0),
        new SaveConfig(ConfigType.Connection, "c",
            new ConnectionConfig("基幹DB", DatabaseProvider.SqlServer, "h", null, "D", false, false, new("reader", null), null), 0),
        new SaveConfig(ConfigType.Screen, "s1", Screen, 0),
        new SaveConfig(ConfigType.Permissions, new Resource(ResourceType.Screen, "s1").Key,
            new PermissionsConfig([new(U1, Right.View, Effect.Allow), new(new(SubjectType.User, "U2"), Right.View, Effect.Allow)]), 0));

    private static object Filter(string name, string value = "1")
        => new { name, filter = new { kind = "group", op = "and", items = new[] { new { kind = "condition", column = "ID", @operator = "eq", values = new[] { value } } } } };

    private static object Layout(int width, params string[] columns)
        => new { columns = columns.Select(x => new { name = x, visible = true, width }), sort = new[] { new { column = "NAME", direction = "desc" } } };

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null) => Client.SendWithTokenAsync(method, path, body);

    private async Task<string> CreateAsync(string path, object body)
    {
        var response = await SendAsync(HttpMethod.Post, path, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.ReadJsonAsync()).GetProperty("id").GetString()!;
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) => (await response.ReadJsonAsync()).GetProperty("code").GetString();

    [Fact]
    public async Task 自分の条件だけが見える()
    {
        await SetupAsync();
        var mine = await CreateAsync(Filters, Filter(" 今月 "));
        // 別の人と、大文字小文字だけが違う自分
        string others;
        await using (var db = AppDatabase.Open(App.DataDirectory))
        {
            var store = new UserViewStore(() => AppDatabase.Open(App.DataDirectory));
            others = (await store.CreateAsync(new("U2", "s1", UserViewKind.Filter), "ほかの人", "{}", Ct)).ToString()!;
            Assert.Single(await store.ListAsync(new("u1", "s1", UserViewKind.Filter), Ct));
        }

        var item = Assert.Single((await Client.GetJsonAsync(Filters)).EnumerateArray());
        Assert.Equal((mine, "今月", "1"), (item.GetProperty("id").GetString(), item.GetProperty("name").GetString(),
            item.GetProperty("filter").GetProperty("items")[0].GetProperty("values")[0].GetString()));

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Put, $"{Filters}/{others}", Filter("乗っ取り"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Delete, $"{Filters}/{others}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"{Filters}/{mine}")).StatusCode);
        Assert.Empty((await Client.GetJsonAsync(Filters)).EnumerateArray());
    }

    [Fact]
    public async Task 同じ名前なら上書きを確かめる応答になる()
    {
        await SetupAsync();
        var first = await CreateAsync(Filters, Filter("今月"));
        var second = await CreateAsync(Filters, Filter("来月"));

        var response = await SendAsync(HttpMethod.Post, Filters, Filter("今月", "2"));
        Assert.Equal((HttpStatusCode.Conflict, "name_exists"), (response.StatusCode, await CodeAsync(response)));
        Assert.Equal("name_exists", await CodeAsync(await SendAsync(HttpMethod.Put, $"{Filters}/{second}", Filter("今月"))));

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"{Filters}/{first}", Filter("今月", "2"))).StatusCode);
        var saved = (await Client.GetJsonAsync(Filters)).EnumerateArray().Single(x => x.GetProperty("name").GetString() == "今月");
        Assert.Equal("2", saved.GetProperty("filter").GetProperty("items")[0].GetProperty("values")[0].GetString());
    }

    [Fact]
    public async Task 名前と中身と件数を確かめる()
    {
        await SetupAsync();
        foreach (var body in new[] { Filter(" "), Filter(new string('あ', 101)), Filter("x", "abc"), new { name = "x" } })
        {
            Assert.Equal("validation_failed", await CodeAsync(await SendAsync(HttpMethod.Post, Filters, body)));
        }

        var store = new UserViewStore(() => AppDatabase.Open(App.DataDirectory));
        for (var i = 0; i < 100; i++)
        {
            await store.CreateAsync(new("U1", "s1", UserViewKind.Filter), $"{i}", "{}", Ct);
        }

        Assert.Equal("validation_failed", await CodeAsync(await SendAsync(HttpMethod.Post, Filters, Filter("101件目"))));
    }

    [Fact]
    public async Task 表示設定は一件だけを上書きしていく()
    {
        await SetupAsync();
        Assert.Equal(JsonValueKind.Null, (await Client.GetJsonAsync(Layouts)).GetProperty("current").ValueKind);

        await SendAsync(HttpMethod.Put, $"{Layouts}/current", Layout(100, "ID", "NAME"));
        // 画面にない列は残さず、幅は決まった範囲に収める
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"{Layouts}/current", Layout(99_999, "NAME", "SECRET", "ID"))).StatusCode);

        var current = (await Client.GetJsonAsync(Layouts)).GetProperty("current");
        Assert.Equal(["NAME", "ID"], current.GetProperty("columns").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
        Assert.Equal(1_000, current.GetProperty("columns")[0].GetProperty("width").GetInt32());
        Assert.Equal("desc", current.GetProperty("sort")[0].GetProperty("direction").GetString());
        await using var db = AppDatabase.Open(App.DataDirectory);
        Assert.Single(await db.UserViews.ToListAsync(Ct));
    }

    [Fact]
    public async Task リセットすると名前付きの設定は残る()
    {
        await SetupAsync();
        await SendAsync(HttpMethod.Put, $"{Layouts}/current", Layout(100, "ID"));
        await CreateAsync(Layouts, new { name = "印刷用", layout = Layout(80, "NAME") });

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"{Layouts}/current")).StatusCode);

        var layouts = await Client.GetJsonAsync(Layouts);
        Assert.Equal(JsonValueKind.Null, layouts.GetProperty("current").ValueKind);
        Assert.Equal("印刷用", Assert.Single(layouts.GetProperty("saved").EnumerateArray()).GetProperty("name").GetString());
    }

    [Fact]
    public async Task 閲覧できない画面のものは扱えず_復元したらまた使える()
    {
        await SetupAsync();
        await CreateAsync(Filters, Filter("今月"));
        var permission = new Resource(ResourceType.Screen, "s1").Key;

        await SaveAsync(new SaveConfig(ConfigType.Permissions, permission, new PermissionsConfig([new(U1, Right.View, Effect.Deny)]), 1));
        Assert.Equal(HttpStatusCode.Forbidden, (await Client.GetAsync(Filters, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Put, $"{Layouts}/current", Layout(100, "ID"))).StatusCode);

        await SaveAsync(new DeleteConfig(ConfigType.Permissions, permission, 2), new DeleteConfig(ConfigType.Screen, "s1", 1));
        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync(Filters, Ct)).StatusCode);

        await SaveAsync(new SaveConfig(ConfigType.Screen, "s1", Screen, 0),
            new SaveConfig(ConfigType.Permissions, permission, new PermissionsConfig([new(U1, Right.View, Effect.Allow)]), 0));
        Assert.Single((await Client.GetJsonAsync(Filters)).EnumerateArray());
    }

    [Fact]
    public async Task 段階2のDBを更新しても設定が残る()
    {
        using var temp = new TempDirectory();
        await using (var old = AppDatabase.Open(temp.Path))
        {
            await old.GetService<IMigrator>().MigrateAsync("20261222092442_IconAsset", Ct);
            old.ConfigDocuments.Add(new ConfigDocumentEntity { Type = "Menu", Id = "m", Json = "{\"name\":\"残る\"}", Version = 3 });
            await old.SaveChangesAsync(Ct);
        }

        AppDatabase.Migrate(temp.Path);

        await using var db = AppDatabase.Open(temp.Path);
        Assert.Equal(("m", 3), await db.ConfigDocuments.Select(x => new ValueTuple<string, int>(x.Id, x.Version)).SingleAsync(Ct));
        Assert.Empty(await db.UserViews.ToListAsync(Ct));
    }
}
