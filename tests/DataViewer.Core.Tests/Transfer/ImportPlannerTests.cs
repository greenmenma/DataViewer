using DataViewer.Core.Access;
using System.Text.Json;
using DataViewer.Core.Configuration;
using DataViewer.Core.Identity;
using DataViewer.Core.Menus;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using DataViewer.Core.Editing;
using DataViewer.Core.Settings;
using DataViewer.Core.Transfer;
using static DataViewer.Core.Tests.Transfer.TransferTestData;

namespace DataViewer.Core.Tests.Transfer;

public sealed class ImportPlannerTests
{
    private sealed class NoBadName : IConfigValidator
    {
        public IEnumerable<ConfigError> Validate(ConfigSnapshot after)
            => after.All<MenuConfig>(ConfigType.Menu).Values.Any(x => x.Value.Name == "だめ")
                ? [new ConfigError("name", "だめな名前です。")]
                : [];
    }

    private static ConnectionConfig SavedConnection(ImportPlan plan, string id)
        => JsonSerializer.Deserialize<ConnectionConfig>(
            Assert.IsType<SaveConfig>(Assert.Single(plan.Changes, x => x.Id == id)).ToDocument(1).Json, ConfigJson.Options)!;

    [Fact]
    public void ファイルと同じ内容なら変更はない()
    {
        var current = Snapshot((ConfigType.Menu, "m1", Menu("売上"), 3), (ConfigType.Connection, "c1", Connection("db1"), 2));

        var plan = ImportPlanner.Plan(SourceOf(current), current, []);

        Assert.Empty(plan.Changes);
        Assert.Equal(1, plan.Summary.Single(x => x.Type == ConfigType.Menu).Unchanged);
        Assert.Equal(1, plan.Summary.Single(x => x.Type == ConfigType.Connection).Unchanged);
        Assert.All(plan.Summary, x => Assert.Equal(0, x.Added + x.Changed + x.Deleted));
        Assert.Empty(plan.Notes);
        Assert.True(plan.CanApply);
    }

    [Fact]
    public void 追加と変更と削除を数える()
    {
        var file = Snapshot((ConfigType.Menu, "m1", Menu("売上2"), 1), (ConfigType.Menu, "m3", Menu("新しい"), 1));
        var current = Snapshot((ConfigType.Menu, "m1", Menu("売上"), 4), (ConfigType.Menu, "m2", Menu("消える"), 2));

        var plan = ImportPlanner.Plan(SourceOf(file), current, []);

        Assert.Equal(new ImportSummary(ConfigType.Menu, 1, 1, 1, 0), plan.Summary.Single(x => x.Type == ConfigType.Menu));
        Assert.Equal(4, Assert.IsType<SaveConfig>(plan.Changes.Single(x => x.Id == "m1")).ExpectedVersion);
        Assert.Equal(0, Assert.IsType<SaveConfig>(plan.Changes.Single(x => x.Id == "m3")).ExpectedVersion);
        Assert.Equal(new DeleteConfig(ConfigType.Menu, "m2", 2), plan.Changes.Single(x => x.Id == "m2"));
    }

    [Fact]
    public void 同じ接続先の接続はパスワードを引き継ぐ()
    {
        var file = Snapshot((ConfigType.Connection, "c1", Connection("DB1") with { Name = "改名" }, 1));
        var current = Snapshot((ConfigType.Connection, "c1", Connection("db1", "今の暗号"), 5));

        var plan = ImportPlanner.Plan(SourceOf(file), current, []);

        Assert.Equal("今の暗号", SavedConnection(plan, "c1").Read!.ProtectedPassword);
        Assert.Empty(plan.Notes);
    }

    [Fact]
    public void 別の接続先の接続はパスワードを空にする()
    {
        var file = Snapshot(
            (ConfigType.Connection, "c1", Connection("db2"), 1),
            (ConfigType.Connection, "c2", Connection("db3") with { Name = "新しい接続" }, 1));
        var current = Snapshot((ConfigType.Connection, "c1", Connection("db1", "今の暗号"), 5));

        var plan = ImportPlanner.Plan(SourceOf(file), current, []);

        Assert.Null(SavedConnection(plan, "c1").Read!.ProtectedPassword);
        Assert.Null(SavedConnection(plan, "c2").Read!.ProtectedPassword);
        Assert.Equal(
            ["接続「受注DB」：パスワードを入力し直してください。", "接続「新しい接続」：パスワードを入力し直してください。"],
            plan.Notes.Select(x => x.Message));
        Assert.All(plan.Notes, x => Assert.Equal(ImportNoteLevel.Review, x.Level));
    }

