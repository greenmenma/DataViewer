using System.Net;
using System.Text.Json;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Editing;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using DataViewer.Infrastructure.Storage;
using DataViewer.Server.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DataViewer.Integration.Tests;

/// <summary>変更の保存の API。DB への書き込みは代用品で確かめる（実物は Database.Tests）。</summary>
public sealed class ChangesApiTests : IDisposable
{
    private const string Url = "/api/screens/s1";

    private static readonly Resource Screen = new(ResourceType.Screen, "s1");

    private readonly FakeScreenWriter _writer = new();

    private readonly TestApp _app;

    public ChangesApiTests() => _app = TestApp.SignedInAs("U1", "admin", x =>
    {
        x.AddSingleton<IScreenDatabase>(new FakeScreenDatabase());
        x.AddSingleton<IScreenWriter>(_writer);
    });

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _app.Dispose();

    private static readonly UpdatePlan Plan = new(
        true, new(null, "ORDERS"),
        new Dictionary<string, string> { ["ID"] = "ID", ["NAME"] = "NAME", ["AMOUNT"] = "AMOUNT" },
        ["ID"], []);

    private static ScreenConfig Config(bool logValues = false) => new(
        "受注", "/orders", "c", new(SourceMode.Sql, Sql: "SELECT * FROM ORDERS", KeyColumns: ["ID"]),
        [
            new("ID", "番号", ColumnType.Number, "int"),
            new("NAME", "名前", ColumnType.Text, "nvarchar") { Validation = new(Required: true) },
            new("AMOUNT", "金額", ColumnType.Number, "int"),
        ])
    {
        Edit = new(true, AllowInsert: true, AllowDelete: true, LogValues: logValues, Plan: Plan),
    };

