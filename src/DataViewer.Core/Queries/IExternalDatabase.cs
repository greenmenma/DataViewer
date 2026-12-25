using DataViewer.Core.Access;
using DataViewer.Core.Configuration;

namespace DataViewer.Core.Queries;

public sealed record QueryResult(IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows);

/// <summary>外部 DB への接続や問い合わせの失敗。文言に接続文字列とパスワードを含めない。</summary>
public class ExternalDatabaseException(string message) : Exception(message);

/// <summary>SQL で使う本人の情報を取得できていない。空の値で実行すると、誤った結果を正しい結果のように見せてしまう。</summary>
/// <param name="name">パラメーターの名前。</param>
public sealed class UserAttributeUnavailableException(string name) : ExternalDatabaseException(
    $"利用者の{(name.Equals(UserAttributes.Department, StringComparison.OrdinalIgnoreCase) ? "所属名" : "表示名")}を取得できません。しばらくしてから、もう一度お試しください。");

public interface IExternalDatabase
{
    /// <summary>指定した設定の接続先に問い合わせるものを返す。保存する前の接続を確かめるときに使う。</summary>
    IExternalDatabase With(ConfigSnapshot snapshot);

    /// <summary>参照用のアカウントで問い合わせる。10 秒で打ち切る。</summary>
    /// <exception cref="ExternalDatabaseException">接続や問い合わせに失敗した。</exception>
    /// <exception cref="SqlTemplateException">SQL が検査に通らない。</exception>
    Task<QueryResult> QueryAsync(
        string connectionId,
        string sql,
        IReadOnlyDictionary<string, object?> parameters,
        int maxRows,
        CancellationToken ct);

    /// <summary>参照用と更新用のアカウントで接続できるか確かめる。</summary>
    /// <exception cref="ExternalDatabaseException">接続に失敗した。</exception>
    Task TestAsync(ConnectionConfig config, CancellationToken ct);
}