    [Fact]
    public void ファイルに書かれたパスワードは使わない()
    {
        var source = SourceOf(Snapshot((ConfigType.Connection, "c1", Connection("db1"), 1)));
        var setting = source.Package.Settings.Single();
        var forged = JsonSerializer.SerializeToElement(Connection("db1", "偽の暗号"), ConfigJson.Options);
        source = source with { Package = source.Package with { Settings = [setting with { Value = forged }] } };

        var plan = ImportPlanner.Plan(source, Snapshot(), []);

        Assert.Null(SavedConnection(plan, "c1").Read!.ProtectedPassword);
    }

    [Fact]
    public void 項目名の大文字小文字を変えてもファイルのパスワードは使わない()
    {
        var setting = SourceOf(Snapshot((ConfigType.Connection, "c1", Connection("db1"), 1))).Package.Settings.Single();
        // 書き出したファイルにはパスワードの項目がないため、大文字の項目名で書き足す
        var json = setting.Value.GetRawText().Replace("\"read\"", "\"Read\"")
            .Replace("\"userName\": \"reader\"", "\"userName\": \"reader\", \"PROTECTEDPASSWORD\": \"偽の暗号\"");
        Assert.Contains("PROTECTEDPASSWORD", json, StringComparison.Ordinal);
        var forged = JsonDocument.Parse(json).RootElement.Clone();
        var source = With(setting with { Value = forged });

        var plan = ImportPlanner.Plan(source, Snapshot(), []);

        Assert.Null(SavedConnection(plan, "c1").Read!.ProtectedPassword);
        Assert.Contains(plan.Notes, x => x.Message.Contains("パスワードを入力し直してください", StringComparison.Ordinal));
    }

    [Fact]
    public void 統合認証の接続はパスワードを求めない()
    {
        var file = Snapshot((ConfigType.Connection, "c1", Connection("db1") with { IntegratedSecurity = true, Read = null }, 1));

        var plan = ImportPlanner.Plan(SourceOf(file), Snapshot(), []);

        Assert.Empty(plan.Notes);
    }

    [Fact]
    public void 認証の設定は変えない()
    {
        var current = Snapshot((ConfigType.Menu, "m1", Menu("売上"), 1)).WithAuthentication();

        var plan = ImportPlanner.Plan(SourceOf(Snapshot()), current, []);

        Assert.DoesNotContain(plan.Changes, x => x.Id == AuthenticationSettings.Key);
        Assert.Single(plan.Changes);
    }

    [Fact]
    public void 内容が読めない設定は反映できない()
    {
        var source = SourceOf(Snapshot((ConfigType.Menu, "m1", Menu("売上"), 1)));
        var broken = JsonSerializer.SerializeToElement(new { name = 1 });
        source = source with { Package = source.Package with { Settings = [source.Package.Settings[0] with { Value = broken }] } };

        var plan = ImportPlanner.Plan(source, Snapshot(), []);

        Assert.False(plan.CanApply);
        Assert.Equal("設定「Menu:m1」の内容が読めません。", Assert.Single(plan.Errors).Message);
    }

    [Fact]
    public void 検査に通らなければ反映できない()
    {
        var plan = ImportPlanner.Plan(SourceOf(Snapshot((ConfigType.Menu, "m1", Menu("だめ"), 1))), Snapshot(), [new NoBadName()]);

        Assert.False(plan.CanApply);
        Assert.Equal("だめな名前です。", Assert.Single(plan.Errors).Message);
    }

    [Fact]
    public void 取り込む前の番号を持つ()
    {
        var current = Snapshot();

        Assert.Equal(current.Revision, ImportPlanner.Plan(SourceOf(current), current, []).BaseRevision);
    }

    [Fact]
    public void 変換部品の注記を引き継ぐ()
    {
        var note = new ImportNote(ImportNoteLevel.Unsupported, "画面「受注」", "印刷の設定は移せません。");

        var plan = ImportPlanner.Plan(SourceOf(Snapshot()) with { Notes = [note] }, Snapshot(), []);

        Assert.Equal([note], plan.Notes);
    }

    private static ScreenConfig ScreenWithPlan()
        => new("受注", "/受注", "c1", new ScreenSource(SourceMode.Table, Table: "ORDERS", KeyColumns: ["ID"]),
            [new ScreenColumn("ID", "ID", ColumnType.Number)],
            Edit: new ScreenEdit(Enabled: true, Plan: new UpdatePlan(true, new TargetTable(null, "ORDERS"), new Dictionary<string, string> { ["ID"] = "ID" }, [], [])));

    private static ImportSource With(params PackagedSetting[] settings)
    {
        var source = SourceOf(Snapshot());
        return source with { Package = source.Package with { Settings = settings } };
    }

    private static PackagedSetting Setting(ConfigType type, string id, object value)
        => new(type, id, JsonSerializer.SerializeToElement(value, ConfigJson.Options));

    [Fact]
    public void 画面で保存するときと同じ入力の検査をする()
    {
        var source = With(Setting(ConfigType.Menu, "m1", Menu("") with { BackColor = "赤" }));

        var plan = ImportPlanner.Plan(source, Snapshot(), []);

        Assert.False(plan.CanApply);
        Assert.Contains(plan.Errors, x => x.Message.StartsWith("メニュー「m1」：", StringComparison.Ordinal));
    }

