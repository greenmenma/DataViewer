using System.Text.Json;
using DataViewer.Core.Configuration;
using DataViewer.Core.Identity;
using DataViewer.Core.Menus;
using DataViewer.Core.Queries;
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
}
