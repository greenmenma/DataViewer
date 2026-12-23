using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using DataViewer.Core.Queries;
using DotNet.Testcontainers.Containers;
using Testcontainers.MsSql;
using Testcontainers.Oracle;
using Testcontainers.PostgreSql;

// 3 種類の DB を同時に動かすとメモリが足りなくなるため、1 種類ずつ起動して片付ける
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]

namespace DataViewer.Database.Tests;

public sealed class SqlServerFixture : DatabaseFixture
{
    public override string SlowSql
        => "SELECT MAX(CHECKSUM(a.name, b.name, c.name)) FROM sys.all_columns a CROSS JOIN sys.all_columns b CROSS JOIN sys.all_columns c";

    public override string? RunningSql
        => "SELECT COUNT(*) FROM sys.dm_exec_requests r CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) t WHERE t.text LIKE 'SELECT MAX(CHECKSUM%'";

    protected override string TextType => "NVARCHAR(100)";

    protected override string TextPrefix => "N";

    protected override ColumnTypes Types { get; } = new("decimal", "date", "datetime2", "bit", "nvarchar(100)", "nvarchar(100)");

    protected override string LargeNumbersSql => "SELECT TOP 100000 ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) N FROM sys.all_columns a, sys.all_columns b";

    protected override string Timestamp(string value) => $"'{value}'";

    protected override string Date(string value) => $"'{value}'";

    protected override IContainer Build()
        => new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest")
            .WithPassword(Password)
            .WithCreateParameterModifier(x => x.Platform = "linux/amd64")
            .Build();

    /// <summary>アプリ専用 DB を置くときの接続文字列。</summary>
    public string AppConnectionString(string database)
        => $"Server={Config.Host},{Config.Port};Database={database};User ID=sa;Password={Password};TrustServerCertificate=True";

    protected override ConnectionConfig Describe(IContainer? container)
        => new("t", DatabaseProvider.SqlServer, container!.Hostname, container.GetMappedPublicPort(1433), "master",
            false, true, new("sa", null), null);
}

public class OracleFixture : DatabaseFixture
{
    private const string Running =
        "SELECT COUNT(*) FROM V$SESSION WHERE STATUS = 'ACTIVE' AND SQL_ID IN (SELECT SQL_ID FROM V$SQL WHERE SQL_TEXT LIKE 'SELECT COUNT(*) FROM ALL_OBJECTS a, %')";

    private bool _canSeeSessions;

    public override string SlowSql => "SELECT COUNT(*) FROM ALL_OBJECTS a, ALL_OBJECTS b, ALL_OBJECTS c";

    // セッションの一覧を読む権限がなければ調べない（11g の環境では README の手順で付ける）
    public override string? RunningSql => _canSeeSessions ? Running : null;

    protected override async Task PrepareAsync(IContainer? container)
    {
        if (container is not null)
        {
            await container.ExecAsync(["bash", "-c",
                "printf 'ALTER SESSION SET CONTAINER = FREEPDB1;\nGRANT SELECT ON V_$SESSION TO app;\nGRANT SELECT ON V_$SQL TO app;\n' | sqlplus -s / as sysdba"]);
        }

        try
        {
            await ExecuteAsync(Running);
            _canSeeSessions = true;
        }
        catch (DbException)
        {
            _canSeeSessions = false;
        }
    }

    protected override ColumnTypes Types { get; } = new("NUMBER", "DATE", "TIMESTAMP(9)", "NUMBER(1)", "VARCHAR2(100)", "NVARCHAR2(100)");

    protected override string LargeNumbersSql => "SELECT LEVEL N FROM DUAL CONNECT BY LEVEL <= 100000";

    protected override IContainer? Build()
        => new OracleBuilder("gvenzl/oracle-free:23-slim-faststart")
            .WithUsername("app")
            .WithPassword(Password)
            .Build();

    protected override ConnectionConfig Describe(IContainer? container)
        => new("t", DatabaseProvider.Oracle, container!.Hostname, container.GetMappedPublicPort(1521), "FREEPDB1",
            false, false, new("app", null), null);
}

