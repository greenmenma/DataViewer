using System.Data.Common;
using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;

namespace DataViewer.Infrastructure.External;

/// <summary>接続から切断までを受け持ち、制限時間で必ず打ち切る。</summary>
internal static class ConnectionRunner
{
    private static readonly TimeSpan OpenLimit = TimeSpan.FromSeconds(10);

    /// <param name="IsConnected">false なら、接続する前か途中で失敗した。</param>
    public sealed class Failure(string message, bool isConnected, bool isTimeout) : Exception(message)
    {
        public bool IsConnected { get; } = isConnected;

        public bool IsTimeout { get; } = isTimeout;
    }

    public static ConnectionConfig Find(ConfigSnapshot snapshot, string connectionId)
        => snapshot.Find<ConnectionConfig>(ConfigType.Connection, connectionId)?.Value
            ?? throw new ExternalDatabaseException("接続の設定が見つかりません。");

    /// <param name="tryAbandon">待つのをやめるときに呼ぶ。確定を始めた後なら false を返し、結果不明にする。</param>
    /// <exception cref="Failure">失敗した。文言に接続文字列とパスワードを含めない。</exception>
    public static async Task<T> RunAsync<T>(
        ConnectionSecrets secrets,
        ConnectionConfig config,
        ConnectionAccount? account,
        TimeSpan limit,
        Func<DbConnection, SqlDialect, CancellationToken, Task<T>> action,
        CancellationToken ct,
        Func<bool>? tryAbandon = null)
    {
        var password = config.IntegratedSecurity ? "" : secrets.Unprotect(account?.ProtectedPassword);
        var dialect = SqlDialect.For(config.Provider);
        // 打ち切った後も動き続ける処理が参照するため、using で破棄しない
        var total = CancellationTokenSource.CreateLinkedTokenSource(ct);
        total.CancelAfter(limit < OpenLimit ? limit : OpenLimit);
        var token = total.Token;
        var isConnected = false;

        // ドライバーが中止の指示に応じないことがあるため、別に動かして待つ側だけを必ず打ち切る
        var work = Task.Run(async () =>
        {
            await using var connection = dialect.CreateConnection(config, account?.UserName ?? "", password);
            await connection.OpenAsync(token);
            isConnected = true;
            total.CancelAfter(limit);
            return await action(connection, dialect, token);
        }, token);
        try
        {
            return await work.WaitAsync(token);
        }
        catch (Exception ex)
        {
            // 待つのをやめた処理が後で失敗しても、未処理の例外にしない
            _ = work.ContinueWith(x => _ = x.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            // 確定を始めた後に打ち切ったときは、裏で確定が終わることがあるため、取り消したとは言えない（中止でも同じ）
            if (tryAbandon?.Invoke() == false && ex is not CommitUnknownException)
            {
                throw new CommitUnknownException("確定の途中で打ち切りました。");
            }

            ct.ThrowIfCancellationRequested();
            if (ex is CommitUnknownException)
            {
                // 打ち切りや接続の失敗と違い、取り消したとは言えない
                throw;
            }

            if (token.IsCancellationRequested || ex is TimeoutException)
            {
                var seconds = (isConnected || limit < OpenLimit ? limit : OpenLimit).TotalSeconds;
                throw new Failure($"{seconds:0} 秒以内に応答がありませんでした。", isConnected, isTimeout: true);
            }

            // 元の例外は、接続文字列を含むことがあるため引き継がない
            var message = password.Length > 0 ? ex.Message.Replace(password, "***", StringComparison.Ordinal) : ex.Message;
            // 使い回した接続が切れていた場合は、SQL の誤りではない
            throw new Failure($"DB からの応答：{message}", isConnected && ex is not DbException { IsTransient: true }, isTimeout: false);
        }
    }
}
