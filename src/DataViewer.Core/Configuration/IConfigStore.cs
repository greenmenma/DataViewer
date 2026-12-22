using System.Text.Json;
using DataViewer.Core.Settings;

namespace DataViewer.Core.Configuration;

/// <param name="ExpectedVersion">読み込んだときの版番号。新規なら 0。</param>
public abstract record ConfigChange(ConfigType Type, string Id, int ExpectedVersion);

public sealed record SaveConfig(ConfigType Type, string Id, object Value, int ExpectedVersion)
    : ConfigChange(Type, Id, ExpectedVersion)
{
    public ConfigDocument ToDocument(int version)
        => new(Type, Id, JsonSerializer.Serialize(Value, Value.GetType(), ConfigJson.Options), version);
}

public sealed record DeleteConfig(ConfigType Type, string Id, int ExpectedVersion)
    : ConfigChange(Type, Id, ExpectedVersion);

public interface IConfigStore
{
    /// <summary>今の全設定。変更がなければ同じ写しを返す。</summary>
    ValueTask<ConfigSnapshot> GetSnapshotAsync(CancellationToken ct);

    /// <summary>複数の変更をまとめて保存する。1 件でも失敗したら何も変えない。</summary>
    /// <returns>保存した後の写し。</returns>
    /// <exception cref="SettingsConflictException">版番号が現在の値と違う。</exception>
    /// <exception cref="ConfigValidationException">変更後の設定が検査に通らない。</exception>
    Task<ConfigSnapshot> ApplyAsync(IReadOnlyList<ConfigChange> changes, string changedBy, CancellationToken ct);
}

public sealed record ConfigError(string Field, string Message);

/// <summary>設定どうしの関係（参照先の有無、重複、循環など）を、保存する直前に確かめる。</summary>
public interface IConfigValidator
{
    IEnumerable<ConfigError> Validate(ConfigSnapshot after);
}

public sealed class ConfigValidationException(IReadOnlyList<ConfigError> errors)
    : Exception(string.Join(" ", errors.Select(x => x.Message)))
{
    public IReadOnlyList<ConfigError> Errors { get; } = errors;
}
