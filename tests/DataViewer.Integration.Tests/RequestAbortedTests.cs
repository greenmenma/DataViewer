using System.Security.Claims;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Server.Access;
using DataViewer.Server.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataViewer.Integration.Tests;

/// <summary>
/// ブラウザーが途中で打ち切った要求は、例外を外へ出さずに静かに終える。
/// VS のデバッグでは、外へ出た TaskCanceledException で毎回止まってしまうため。
/// </summary>
public sealed class RequestAbortedTests
{
    private static AccessGate Gate(RequestDelegate next)
        => new(next, new AccessLogger(() => throw new InvalidOperationException(), TimeProvider.System, NullLogger<AccessLogger>.Instance));

    private static HttpContext Aborted()
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "U1")], "Test")),
            RequestAborted = new CancellationToken(canceled: true),
        };
        context.Request.Path = "/api/session";
        return context;
    }

    [Fact]
    public async Task 権限の判定の途中で打ち切られても例外を出さない()
    {
        var context = Aborted();

        await Gate(_ => Task.CompletedTask).InvokeAsync(context, new User(), new Canceling(), NullLogger<AccessGate>.Instance);
    }

    [Fact]
    public async Task 処理の途中で打ち切られても例外を出さない()
    {
        var context = Aborted();

        await Gate(x => Task.FromCanceled(x.RequestAborted))
            .InvokeAsync(context, new User(), new Allowing(), NullLogger<AccessGate>.Instance);
    }

    [Fact]
    public async Task 打ち切られていなければ例外をそのまま出す()
    {
        var context = Aborted();
        context.RequestAborted = CancellationToken.None;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Gate(_ => throw new OperationCanceledException())
            .InvokeAsync(context, new User(), new Allowing(), NullLogger<AccessGate>.Instance));
    }

    private sealed class User : ICurrentUser
    {
        public string UserId => "U1";
    }

    private sealed class Canceling : IUserAccessService
    {
        public Task<UserAccess> GetAsync(string userId, CancellationToken ct) => Task.FromCanceled<UserAccess>(ct);

        public Task<UserAccess> EvaluateFreshAsync(string userId, ConfigSnapshot snapshot, CancellationToken ct)
            => Task.FromCanceled<UserAccess>(ct);

        public void Clear()
        {
        }
    }

    private sealed class Allowing : IUserAccessService
    {
        public Task<UserAccess> GetAsync(string userId, CancellationToken ct)
            => EvaluateFreshAsync(userId, ConfigSnapshot.Empty.With([new SaveConfig(ConfigType.AccessRules, AccessRulesConfig.Id,
                new AccessRulesConfig([new(new Subject(SubjectType.User, userId), Effect.Allow)]), 0)]), ct);

        public Task<UserAccess> EvaluateFreshAsync(string userId, ConfigSnapshot snapshot, CancellationToken ct)
            => Task.FromResult(new UserAccess(UserProfileLoader.Combine(userId, []), [], snapshot, false));

        public void Clear()
        {
        }
    }
}
