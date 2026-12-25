using DataViewer.Core.Access;
using DataViewer.Core.Queries;

namespace DataViewer.Core.Screens;

/// <summary>1 人分の、見られる列と行。検索の処理はすべてこれを通す。</summary>
/// <param name="Columns">見られる列だけ。</param>
/// <param name="RowFilters">見られる行の条件。すべてを満たす行だけを見せる。</param>
/// <param name="UserParameters">管理者の SQL で使える、本人の情報。取得に失敗したものは含めない。</param>
/// <param name="ReadOnlyColumns">本人のグループの「編集させない列」をすべて合わせたもの。</param>
public sealed record ScreenView(
    string ScreenId,
    ScreenConfig Config,
    DatabaseProvider Provider,
    IReadOnlyList<ScreenColumn> Columns,
    IReadOnlyList<string> RowFilters,
    IReadOnlyDictionary<string, object?> UserParameters,
    IReadOnlySet<string> ReadOnlyColumns = null!)
{
    public IReadOnlySet<string> ReadOnlyColumns { get; init; } = ReadOnlyColumns ?? new HashSet<string>();

    public ScreenColumn? FindColumn(string name) => Columns.FirstOrDefault(x => x.Name == name);

    /// <exception cref="UserAttributeUnavailableException">取得に失敗した本人の情報を使っている。</exception>
    /// <exception cref="MissingParameterException">値のないパラメーターを使っている。</exception>
    public void EnsureParameters(SqlTemplate template)
    {
        if (template.ParameterNames.FirstOrDefault(IsUnavailable) is { } name)
        {
            throw new UserAttributeUnavailableException(name);
        }

        template.EnsureParameters(UserParameters);
    }

    /// <summary>本人の情報のうち、取得に失敗したものか。</summary>
    public bool IsUnavailable(string parameter)
        => UserAttributes.SqlParameters.Contains(parameter, StringComparer.OrdinalIgnoreCase)
            && !UserParameters.Keys.Contains(parameter, StringComparer.OrdinalIgnoreCase);
}

/// <param name="DbType">DB から返ったときの型の名前。</param>
public sealed record CursorValue(string? Value, string? DbType);

/// <summary>読み終えた最後の行の、並べ替えに使う全列の値。</summary>
public sealed record CursorPosition(IReadOnlyList<CursorValue> Values);
