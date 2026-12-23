using System.Net;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Server.Access;
using Microsoft.Extensions.DependencyInjection;

namespace DataViewer.Integration.Tests;

public class SessionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task 許可された人はセッションを取得できる()
    {
        using var app = TestApp.SignedInAs(@"EXAMPLE\u1001", administrator: "U1001");

        var response = await app.CreateClient().GetAsync("/api/session", Ct);
        var session = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("U1001", session.GetProperty("userId").GetString());
        Assert.Equal("U1001", session.GetProperty("displayName").GetString());
        Assert.Equal("", session.GetProperty("department").GetString());
        Assert.Equal("データビュアー", session.GetProperty("systemName").GetString());
        Assert.True(session.GetProperty("showConfidential").GetBoolean());
        Assert.Equal("Confidential", session.GetProperty("confidentialText").GetString());
        Assert.True(session.GetProperty("isAdministrator").GetBoolean());
        Assert.NotEqual("", session.GetProperty("csrfToken").GetString());
    }

    [Fact]
    public async Task 管理者の指定は大文字小文字を区別しない()
    {
        using var app = TestApp.SignedInAs("U1001", administrator: "u1001");

        Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().GetAsync("/api/session", Ct)).StatusCode);
    }

    [Fact]
    public async Task 例外の詳細を返さない()
    {
        using var app = TestApp.SignedInAs("U1001", administrator: "U1001",
            s => s.AddSingleton<IUserAccessService, ThrowingAccess>());

        var response = await app.CreateClient().GetAsync("/api/session", Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.NotEqual("", (await response.ReadJsonAsync()).GetProperty("traceId").GetString());
        Assert.DoesNotContain(ThrowingAccess.Message, body);
        Assert.DoesNotContain(nameof(ThrowingAccess), body);
    }

    [Fact]
    public async Task 画面に出す問い合わせ番号でログを探せる()
    {
        using var app = TestApp.SignedInAs("U1001", administrator: "U1001",
            s => s.AddSingleton<IUserAccessService, ThrowingAccess>());

        var response = await app.CreateClient().GetAsync("/api/session", Ct);

        var number = (await response.ReadJsonAsync()).GetProperty("traceId").GetString()!;
        Assert.Matches("^[0-9a-f]{8}$", number);
        // 例外の記録は、応答を返した直後に書かれることがあるため、少し待つ
        var log = "";
        for (var i = 0; i < 50 && !log.Contains(ThrowingAccess.Message, StringComparison.Ordinal); i++)
        {
            await Task.Delay(100, Ct);
            log = string.Concat(Directory.GetFiles(Path.Combine(app.DataDirectory, "logs")).Select(ReadShared));
        }

        Assert.Contains($"({number})", log, StringComparison.Ordinal);
        Assert.Contains(ThrowingAccess.Message, log, StringComparison.Ordinal);

        static string ReadShared(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return new StreamReader(stream).ReadToEnd();
        }
    }

    private sealed class ThrowingAccess : IUserAccessService
    {
        public const string Message = "internal-detail";

        public Task<UserAccess> GetAsync(string userId, CancellationToken ct)
            => throw new InvalidOperationException(Message);

        public Task<UserAccess> EvaluateFreshAsync(string userId, ConfigSnapshot snapshot, CancellationToken ct)
            => throw new InvalidOperationException(Message);

        public void Clear()
        {
        }
    }
}