    [Fact]
    public void システムの設定も範囲を確かめる()
    {
        var source = With(Setting(ConfigType.AppSetting, SystemSettings.Key, new SystemSettings(PrintLimit: int.MaxValue)));

        var plan = ImportPlanner.Plan(source, Snapshot(), []);

        Assert.Contains(plan.Errors, x => x.Message.Contains("印刷の上限", StringComparison.Ordinal));
    }

    [Fact]
    public void システム以外のアプリの設定は取り込まない()
    {
        var source = With(Setting(ConfigType.AppSetting, "other", new SystemSettings()));

        var plan = ImportPlanner.Plan(source, Snapshot(), []);

        Assert.Contains(plan.Errors, x => x.Message == "アプリの設定「other」：このシステムでは使わない設定です。");
    }

    [Fact]
    public void 検索画面の更新方法は取り込まず保存し直すよう知らせる()
    {
        var screen = ScreenWithPlan();
        var source = With(Setting(ConfigType.Connection, "c1", Connection("db1")), Setting(ConfigType.Screen, "s1", screen));

        var plan = ImportPlanner.Plan(source, Snapshot(), []);

        var saved = JsonSerializer.Deserialize<ScreenConfig>(
            Assert.IsType<SaveConfig>(Assert.Single(plan.Changes, x => x.Id == "s1")).ToDocument(1).Json, ConfigJson.Options)!;
        Assert.Null(saved.Edit.Plan);
        Assert.Contains(plan.Notes, x => x.Message == "検索画面「受注」：編集を使うには、接続のパスワードを入力した後、「メニュー」でその検索画面を開いて保存し直してください。");
    }

    [Fact]
    public void 本人を指定したIDはこの環境の変換規則に合わせ変わったことを知らせる()
    {
        var file = Snapshot(
            (ConfigType.AccessRules, AccessRulesConfig.Id, new AccessRulesConfig([
                new(new Subject(SubjectType.Group, "g1"), Effect.Allow),
                new(new Subject(SubjectType.User, @"CORP\tanaka"), Effect.Deny)]), 1),
            (ConfigType.Permissions, "Menu:m1", new PermissionsConfig([new(new Subject(SubjectType.User, @"CORP\tanaka"), Right.View, Effect.Deny)]), 1),
            (ConfigType.Group, "g1", new GroupConfig("営業", "", [new UserListRule([@"CORP\suzuki", "U1"])]), 1));
        var rule = new UserIdRule();

        var plan = ImportPlanner.Plan(SourceOf(file), Snapshot(), [], x => UserIdNormalizer.Normalize(x, rule));

        T Saved<T>(string id) => JsonSerializer.Deserialize<T>(
            Assert.IsType<SaveConfig>(Assert.Single(plan.Changes, x => x.Id == id)).ToDocument(1).Json, ConfigJson.Options)!;
        Assert.Equal("TANAKA", Saved<AccessRulesConfig>(AccessRulesConfig.Id).Rules[1].Subject.Id);
        Assert.Equal("TANAKA", Saved<PermissionsConfig>("Menu:m1").Entries[0].Subject.Id);
        Assert.Equal(["SUZUKI", "U1"], Assert.IsType<UserListRule>(Saved<GroupConfig>("g1").Rules[0]).UserIds);
        var note = Assert.Single(plan.Notes);
        Assert.Equal(ImportNoteLevel.Review, note.Level);
        Assert.Equal(@"本人を指定したユーザー ID を、この環境の変換規則に合わせて変えました（CORP\suzuki → SUZUKI ほか 1 件）。ログイン後のユーザー ID と合っているか、「権限の確認」で確かめてください。", note.Message);
    }

    [Fact]
    public void 引き継ぎのなかった版のファイルは_権限を移してから取り込む()
    {
        var allow = new PermissionsConfig([new(new(SubjectType.User, "U1"), Right.View, Effect.Allow)]);
        var file = Snapshot(
            (ConfigType.Menu, "m1", Menu("売上"), 1),
            (ConfigType.Permissions, "Menu:*", allow, 1));

        var plan = ImportPlanner.Plan(SourceOf(file), Snapshot(), []);

        // 「すべてのメニュー」はなくなり、最上位のメニューに書き写される
        var change = Assert.IsType<SaveConfig>(Assert.Single(plan.Changes, x => x.Type == ConfigType.Permissions));
        Assert.Equal("Menu:m1", change.Id);
        var value = JsonSerializer.Deserialize<PermissionsConfig>(change.ToDocument(1).Json, ConfigJson.Options)!;
        Assert.Equal((false, Effect.Allow), (value.Inherits, Assert.Single(value.Entries).Effect));
    }
}
