using System.Text;
using DataViewer.Core.Configuration;
using DataViewer.Core.Identity;
using DataViewer.Core.Transfer;
using static DataViewer.Core.Tests.Transfer.TransferTestData;

namespace DataViewer.Core.Tests.Transfer;

public sealed class SettingsPackageJsonTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Write(SettingsPackage package)
    {
        using var stream = new MemoryStream();
        SettingsPackageJson.Write(package, stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static SettingsPackage Read(string json) => SettingsPackageJson.Read(new MemoryStream(Encoding.UTF8.GetBytes(json)));

    private static string Package(string settings)
        => $$"""{ "format": "dataviewer-settings", "formatVersion": 1, "exportedAt": "2026-12-23T00:00:00Z", "exportedBy": "U1", "settings": {{settings}}, "icons": [] }""";

    [Fact]
    public void 書き出した形を読み直せる()
    {
        var snapshot = Snapshot(
            (ConfigType.Menu, "m1", Menu("売上"), 2),
            (ConfigType.AppSetting, "system", SystemOf("受注ビューアー"), 1));
        var icon = new PackagedIcon(Guid.NewGuid(), "箱.png", "image/png", [1, 2, 3]);

        var read = Read(Write(SettingsPackageJson.Create(snapshot, [icon], null, "U1", At)));

        Assert.Equal((SettingsPackage.FormatName, SettingsPackage.CurrentVersion, "U1", At), (read.Format, read.FormatVersion, read.ExportedBy, read.ExportedAt));
        Assert.Equal(["AppSetting:system", "Menu:m1"], read.Settings.Select(x => $"{x.Type}:{x.Id}"));
        Assert.Equal("売上", read.Settings[1].Value.GetProperty("name").GetString());
        Assert.Equal([1, 2, 3], Assert.Single(read.Icons).Data);
        Assert.Null(read.UserViews);
    }

    [Fact]
    public void 同じIDのアイコンが2つあるファイルは形式の誤りにする()
    {
        var id = Guid.NewGuid();
        var json = Package("[]").Replace("\"icons\": []",
            $$"""
            "icons": [{ "id": "{{id}}", "name": "a.png", "contentType": "image/png", "data": "AQID" },
                      { "id": "{{id}}", "name": "b.png", "contentType": "image/png", "data": "AQID" }]
            """, StringComparison.Ordinal);

        var error = Assert.Throws<ImportFormatException>(() => Read(json));
        Assert.Contains("アイコン", error.Message);
    }

    [Fact]
    public void 利用者の条件も読み直せる()
    {
        var view = new PackagedUserView("U1", "s1", "Filter", "今月", "{}");

        var read = Read(Write(SettingsPackageJson.Create(Snapshot(), [], [view], "U1", At)));

        Assert.Equal(view, Assert.Single(read.UserViews!));
    }

    [Fact]
    public void 接続のパスワードと認証の設定は書き出さない()
    {
        var snapshot = Snapshot((ConfigType.Connection, "c1", Connection("db1"), 1)).WithAuthentication();

        var json = Write(SettingsPackageJson.Create(snapshot, [], null, "U1", At));

        Assert.DoesNotContain("protectedPassword", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret-1", json, StringComparison.Ordinal);
        Assert.DoesNotContain(AuthenticationSettings.Key, json, StringComparison.Ordinal);
        Assert.Contains("reader", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("これは JSON ではない", "設定ファイルとして読めませんでした。このシステムで書き出した JSON ファイルを選んでください。")]
    [InlineData("""{ "format": "other", "formatVersion": 1, "settings": [] }""", "このシステムの設定ファイルではありません。「書き出す」で作った .json ファイルを選んでください。")]
    [InlineData("""{ "format": "dataviewer-settings", "formatVersion": 2, "settings": [] }""", "新しい版のアプリで書き出したファイルです。アプリを更新してから取り込んでください。")]
    [InlineData("""{ "format": "dataviewer-settings", "formatVersion": 1 }""", "設定の一覧がありません。ファイルが途中で切れていないか確かめてください。")]
    public void 形式が違うファイルは理由を示して断る(string json, string message)
        => Assert.Equal(message, Assert.Throws<ImportFormatException>(() => Read(json)).Message);

    [Theory]
    [InlineData("""[{ "type": "Foo", "id": "x", "value": {} }]""", "分からない設定の種類があります：Foo")]
    [InlineData("""[{ "type": "1", "id": "x", "value": {} }]""", "分からない設定の種類があります：1")]
    [InlineData("""[{ "type": "Menu", "id": "m1", "value": {} }, { "type": "menu", "id": "m1", "value": {} }]""", "同じ設定が 2 回含まれています：Menu:m1")]
    [InlineData("""[{ "type": "AppSetting", "id": "authentication", "value": {} }]""", "認証の設定は取り込めません。認証は環境ごとに設定してください。")]
    [InlineData("""[{ "type": "Menu", "id": "", "value": {} }]""", "ID のない設定があります。")]
    [InlineData("""[{ "type": "Menu", "id": "m1", "value": 1 }]""", "設定「Menu:m1」の内容が読めません。")]
    [InlineData("""[{ "type": "Menu", "id": "m1", "value": {} }, { "type": "Menu", "id": "M1", "value": {} }]""", "同じ設定が 2 回含まれています：Menu:M1")]
    [InlineData("""[{ "type": "AppSetting", "id": "Authentication", "value": {} }]""", "認証の設定は取り込めません。認証は環境ごとに設定してください。")]
    public void 設定の並びが正しくなければ断る(string settings, string message)
        => Assert.Equal(message, Assert.Throws<ImportFormatException>(() => Read(Package(settings))).Message);

    [Fact]
    public void 長すぎるIDは断る()
    {
        var id = new string('a', 101);

        var ex = Assert.Throws<ImportFormatException>(() => Read(Package($$"""[{ "type": "Menu", "id": "{{id}}", "value": {} }]""")));

        Assert.Equal("ID が長すぎる設定があります（100 文字まで）。", ex.Message);
    }

    [Fact]
    public async Task 旧XMLはまだ取り込めない()
    {
        var ex = await Assert.ThrowsAsync<ImportFormatException>(
            () => new LegacyXmlSettingsImporter().ReadAsync(new MemoryStream("<root />"u8.ToArray()), Ct));

        Assert.Equal("旧システムの設定（XML）は、まだ取り込めません。このシステムで書き出した JSON ファイルを選んでください。", ex.Message);
    }

    [Fact]
    public async Task JSONの変換部品は注記なしで読む()
    {
        var json = Write(SettingsPackageJson.Create(Snapshot((ConfigType.Menu, "m1", Menu("売上"), 1)), [], null, "U1", At));

        var source = await new JsonSettingsImporter().ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(json)), Ct);

        Assert.Equal(("json", 1), (new JsonSettingsImporter().Format, source.Package.Settings.Count));
        Assert.Empty(source.Notes);
    }
}
