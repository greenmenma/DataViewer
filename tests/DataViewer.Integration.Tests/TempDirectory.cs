using Microsoft.Data.Sqlite;

namespace DataViewer.Integration.Tests;

/// <summary>テストごとの一時フォルダー。終わったら消す。</summary>
public sealed class TempDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("dataviewer-test-").FullName;

    public void Dispose()
    {
        // WebApplicationFactory は Dispose を 2 回呼ぶことがある
        if (Directory.Exists(Path))
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(Path, recursive: true);
        }
    }
}
