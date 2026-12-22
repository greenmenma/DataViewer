using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using DataViewer.Core.Queries;
using DotNet.Testcontainers.Containers;
using Testcontainers.MsSql;
using Testcontainers.Oracle;
using Testcontainers.PostgreSql;

namespace DataViewer.Database.Tests;

public sealed class SqlServerFixture : DatabaseFixture
{
    public override string SlowSql
        => "SELECT MAX(CHECKSUM(a.name, b.name, c.name)) FROM sys.all_columns a CROSS JOIN sys.all_columns b CROSS JOIN sys.all_columns c";

    protected override string TextType => "NVARCHAR(100)";

    protected override string TextPrefix => "N";

    protected override IContainer Build()
        => new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest")
            .WithPassword(Password)
            .WithCreateParameterModifier(x => x.Platform = "linux/amd64")
            .Build();

    protected override ConnectionConfig Describe(IContainer container)
        => new("t", DatabaseProvider.SqlServer, container.Hostname, container.GetMappedPublicPort(1433), "master",
            false, true, new("sa", null), null);
}

public sealed class OracleFixture : DatabaseFixture
{
    public override string SlowSql => "SELECT COUNT(*) FROM ALL_OBJECTS a, ALL_OBJECTS b, ALL_OBJECTS c";

    protected override IContainer Build()
        => new OracleBuilder("gvenzl/oracle-free:23-slim-faststart")
            .WithUsername("app")
            .WithPassword(Password)
            .Build();

    protected override ConnectionConfig Describe(IContainer container)
        => new("t", DatabaseProvider.Oracle, container.Hostname, container.GetMappedPublicPort(1521), "FREEPDB1",
            false, false, new("app", null), null);
}

public sealed class PostgreSqlFixture : DatabaseFixture
{
    public override string SlowSql => "SELECT pg_sleep(30)";

    public override string? WriteThroughFunctionSql => "SELECT write_user()";

    protected override string[] ExtraSql =>
        ["CREATE FUNCTION write_user() RETURNS int LANGUAGE sql AS $$ INSERT INTO APP_USERS VALUES ('U9', 'x', 'x') RETURNING 1 $$"];

    protected override IContainer Build()
        => new PostgreSqlBuilder("postgres:17-alpine").WithUsername("app").WithPassword(Password).Build();

    protected override ConnectionConfig Describe(IContainer container)
        => new("t", DatabaseProvider.PostgreSql, container.Hostname, container.GetMappedPublicPort(5432), "postgres",
            false, false, new("app", null), null);
}

[Collection(ExternalDatabaseTests.OneAtATime)]
public sealed class SqlServerTests(SqlServerFixture fixture) : ExternalDatabaseTests(fixture), IClassFixture<SqlServerFixture>;

[Collection(ExternalDatabaseTests.OneAtATime)]
public sealed class OracleTests(OracleFixture fixture) : ExternalDatabaseTests(fixture), IClassFixture<OracleFixture>;

[Collection(ExternalDatabaseTests.OneAtATime)]
public sealed class PostgreSqlTests(PostgreSqlFixture fixture) : ExternalDatabaseTests(fixture), IClassFixture<PostgreSqlFixture>;

public abstract class ExternalDatabaseTests
{
    /// <summary>3 種類の DB を同時に動かすとメモリが足りなくなるため、1 種類ずつ起動して片付ける。</summary>
    public const string OneAtATime = "外部 DB";

    private readonly DatabaseFixture _fixture;

    protected ExternalDatabaseTests(DatabaseFixture fixture)
    {
        _fixture = fixture;
        Assert.SkipWhen(fixture.Unavailable is not null, fixture.Unavailable ?? "");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<QueryResult> QueryAsync(string sql, int maxRows = 100, string userId = "U1")
        => _fixture.CreateDatabase().QueryAsync(
            "c", sql, new Dictionary<string, object?> { ["userId"] = userId, ["department"] = null }, maxRows, Ct);

    [Fact]
    public Task 接続テストに成功する() => _fixture.CreateDatabase().TestAsync(_fixture.Config, Ct);

    [Fact]
    public async Task パラメーターで絞り込み日本語を読める()
    {
        var result = await QueryAsync("SELECT USER_ID, USER_NAME, DEPT FROM APP_USERS WHERE USER_ID = :userId AND :userId IS NOT NULL", userId: "U2");

        Assert.Equal(["USER_ID", "USER_NAME", "DEPT"], result.Columns.Select(x => x.ToUpperInvariant()));
        Assert.Equal(["U2", "髙橋 蓮", null], Assert.Single(result.Rows));
    }

    [Fact]
    public async Task 値がないパラメーターを渡せる()
    {
        var result = await QueryAsync("SELECT USER_ID FROM APP_USERS WHERE DEPT = :department");

        Assert.Empty(result.Rows);
    }

    [Fact]
    public async Task 上限の行数で止める()
        => Assert.Equal(2, (await QueryAsync("SELECT USER_ID FROM APP_USERS", maxRows: 2)).Rows.Count);

    [Fact]
    public async Task パスワードの誤りは理由を返しパスワードを含めない()
    {
        const string wrong = "Wrong-Passw0rd-9";
        var config = _fixture.Config with { Read = _fixture.Account(_fixture.Config.Read!.UserName, wrong) };

        var ex = await Assert.ThrowsAsync<ExternalDatabaseException>(() => _fixture.CreateDatabase().TestAsync(config, Ct));

        Assert.StartsWith("参照用のアカウントで接続できません。", ex.Message);
        Assert.DoesNotContain(wrong, ex.ToString());
    }

    [Fact]
    public async Task 検査をすり抜けても書き込めない()
    {
        if (_fixture.WriteThroughFunctionSql is not { } sql)
        {
            return; // SQL Server と Oracle の関数は、SELECT の中では表を更新できない
        }

        var ex = await Assert.ThrowsAsync<ExternalDatabaseException>(() => QueryAsync(sql));

        Assert.Contains("read-only", ex.Message);
        Assert.Equal(3, (await QueryAsync("SELECT USER_ID FROM APP_USERS")).Rows.Count);
    }

    [Fact]
    public async Task 十秒で打ち切る()
    {
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<ExternalDatabaseException>(() => QueryAsync(_fixture.SlowSql));

        Assert.InRange(watch.Elapsed.TotalSeconds, 8, 13);
    }

    [Fact]
    public async Task 応答しないサーバーへの接続も打ち切る()
    {
        // 接続は受け付けるが、何も返さないサーバー
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var config = _fixture.Config with { Host = "127.0.0.1", Port = ((IPEndPoint)silent.LocalEndpoint).Port };
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<ExternalDatabaseException>(() => _fixture.CreateDatabase().TestAsync(config, Ct));

        Assert.InRange(watch.Elapsed.TotalSeconds, 8, 13);
    }
}