/// <summary>
/// 最も古い対象である 11g。Apple シリコンの Mac では、x86 を再現する別の環境が要るため、起動は手動で行う（README を参照）。
/// </summary>
public sealed class Oracle11Fixture : OracleFixture
{
    private static readonly string? Target = Environment.GetEnvironmentVariable("ORACLE11G");

    protected override string[] CleanUpSql => ["DROP TABLE APP_USERS", "DROP TABLE FILTER_CASES", "DROP TABLE PAGING_CASES", "DROP TABLE LARGE_CASES"];

    protected override string? Check()
        => Target is null ? "ORACLE11G（例：localhost:15211/XE）が未設定のため、Oracle 11g でのテストは未実施です。" : null;

    protected override IContainer? Build() => null;

    // Apple シリコンでは x86 を再現して動かすため、DB 自体の並べ替えが数倍遅く、アプリ側の時間が分からない
    public override string? TimingUnreliable
        => "Oracle 11g は x86 を再現する環境で動かしているため、時間は記録だけにします（アプリ側の処理は 23ai と同じです）。";

    protected override ConnectionConfig Describe(IContainer? container)
    {
        var parts = Target!.Split(':', '/');
        return new("t", DatabaseProvider.Oracle, parts[0], int.Parse(parts[1]), parts[2], false, false, new("app", null), null);
    }
}

public sealed class PostgreSqlFixture : DatabaseFixture
{
    public override string SlowSql => "SELECT pg_sleep(30)";

    public override string? RunningSql => "SELECT COUNT(*) FROM pg_stat_activity WHERE state = 'active' AND query LIKE 'SELECT pg_sleep%'";

    public override string? WriteThroughFunctionSql => "SELECT write_user()";

    protected override string[] ExtraSql =>
        ["CREATE FUNCTION write_user() RETURNS int LANGUAGE sql AS $$ INSERT INTO APP_USERS VALUES ('U9', 'x', 'x') RETURNING 1 $$"];

    protected override ColumnTypes Types { get; } = new("numeric", "date", "timestamp", "boolean", "varchar(100)", "varchar(100)");

    protected override string LargeNumbersSql => "SELECT generate_series(1, 100000) N";

    protected override string Boolean(bool value) => value ? "TRUE" : "FALSE";

    protected override IContainer Build()
        => new PostgreSqlBuilder("postgres:17-alpine").WithUsername("app").WithPassword(Password).Build();

    protected override ConnectionConfig Describe(IContainer? container)
        => new("t", DatabaseProvider.PostgreSql, container!.Hostname, container.GetMappedPublicPort(5432), "postgres",
            false, false, new("app", null), null);
}

[CollectionDefinition(Name)]
public sealed class SqlServerDatabase : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "SqlServer";
}

[CollectionDefinition(Name)]
public sealed class OracleDatabase : ICollectionFixture<OracleFixture>
{
    public const string Name = "Oracle";
}

[CollectionDefinition(Name)]
public sealed class Oracle11Database : ICollectionFixture<Oracle11Fixture>
{
    public const string Name = "Oracle11";
}

[CollectionDefinition(Name)]
public sealed class PostgreSqlDatabase : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "PostgreSql";
}

[Collection(SqlServerDatabase.Name)]
public sealed class SqlServerTests(SqlServerFixture fixture) : ExternalDatabaseTests(fixture);

[Collection(OracleDatabase.Name)]
public sealed class OracleTests(OracleFixture fixture) : ExternalDatabaseTests(fixture);

[Collection(Oracle11Database.Name)]
public sealed class Oracle11Tests(Oracle11Fixture fixture) : ExternalDatabaseTests(fixture);

[Collection(PostgreSqlDatabase.Name)]
public sealed class PostgreSqlTests(PostgreSqlFixture fixture) : ExternalDatabaseTests(fixture);

public abstract class ExternalDatabaseTests
{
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
        await AssertStoppedAsync();
    }

    /// <summary>待つのをやめただけでなく、DB 側でも止まっている。</summary>
    private async Task AssertStoppedAsync()
    {
        if (_fixture.RunningSql is { } running)
        {
            await Task.Delay(1_500, Ct);
            Assert.Equal("0", (await QueryAsync(running)).Rows[0][0]?.ToString());
        }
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
