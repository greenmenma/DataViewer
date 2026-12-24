using DataViewer.Server.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataViewer.Integration.Tests;

/// <summary>
/// ブラウザーが途中で打ち切った要求は、例外を外へ出さずに静かに終える。
/// VS のデバッグでは、外へ出た TaskCanceledException で毎回止まってしまうため。
/// </summary>
public sealed class RequestAbortedTests
{
    private static Task Run(HttpContext context, RequestDelegate next)
        => RequestAborted.InvokeAsync(context, next, NullLogger.Instance);

    private static DefaultHttpContext Aborted()
    {
        var context = new DefaultHttpContext { RequestAborted = new CancellationToken(canceled: true) };
        context.Request.Path = "/api/session";
        return context;
    }

    [Fact]
    public async Task 処理の途中で打ち切られたら例外を出さず499にする()
    {
        var context = Aborted();

        await Run(context, x => Task.FromCanceled(x.RequestAborted));

        Assert.Equal(499, context.Response.StatusCode);
    }

    [Fact]
    public async Task 本文を読む途中で打ち切られたときの入出力の例外も出さない()
    {
        var context = Aborted();

        await Run(context, _ => throw new IOException("The client reset the request stream."));

        Assert.Equal(499, context.Response.StatusCode);
    }

    [Fact]
    public async Task 打ち切られていなければ例外をそのまま出す()
    {
        var context = Aborted();
        context.RequestAborted = CancellationToken.None;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(context, _ => throw new OperationCanceledException()));
        await Assert.ThrowsAsync<IOException>(() => Run(context, _ => throw new IOException()));
    }

    [Fact]
    public async Task 打ち切られても関係のない例外はそのまま出す()
    {
        var context = Aborted();

        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(context, _ => throw new InvalidOperationException()));
    }
}
