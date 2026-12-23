namespace DataViewer.Server.Api;

/// <summary>1 件だけの設定。</summary>
public sealed record VersionedValue<T>(T? Value, int Version) where T : class;

/// <summary>一覧の中の設定 1 件。</summary>
public sealed record VersionedItem<T>(string Id, T Value, int Version);

/// <summary>中身を持つ入力。中身が null（{"value":null}）なら、処理の前に 400 にする。</summary>
public interface IValueInput
{
    bool HasValue { get; }
}

public sealed record NewItem<T>(T Value) : IValueInput
{
    bool IValueInput.HasValue => Value is not null;
}

/// <param name="Version">画面を開いたときの版番号。</param>
public sealed record VersionedInput<T>(T Value, int Version) : IValueInput
{
    bool IValueInput.HasValue => Value is not null;
}