    private async Task SetUpAsync(Right[]? rights = null, ScreenConfig? config = null, ScreenRestriction? restriction = null)
    {
        var user = new Subject(SubjectType.User, "U1");
        var screen = config ?? Config();
        await _app.Services.GetRequiredService<IConfigStore>().ApplyAsync(
        [
            new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig([new AccessRule(user, Effect.Allow)]), 0),
            new SaveConfig(ConfigType.Connection, "c", new ConnectionConfig("基幹DB", DatabaseProvider.SqlServer, "db", null, "D", false, false, new("reader", null), null), 0),
            new SaveConfig(ConfigType.Group, "g", new GroupConfig("派遣", "", [new UserListRule(["U1"])]), 0),
            new SaveConfig(ConfigType.Screen, "s1", restriction is null ? screen : screen with { Restrictions = [restriction] }, 0),
            new SaveConfig(ConfigType.Permissions, Screen.Key, new PermissionsConfig(
                [.. new[] { Right.View }.Concat(rights ?? [Right.Edit, Right.Insert, Right.Delete]).Select(x => new PermissionEntry(user, x, Effect.Allow))]), 0),
        ], "admin", Ct);
    }

    private string KeyOf(string id, int version = 1)
        => _app.Services.GetRequiredService<RowKeyProtector>().Protect("U1", "s1", version, new RowKey([new(id, "int")], null));

    private object Update(string clientId, string id, string column, string? value, string? original)
        => new { clientId, rowKey = KeyOf(id), values = new Dictionary<string, string?> { [column] = value }, original = new Dictionary<string, string?> { [column] = original } };

    private static Dictionary<string, string?> Map(params (string Column, string? Value)[] values) => values.ToDictionary(x => x.Column, x => x.Value);

    private object Delete(string clientId, string id)
        => new { clientId, rowKey = KeyOf(id), values = new { }, original = new { } };

    private static object Insert(string clientId, params (string Column, string? Value)[] values)
        => new { clientId, values = values.ToDictionary(x => x.Column, x => x.Value), original = new { } };

    private Task<HttpResponseMessage> SaveAsync(object[]? inserts = null, object[]? updates = null, object[]? deletes = null)
        => _app.CreateClient().SendWithTokenAsync(HttpMethod.Post, $"{Url}/changes",
            new { inserts = inserts ?? [], updates = updates ?? [], deletes = deletes ?? [] });

    private async Task<List<DataChangeLogEntity>> LogsAsync()
    {
        await using var db = _app.Services.GetRequiredService<Func<AppDbContext>>()();
        return await db.DataChangeLogs.AsNoTracking().OrderBy(x => x.Action).ToListAsync(Ct);
    }

    [Fact]
    public async Task 権限のない操作は一件も実行しない()
    {
        await SetUpAsync([]);
        foreach (var response in new[]
        {
            await SaveAsync(updates: [Update("r1", "7", "NAME", "a", "b")]),
            await SaveAsync(inserts: [Insert("n1", ("ID", "9"), ("NAME", "a"))]),
            await SaveAsync(deletes: [Delete("d1", "7")]),
        })
        {
            Assert.Equal((HttpStatusCode.Forbidden, "permission_denied"), (response.StatusCode, (await response.ReadJsonAsync()).GetProperty("code").GetString()));
        }

        Assert.Empty(_writer.Calls);
    }

    [Fact]
    public async Task 変更の権限だけでは追加と削除をできない()
    {
        await SetUpAsync([Right.Edit]);

        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(updates: [Update("r1", "7", "NAME", "a", "b")])).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SaveAsync(updates: [Update("r1", "7", "NAME", "a", "b")], deletes: [Delete("d1", "8")])).StatusCode);
        Assert.Single(_writer.Calls);
    }

    [Fact]
    public async Task 入力エラーがあればDBに接続しない()
    {
        await SetUpAsync();

        var response = await SaveAsync(updates: [Update("r1", "7", "NAME", "", "b"), Update("r2", "8", "SECRET", "x", "y")]);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("validation_failed", body.GetProperty("code").GetString());
        Assert.Equal(
            ["r1/NAME/入力してください。", "r2/SECRET/この列は編集できません。"],
            body.GetProperty("errors").EnumerateArray().Select(x => $"{x.GetProperty("clientId")}/{x.GetProperty("column")}/{x.GetProperty("message")}"));
        Assert.Empty(_writer.Calls);
        Assert.Empty(await LogsAsync());
    }

    [Fact]
    public async Task 書き換えた行の印は使えない()
    {
        await SetUpAsync();
        var forged = new { clientId = "r1", rowKey = KeyOf("7")[..^4] + "AAAA", values = Map(("NAME", "a")), original = Map(("NAME", "b")) };
        var old = new { clientId = "r1", rowKey = KeyOf("7", version: 0), values = Map(("NAME", "a")), original = Map(("NAME", "b")) };

        foreach (var row in new object[] { forged, old })
        {
            var response = await SaveAsync(updates: [row]);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("screen_changed", (await response.ReadJsonAsync()).GetProperty("code").GetString());
        }

        Assert.Empty(_writer.Calls);
    }

    [Fact]
    public async Task 削除と変更と追加の順に手順を作り_変更は保存後の値を返す()
    {
        await SetUpAsync();
        _writer.OnSave = steps => Task.FromResult(new WriteResult(true, [.. steps.Select(x =>
            new StepResult(x.ClientId, ChangeOutcome.Saved, Saved: x.ReadAfter is null ? null : ["7", "新", "10"]))]));

        var response = await SaveAsync([Insert("n1", ("ID", "9"), ("NAME", "追"))], [Update("r1", "7", "NAME", "新", "旧")], [Delete("d1", "8")]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var steps = Assert.Single(_writer.Calls);
        Assert.Equal(["d1", "r1", "n1"], steps.Select(x => x.ClientId));
        Assert.StartsWith("DELETE FROM [ORDERS]", steps[0].Statement.Text);
        Assert.StartsWith("UPDATE [ORDERS] SET [NAME] = @v0", steps[1].Statement.Text);
        Assert.StartsWith("INSERT INTO [ORDERS]", steps[2].Statement.Text);
        // 行の制限がなければ、範囲の確認はしない
        Assert.All(steps, x => Assert.Null(x.CheckBefore));
        var body = await response.ReadJsonAsync();
        Assert.True(body.GetProperty("reload").GetBoolean());
        var saved = body.GetProperty("rows").EnumerateArray().Single(x => x.GetProperty("clientId").GetString() == "r1");
        Assert.Equal("新", saved.GetProperty("values").GetProperty("NAME").GetString());
    }

    [Fact]
    public async Task 版の列を使う画面は_変更だけでも読み直しを求める()
    {
        // 保存すると版の列が変わり、手元の行の印が古くなるため
        var config = Config();
        await SetUpAsync(config: config with { Edit = config.Edit with { VersionColumn = "AMOUNT" } });
        var key = _app.Services.GetRequiredService<RowKeyProtector>().Protect("U1", "s1", 1, new RowKey([new("7", "int")], new("3", "int")));

        var response = await SaveAsync(updates: [new { clientId = "r1", rowKey = key, values = Map(("NAME", "新")), original = Map(("NAME", "旧")) }]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await response.ReadJsonAsync()).GetProperty("reload").GetBoolean());
    }

    [Fact]
    public async Task 行の制限がある人の変更は前後で範囲を確かめる()
    {
        await SetUpAsync(restriction: new("g", [], RowFilterSql: "OWNER = :userId"));

        await SaveAsync(updates: [Update("r1", "7", "NAME", "新", "旧")], deletes: [Delete("d1", "8")]);

        var steps = Assert.Single(_writer.Calls);
        Assert.Contains("OWNER = @userId", steps[0].CheckBefore!.Text);
        Assert.Null(steps[0].CheckAfter);
        Assert.Contains("OWNER = @userId", steps[1].CheckBefore!.Text);
        Assert.Contains("OWNER = @userId", steps[1].CheckAfter!.Text);
    }

    [Fact]
    public async Task 競合した行は相手の値と自分の値を並べて返す()
    {
        await SetUpAsync();
        _writer.OnSave = steps => Task.FromResult(new WriteResult(false,
        [
            new("r1", ChangeOutcome.Conflict, "ほかの人が変更しました。", ["相手"]),
            new("r2", ChangeOutcome.Deleted, "ほかの人が削除しました。"),
        ]));

        var response = await SaveAsync(updates: [Update("r1", "7", "NAME", "自分", "元"), Update("r2", "8", "NAME", "x", "y")]);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("conflict", body.GetProperty("code").GetString());
        var rows = body.GetProperty("rows");
        Assert.Equal("conflict", rows[0].GetProperty("outcome").GetString());
        var column = Assert.Single(rows[0].GetProperty("conflicts").EnumerateArray());
        Assert.Equal(("NAME", "元", "相手", "自分"),
            (column.GetProperty("name").GetString(), column.GetProperty("original").GetString(), column.GetProperty("current").GetString(), column.GetProperty("yours").GetString()));
        Assert.Equal("deleted", rows[1].GetProperty("outcome").GetString());
        Assert.All(await LogsAsync(), x => Assert.Equal("Failed", x.Result));
    }

    [Fact]
    public async Task DBの失敗は問い合わせ番号だけを示し原文を返さない()
    {
        await SetUpAsync();
        _writer.OnSave = _ => Task.FromResult(new WriteResult(false, [new("n1", ChangeOutcome.Failed, "保存できませんでした。", Detail: "ORA-00001: unique constraint (APP.PK_ORDERS) violated")]));

        var response = await SaveAsync(inserts: [Insert("n1", ("ID", "9"), ("NAME", "a"))]);

        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.DoesNotContain("ORA-", text);
        Assert.Contains("問い合わせ番号", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 変更の記録に値を残すかは画面の設定に従う(bool logValues)
    {
        await SetUpAsync(config: Config(logValues));

        await SaveAsync(updates: [Update("r1", "7", "NAME", "新しい名前", "古い名前")]);

        var log = Assert.Single(await LogsAsync());
        Assert.Equal(("U1", "s1", "Update", "Succeeded"), (log.UserId, log.ScreenId, log.Action, log.Result));
        Assert.Contains("\"7\"", log.RowKeyJson);
        Assert.Contains("NAME", log.ChangesJson);
        Assert.Equal(logValues, log.ChangesJson.Contains("新しい名前", StringComparison.Ordinal));
        Assert.Equal(logValues, log.ChangesJson.Contains("古い名前", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 一覧の中のnullは無視する()
    {
        await SetUpAsync();

        var response = await SaveAsync(updates: [null!]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task 結果の分からない記録は結果不明と表示する()
    {
        await SetUpAsync();
        _writer.OnSave = _ => throw new CommitUnknownException("接続が切れました");

        var response = await SaveAsync(updates: [Update("r1", "7", "NAME", "a", "b")]);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("保存できたかどうか分かりません", text);
        // 画面がもう一度そのまま送らないよう、ほかの失敗と見分けられるコードにする
        Assert.Contains("\"code\":\"commit_unknown\"", text);
        Assert.Equal("Pending", Assert.Single(await LogsAsync()).Result);
        var admin = _app.CreateClient();
        admin.DefaultRequestHeaders.Add("Cookie", "DataViewer.DevelopmentUser=admin");
        var list = await admin.GetJsonAsync("/api/admin/data-changes");
        var item = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal(("unknown", "update", "受注"), (item.GetProperty("result").GetString(), item.GetProperty("action").GetString(), item.GetProperty("screenName").GetString()));
    }

    [Fact]
    public async Task 見せない列を使う更新用SQLの画面は編集させない()
    {
        var config = Config() with
        {
            Edit = Config().Edit with { Mode = UpdateMode.Sql, UpdateSql = "UPDATE ORDERS SET NAME = :NAME, AMOUNT = :AMOUNT WHERE ID = :old_ID" },
        };
        await SetUpAsync(config: config, restriction: new("g", ["AMOUNT"]));

        Assert.Equal(JsonValueKind.Null, (await _app.CreateClient().GetJsonAsync(Url)).GetProperty("edit").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, (await SaveAsync(updates: [Update("r1", "7", "NAME", "a", "b")])).StatusCode);
    }

    [Fact]
    public async Task SQLで更新する画面は見えるすべての列の元の値を受け付ける()
    {
        var config = Config() with
        {
            Edit = Config().Edit with { Mode = UpdateMode.Sql, UpdateSql = "UPDATE ORDERS SET NAME = :NAME, AMOUNT = :AMOUNT WHERE ID = :old_ID" },
        };
        await SetUpAsync(config: config);
        var row = new { clientId = "r1", rowKey = KeyOf("7"), values = Map(("NAME", "新")), original = Map(("NAME", "旧"), ("AMOUNT", "5")) };

        var response = await SaveAsync(updates: [row]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var step = Assert.Single(Assert.Single(_writer.Calls));
        Assert.Equal(["新", "5", "7"], step.Statement.Parameters.Select(x => x.Value));
        Assert.Equal("sql", (await _app.CreateClient().GetJsonAsync(Url)).GetProperty("edit").GetProperty("mode").GetString());
    }

    [Fact]
    public async Task 同じ行を別の名前で送ると重複として止める()
    {
        await SetUpAsync();

        var response = await SaveAsync(updates: [Update("r1", "7", "NAME", "a", "b")], deletes: [Delete("r2", "7")]);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("同じ行が重複しています。", await response.Content.ReadAsStringAsync(Ct));
        Assert.Empty(_writer.Calls);
    }

    [Fact]
    public async Task 行の名前が重複していれば止める()
    {
        await SetUpAsync();

        var response = await SaveAsync(inserts: [Insert("x", ("ID", "9"), ("NAME", "a"))], updates: [Update("x", "7", "NAME", "a", "b")]);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Empty(_writer.Calls);
    }

    [Fact]
    public async Task 編集させない列を更新用SQLが使う人には_SQLの画面を編集させない()
    {
        var config = Config() with
        {
            Edit = Config().Edit with { Mode = UpdateMode.Sql, UpdateSql = "UPDATE ORDERS SET NAME = :NAME, AMOUNT = :AMOUNT WHERE ID = :old_ID" },
        };
        await SetUpAsync(config: config, restriction: new("g", [], ["AMOUNT"]));
        var row = new { clientId = "r1", rowKey = KeyOf("7"), values = Map(("NAME", "新")), original = Map(("NAME", "旧"), ("AMOUNT", "999")) };

        var response = await SaveAsync(updates: [row]);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_writer.Calls);
    }

    private static readonly UpdatePlan VersionPlan = Plan with
    {
        ColumnMap = new Dictionary<string, string> { ["ID"] = "ID", ["NAME"] = "NAME", ["AMOUNT"] = "AMOUNT", ["VER"] = "VER" },
        ReadOnlyColumns = ["ID", "VER"],
    };

    private static ScreenConfig VersionConfig() => Config() with
    {
        Columns = [.. Config().Columns, new("VER", "版", ColumnType.Number, "int")],
        Edit = Config().Edit with { VersionColumn = "VER", Plan = VersionPlan },
    };

    [Fact]
    public async Task 版の列で競合した行には今の版の行の印を返す()
    {
        await SetUpAsync(config: VersionConfig());
        var protector = _app.Services.GetRequiredService<RowKeyProtector>();
        var key = protector.Protect("U1", "s1", 1, new RowKey([new("7", "int")], new("1", "int")));
        _writer.OnSave = steps => Task.FromResult(new WriteResult(false, [new("r1", ChangeOutcome.Conflict, "ほかの人が変更しました。", ["相手", "2"])]));

        var response = await SaveAsync(updates: [new { clientId = "r1", rowKey = key, values = Map(("NAME", "自分")), original = Map(("NAME", "元")) }]);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("VER", Assert.Single(Assert.Single(_writer.Calls)).ReadCurrent!.Text);
        var row = (await response.ReadJsonAsync()).GetProperty("rows")[0];
        Assert.Single(row.GetProperty("conflicts").EnumerateArray());
        var renewed = protector.Unprotect("U1", "s1", 1, row.GetProperty("rowKey").GetString()!)!;
        Assert.Equal(("7", "2"), (renewed.Keys[0].Value, renewed.Version!.Value));
    }

    [Fact]
    public async Task 版の列がない画面の削除は元の値で競合を確かめる()
    {
        await SetUpAsync();
        var row = new { clientId = "d1", rowKey = KeyOf("7"), values = new { }, original = Map(("NAME", "元")) };

        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(deletes: [row])).StatusCode);
        var step = Assert.Single(Assert.Single(_writer.Calls));
        Assert.Contains("NAME", step.Statement.Text);
        Assert.Contains("元", step.Statement.Parameters.Select(x => x.Value));

        _writer.OnSave = steps => Task.FromResult(new WriteResult(false, [new("d1", ChangeOutcome.Conflict, "ほかの人が変更しました。", ["相手"])]));
        var response = await SaveAsync(deletes: [row]);

        var column = Assert.Single((await response.ReadJsonAsync()).GetProperty("rows")[0].GetProperty("conflicts").EnumerateArray());
        Assert.Equal(("NAME", "元", "相手"), (column.GetProperty("name").GetString(), column.GetProperty("original").GetString(), column.GetProperty("current").GetString()));
        Assert.Equal(JsonValueKind.Null, column.GetProperty("yours").ValueKind);
    }

    [Fact]
    public async Task 何も入力していない追加の行は止める()
    {
        await SetUpAsync(config: Config() with { Edit = Config().Edit with { Plan = Plan with { GeneratedColumns = ["ID"] } } });

        var response = await SaveAsync(inserts: [Insert("n1", ("NAME", null))]);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("値を入力してください。", await response.Content.ReadAsStringAsync(Ct));
        Assert.Empty(_writer.Calls);
    }

    [Fact]
    public async Task 行の制限がある人の削除は_確かめる前に行をロックする()
    {
        await SetUpAsync(restriction: new("g", [], RowFilterSql: "OWNER = :userId"));

        await SaveAsync(deletes: [Delete("d1", "7")]);

        var step = Assert.Single(Assert.Single(_writer.Calls));
        Assert.Contains("UPDLOCK", step.Lock!.Text);
        Assert.Contains("ID", step.Lock.Text);
    }
}
