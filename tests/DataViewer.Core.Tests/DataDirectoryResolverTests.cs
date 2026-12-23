using DataViewer.Infrastructure.Storage;

namespace DataViewer.Core.Tests;

public class DataDirectoryResolverTests
{
    private const string WindowsRoot = @"C:\inetpub\wwwroot\DataViewer";

    private static string Resolve(
        string? dataDirectory = null,
        string contentRoot = WindowsRoot,
        bool isWindows = true,
        bool isAppService = false,
        StorageProvider provider = StorageProvider.Sqlite,
        string? home = null)
        => DataDirectoryResolver.Resolve(
            new StorageOptions { DataDirectory = dataDirectory, Provider = provider },
            contentRoot, isWindows, isWindows ? @"C:\ProgramData" : null, isAppService, home);

    [Theory]
    [InlineData(WindowsRoot, @"C:\ProgramData\DataViewer\DataViewer")]
    [InlineData(@"C:\inetpub\wwwroot\Viewer2\", @"C:\ProgramData\DataViewer\Viewer2")]
    public void Windowsで省略すると発行先の名前ごとの場所になる(string contentRoot, string expected)
        => Assert.Equal(expected, Resolve(contentRoot: contentRoot));

    [Fact]
    public void Windows以外で省略するとApp_Dataになる()
        => Assert.Equal("/work/server/App_Data", Resolve(contentRoot: "/work/server", isWindows: false));

    [Theory]
    [InlineData(@"D:\Data\Viewer", true)]
    [InlineData("/var/dataviewer", false)]
    public void 絶対パスは指定どおり使う(string path, bool isWindows)
        => Assert.Equal(path, Resolve(path, isWindows: isWindows));

    [Theory]
    [InlineData("data", true)]
    [InlineData(@"\data", true)]
    [InlineData("data", false)]
    public void 相対パスは受け付けない(string path, bool isWindows)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Resolve(path, isWindows: isWindows));
        Assert.Contains("Storage:DataDirectory", ex.Message);
    }

    [Theory]
    [InlineData(@"\\server\share")]
    [InlineData("//server/share")]
    public void ネットワーク共有は受け付けない(string path)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Resolve(path));
        Assert.Contains("ネットワーク共有", ex.Message);
    }

    [Fact]
    public void AppServiceではSQLiteを使えない()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Resolve(@"D:\home\data", isAppService: true));
        Assert.Contains("App Service では SQLite を使えません", ex.Message);
    }

    [Fact]
    public void SqlServerなら未対応と言わない()
        => Assert.Equal(@"C:\ProgramData\DataViewer\DataViewer", Resolve(provider: StorageProvider.SqlServer));

    [Fact]
    public void AppServiceでSqlServerならHOMEの下に置く()
        => Assert.Equal(
            @"C:\home\data\DataViewer",
            Resolve(isAppService: true, provider: StorageProvider.SqlServer, home: @"C:\home\"));

    [Fact]
    public void AppServiceでも置き場所を指定すればそれを使う()
        => Assert.Equal(
            @"D:\local\DataViewer",
            Resolve(@"D:\local\DataViewer", isAppService: true, provider: StorageProvider.SqlServer, home: @"C:\home"));

    [Fact]
    public void AppServiceでHOMEが分からなければ指定を求める()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => Resolve(isAppService: true, provider: StorageProvider.SqlServer));
        Assert.Contains("Storage:DataDirectory", ex.Message);
    }
}
