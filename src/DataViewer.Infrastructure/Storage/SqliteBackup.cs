using System.Globalization;
using Microsoft.Data.Sqlite;

namespace DataViewer.Infrastructure.Storage;

/// <summary>自動バックアップの設定。場所は Backup。</summary>
public sealed class BackupOptions
{
    public const string Section = "Backup";

    public const int MaxGenerations = 365;

    public bool Enabled { get; set; } = true;

    /// <summary>残す日数（1〜365）。</summary>
    public int Generations { get; set; } = 14;
}

/// <summary>バックアップ 1 日分。</summary>
public sealed record BackupEntry(string Name, DateTimeOffset CreatedAt, long SizeBytes);

/// <summary>
/// アプリ専用 DB と暗号化の鍵を、データの置き場所の backups/{yyyyMMdd} に写す。
/// SQL Server の DB は SQL Server のバックアップに任せ、鍵だけを写す。
/// </summary>
public static class SqliteBackup
{
    private const string DirectoryName = "backups";
    private const string DayFormat = "yyyyMMdd";
    private const string TempSuffix = ".tmp";

    /// <returns>作ったか。その日の分がすでにあれば作らない。</returns>
    public static async Task<bool> CreateAsync(StorageTarget target, DateOnly day, CancellationToken ct)
    {
        var root = Path.Combine(target.DataDirectory, DirectoryName);
        var name = day.ToString(DayFormat, CultureInfo.InvariantCulture);
        var final = Path.Combine(root, name);
        if (Directory.Exists(final))
        {
            return false;
        }

        // 作り終えてから名前を変え、途中で止まった写しを世代に数えないようにする
        var temp = final + TempSuffix;
        if (Directory.Exists(temp))
        {
            Directory.Delete(temp, recursive: true);
        }

        Directory.CreateDirectory(temp);
        if (target.Provider == StorageProvider.Sqlite)
        {
            await CopyDatabaseAsync(target.DataDirectory, temp, ct);
        }

        CopyDirectory(Path.Combine(target.DataDirectory, "keys"), Path.Combine(temp, "keys"));
        Directory.Move(temp, final);
        return true;
    }

    /// <summary>新しいものから数えて generations 日分を残し、それより古いものを消す。</summary>
    public static void Prune(string dataDirectory, int generations)
    {
        var root = Path.Combine(dataDirectory, DirectoryName);
        if (!Directory.Exists(root))
        {
            return;
        }

        foreach (var old in Days(root).Skip(generations))
        {
            Directory.Delete(old.FullName, recursive: true);
        }

        // 作りかけのまま残ったもの。今まさに作っているものは消さない
        foreach (var temp in new DirectoryInfo(root).EnumerateDirectories("*" + TempSuffix))
        {
            if (IsDay(temp.Name[..^TempSuffix.Length]) && temp.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1))
            {
                temp.Delete(recursive: true);
            }
        }
    }

    /// <summary>新しい順。</summary>
    public static IReadOnlyList<BackupEntry> List(string dataDirectory)
    {
        var root = Path.Combine(dataDirectory, DirectoryName);
        return Directory.Exists(root)
            ? [.. Days(root).Select(x => new BackupEntry(
                x.Name,
                new DateTimeOffset(x.CreationTimeUtc, TimeSpan.Zero),
                x.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)))]
            : [];
    }

    private static IEnumerable<DirectoryInfo> Days(string root)
        => new DirectoryInfo(root).EnumerateDirectories()
            .Where(x => IsDay(x.Name))
            .OrderByDescending(x => x.Name, StringComparer.Ordinal);

    private static bool IsDay(string name)
        => name.Length == DayFormat.Length
            && DateOnly.TryParseExact(name, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private static async Task CopyDatabaseAsync(string dataDirectory, string destinationDirectory, CancellationToken ct)
    {
        var source = Path.Combine(dataDirectory, AppDatabase.FileName);
        if (!File.Exists(source))
        {
            return;
        }

        // 書き込み中でも、SQLite がある時点の整った内容を写す
        await using var from = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = source, Mode = SqliteOpenMode.ReadOnly, DefaultTimeout = 30,
        }.ConnectionString);
        // 名前を変える前にファイルを確実に閉じるため、使い回さない
        await using var to = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(destinationDirectory, AppDatabase.FileName), Pooling = false,
        }.ConnectionString);
        await from.OpenAsync(ct);
        await to.OpenAsync(ct);
        from.BackupDatabase(to);
    }

    private static void CopyDirectory(string source, string destination)
    {
        if (!Directory.Exists(source))
        {
            return;
        }

        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        }

        foreach (var child in Directory.EnumerateDirectories(source))
        {
            CopyDirectory(child, Path.Combine(destination, Path.GetFileName(child)));
        }
    }
}
