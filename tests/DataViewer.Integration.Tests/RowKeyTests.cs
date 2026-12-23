using System.Net;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Editing;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using DataViewer.Server.Api;
using Microsoft.Extensions.DependencyInjection;

namespace DataViewer.Integration.Tests;

/// <summary>編集の情報と行の印。</summary>
public sealed class RowKeyTests : IDisposable
{
    private const string Url = "/api/screens/s1";

    private static readonly Resource Screen = new(ResourceType.Screen, "s1");

    // 返す列の順：頼んだ列（NAME）、版の列（VER）、キー（ID）
    private readonly FakeScreenDatabase _database = new()
    {
        OnExecute = (_, _) => Task.FromResult(FakeScreenDatabase.Rows(
            ["NAME:nvarchar", "VER:datetime2", "ID:int"], ["あ", "2026-12-01T10:00:00", "7"], ["い", null, "8"])),
    };

    private readonly TestApp _app = TestApp.SignedInAs("U1", "admin", x => x.AddSingleton<IScreenDatabase>(new FakeScreenDatabase()));

    private TestApp? _custom;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _app.Dispose();
        _custom?.Dispose();
    }

    private TestApp App => _custom ??= TestApp.SignedInAs("U1", "admin", x => x.AddSingleton<IScreenDatabase>(_database));

    private static readonly UpdatePlan Plan = new(
        true, new(null, "ORDERS"),
        new Dictionary<string, string> { ["ID"] = "ID", ["NAME"] = "NAME", ["AMOUNT"] = "AMOUNT", ["VER"] = "VER" },
        ["ID", "VER"], [], ["VER"]);

    private static ScreenConfig Config(bool enabled = true, UpdatePlan? plan = null) => new(
        "受注", "/orders", "c", new(SourceMode.Sql, Sql: "SELECT * FROM ORDERS", KeyColumns: ["ID"]),
        [
            new("ID", "番号", ColumnType.Number, "int"),
            new("NAME", "名前", ColumnType.Text, "nvarchar") { Validation = new(Required: true, MaxLength: 20) },
            new("AMOUNT", "金額", ColumnType.Number, "int"),
            new("VER", "更新日時", ColumnType.DateTime, "datetime2"),
        ])
    {
        Edit = new(enabled, AllowInsert: true, AllowDelete: true, VersionColumn: "VER", Plan: plan ?? Plan),
    };

    /// <summary>U1 に閲覧と、指定した権限を与える。</summary>
    private async Task SetUpAsync(ScreenConfig? config = null, Right[]? rights = null, ScreenRestriction? restriction = null)
    {
        var user = new Subject(SubjectType.User, "U1");
        var screen = config ?? Config();
        await App.Services.GetRequiredService<IConfigStore>().ApplyAsync(
        [
            new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig([new AccessRule(user, Effect.Allow)]), 0),
            new SaveConfig(ConfigType.Connection, "c", new ConnectionConfig("基幹DB", DatabaseProvider.SqlServer, "db", null, "D", false, false, new("reader", null), null), 0),
            new SaveConfig(ConfigType.Group, "g", new GroupConfig("派遣", "", [new UserListRule(["U1"])]), 0),
            new SaveConfig(ConfigType.Screen, "s1", restriction is null ? screen : screen with { Restrictions = [restriction] }, 0),
            new SaveConfig(ConfigType.Permissions, Screen.Key, new PermissionsConfig(
                [.. new[] { Right.View }.Concat(rights ?? [Right.Edit, Right.Insert, Right.Delete]).Select(x => new PermissionEntry(user, x, Effect.Allow))]), 0),
        ], "admin", Ct);
    }

    private async Task<System.Text.Json.JsonElement> RowsAsync(HttpClient client)
    {
        var response = await client.SendWithTokenAsync(HttpMethod.Post, $"{Url}/rows",
            new { sort = new[] { new { column = "NAME", direction = "asc" } }, columns = new[] { "NAME" }, offset = 0, limit = 10 });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadJsonAsync();
    }

    [Fact]
    public async Task 編集の権限がなければ行の印も編集の情報も返さない()
    {
        await SetUpAsync(rights: [Right.Export]);
        var client = App.CreateClient();

        var screen = await client.GetJsonAsync(Url);
        var rows = await RowsAsync(client);

        Assert.Equal(System.Text.Json.JsonValueKind.Null, screen.GetProperty("edit").ValueKind);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, rows.GetProperty("rowKeys").ValueKind);
        // 版の列は頼まれていないので、取り出さない
        Assert.DoesNotContain("VER", Assert.Single(_database.Statements).Text);
    }

    [Fact]
    public async Task 編集を許可しない画面と判定できなかった画面では編集の情報を返さない()
    {
        foreach (var config in new[] { Config(enabled: false), Config(plan: Plan with { CanEdit = false }), Config() with { Edit = Config().Edit with { Plan = null } } })
        {
            _custom?.Dispose();
            _custom = null;
            await SetUpAsync(config);

            var screen = await App.CreateClient().GetJsonAsync(Url);

            Assert.Equal(System.Text.Json.JsonValueKind.Null, screen.GetProperty("edit").ValueKind);
        }
    }

    [Fact]
    public async Task 権限に応じた編集の情報を返す()
    {
        await SetUpAsync(rights: [Right.Edit, Right.Delete]);

        var edit = (await App.CreateClient().GetJsonAsync(Url)).GetProperty("edit");

        Assert.True(edit.GetProperty("canEdit").GetBoolean());
        Assert.False(edit.GetProperty("canInsert").GetBoolean());
        Assert.True(edit.GetProperty("canDelete").GetBoolean());
        Assert.Equal(["NAME", "AMOUNT"], edit.GetProperty("editableColumns").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(["ID", "NAME", "AMOUNT"], edit.GetProperty("insertColumns").EnumerateArray().Select(x => x.GetString()));
        var name = edit.GetProperty("validation").GetProperty("NAME");
        Assert.True(name.GetProperty("required").GetBoolean());
        Assert.Equal(20, name.GetProperty("maxLength").GetInt32());
    }

    [Fact]
    public async Task 隠したキーの値が行の印から読めない()
    {
        await SetUpAsync(restriction: new("g", ["ID", "VER"]));
        var client = App.CreateClient();

        var rows = await RowsAsync(client);

        var statement = Assert.Single(_database.Statements);
        Assert.Contains("VER", statement.Text);
        Assert.Equal(["あ"], rows.GetProperty("rows")[0].EnumerateArray().Select(x => x.GetString()));
        var keys = rows.GetProperty("rowKeys").EnumerateArray().Select(x => x.GetString()!).ToList();
        Assert.Equal(2, keys.Count);
        Assert.All(keys, x => Assert.DoesNotContain("2026", x));
        var protector = App.Services.GetRequiredService<RowKeyProtector>();
        var key = protector.Unprotect("U1", "s1", 1, keys[0])!;
        Assert.Equal("7", Assert.Single(key.Keys).Value);
        Assert.Equal(new CursorValue("2026-12-01T10:00:00", "datetime2"), key.Version);
        Assert.Null(protector.Unprotect("U1", "s1", 1, keys[1])!.Version!.Value);
    }

    [Fact]
    public async Task 編集させない列は編集できる列に含めない()
    {
        await SetUpAsync(restriction: new("g", [], ["AMOUNT"]));

        var edit = (await App.CreateClient().GetJsonAsync(Url)).GetProperty("edit");

        Assert.Equal(["NAME"], edit.GetProperty("editableColumns").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(["ID", "NAME"], edit.GetProperty("insertColumns").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public async Task 行の制限があり自動採番の画面では追加できない()
    {
        await SetUpAsync(Config(plan: Plan with { GeneratedColumns = ["ID", "VER"] }), restriction: new("g", [], RowFilterSql: "OWNER = :userId"));

        var edit = (await App.CreateClient().GetJsonAsync(Url)).GetProperty("edit");

        Assert.True(edit.GetProperty("canEdit").GetBoolean());
        Assert.False(edit.GetProperty("canInsert").GetBoolean());
    }

    [Fact]
    public async Task 行の制限がある人はSQLで更新する画面を編集できない()
    {
        var config = Config() with { Edit = Config().Edit with { Mode = UpdateMode.Sql, UpdateSql = "UPDATE ORDERS SET NAME = :NAME WHERE ID = :old_ID" } };
        await SetUpAsync(config, restriction: new("g", [], RowFilterSql: "OWNER = :userId"));

        var screen = await App.CreateClient().GetJsonAsync(Url);

        Assert.Equal(System.Text.Json.JsonValueKind.Null, screen.GetProperty("edit").ValueKind);
    }

    [Fact]
    public void ほかの人と古い版の行の印は使えない()
    {
        var protector = _app.Services.GetRequiredService<RowKeyProtector>();
        var text = protector.Protect("U1", "s1", 3, new RowKey([new("7", "int")], null));

        Assert.NotNull(protector.Unprotect("u1", "s1", 3, text));
        Assert.Null(protector.Unprotect("U2", "s1", 3, text));
        Assert.Null(protector.Unprotect("U1", "s2", 3, text));
        Assert.Null(protector.Unprotect("U1", "s1", 4, text));
        Assert.Null(protector.Unprotect("U1", "s1", 3, text[..^2] + "AA"));
        Assert.Null(protector.Unprotect("U1", "s1", 3, "壊れた文字"));
    }

    [Fact]
    public async Task 行の番号は読み直しても変わらず_行ごとに違う()
    {
        await SetUpAsync();
        var client = App.CreateClient();

        var first = await RowsAsync(client);
        var second = await RowsAsync(client);

        List<string> Ids(System.Text.Json.JsonElement x) => [.. x.GetProperty("rowIds").EnumerateArray().Select(v => v.GetString()!)];
        Assert.Equal(2, Ids(first).Distinct().Count());
        Assert.Equal(Ids(first), Ids(second));
        Assert.NotEqual(first.GetProperty("rowKeys")[0].GetString(), second.GetProperty("rowKeys")[0].GetString());
    }
}
