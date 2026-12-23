using System.Diagnostics;
using System.Security.Cryptography;
using Serilog.Context;

namespace DataViewer.Server.Hosting;

/// <summary>
/// 画面に出す問い合わせ番号。要求の始まりに 8 文字で決め、同じ要求のログのすべての行にも書く。
/// 利用者が伝えた番号で、管理者がログを探せる。
/// </summary>
public static class InquiryNumber
{
    private const string Key = "DataViewer.InquiryNumber";

    public static string Of(HttpContext context) => context.Items[Key] as string ?? Create();

    /// <summary>トレース ID があればその先頭 8 文字（外の監視の仕組みとも突き合わせられる）、なければ乱数。</summary>
    private static string Create()
        => Activity.Current?.TraceId.ToHexString()[..8] ?? Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));

    /// <summary>
    /// 要求ごとに番号を決め、ログの文脈（Number）に入れる。例外の記録より外側に置く。
    /// トレース（Activity）は監視の設定によって作られないことがあるため、それに頼らない。
    /// </summary>
    public static IApplicationBuilder UseInquiryNumber(this IApplicationBuilder app)
        => app.Use(async (context, next) =>
        {
            var number = Create();
            context.Items[Key] = number;
            using (LogContext.PushProperty("Number", number))
            {
                await next(context);
            }
        });
}
