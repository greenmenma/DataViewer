using System.Diagnostics;
using Serilog.Core;
using Serilog.Events;

namespace DataViewer.Server.Hosting;

/// <summary>
/// 画面に出す問い合わせ番号。要求ごとのトレース ID の先頭 8 文字で、同じ要求のログのすべての行にも書く。
/// 利用者が伝えた番号で、管理者がログを探せる。
/// </summary>
public static class InquiryNumber
{
    public static string Of(HttpContext context) => Current() ?? context.TraceIdentifier;

    public static string? Current() => Activity.Current?.TraceId.ToHexString()[..8];
}

/// <summary>ログの各行に、問い合わせ番号（Number）を加える。要求の外では加えない。</summary>
public sealed class InquiryNumberEnricher : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        if (InquiryNumber.Current() is { } number)
        {
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("Number", number));
        }
    }
}
