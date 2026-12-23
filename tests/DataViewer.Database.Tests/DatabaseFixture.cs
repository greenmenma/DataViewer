using System.Data.Common;
using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;
using DataViewer.Infrastructure.External;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataViewer.Database.Tests;

/// <summary>実物の DB をコンテナーで 1 つ起動し、テスト用の表を作る。</summary>
public abstract class DatabaseFixture : IAsyncLifetime
{
    protected const string Password = "Test-Passw0rd-7";

    private readonly ConnectionSecrets _secrets = new(new EphemeralDataProtectionProvider());
    private IContainer? _container;

    /// <summary>コンテナーを使えない理由。使えるなら null。</summary>
    public string? Unavailable { get; private set; }

    public ConnectionConfig Config { get; private set; } = null!;

    /// <summary>応答に 10 秒より長くかかる SQL。</summary>
    public abstract string SlowSql { get; }

    /// <summary>実行中の SlowSql を数える SQL。権限がなくて調べられない DB では null。</summary>
    public virtual string? RunningSql => null;

    /// <summary>時間を測っても DB の速さが表れない環境なら、その理由。性能の基準の判定を省く。</summary>
    public virtual string? TimingUnreliable => null;

    /// <summary>関数を通して書き込む、見た目は参照だけの SQL。</summary>
    public virtual string? WriteThroughFunctionSql => null;

    protected virtual string[] ExtraSql => [];

    protected virtual string TextType => "VARCHAR(100)";

    protected virtual string TextPrefix => "";

    /// <summary>テストできない理由。できるなら null。</summary>
    protected virtual string? Check()
        => Environment.GetEnvironmentVariable("DOCKER_HOST") is null
            ? "DOCKER_HOST が未設定のため、実物の DB でのテストは未実施です（README を参照）。"
            : null;

    /// <summary>null なら、すでに動いている DB を使う。</summary>
    protected abstract IContainer? Build();

    protected abstract ConnectionConfig Describe(IContainer? container);

    /// <summary>表を作る前の準備（権限の付与など）。</summary>
    protected virtual Task PrepareAsync(IContainer? container) => Task.CompletedTask;

    /// <summary>前回の表が残っている DB で、作り直せるようにする。</summary>
    protected virtual string[] CleanUpSql => [];

    /// <summary>テスト用の表で使う型の名前。</summary>
    protected abstract ColumnTypes Types { get; }

    /// <summary>1 から 100,000 までの番号 N を返す SELECT 文。</summary>
    protected abstract string LargeNumbersSql { get; }

    /// <summary>日時のリテラル。</summary>
    protected virtual string Timestamp(string value) => $"TIMESTAMP '{value.Replace('T', ' ')}'";

    protected virtual string Date(string value) => $"DATE '{value}'";

    protected virtual string Boolean(bool value) => value ? "1" : "0";

    public async ValueTask InitializeAsync()
    {
        Unavailable = Check();
        if (Unavailable is not null)
        {
            return;
        }

        _container = Build();
        if (_container is not null)
        {
            await _container.StartAsync();
        }

        var config = Describe(_container);
        Config = config with { Read = Account(config.Read!.UserName, Password) };
        await PrepareAsync(_container);
        await CreateTableAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }

    public ConnectionAccount Account(string userName, string password) => new(userName, _secrets.Protect(password));

    public ExternalDatabase CreateDatabase()
        => new(new FixedStore(new ConfigSnapshot(1, [new SaveConfig(ConfigType.Connection, "c", Config, 0).ToDocument(1)])), _secrets);

    public ScreenDatabase CreateScreenDatabase(ILogger<ScreenDatabase>? logger = null)
        => new(new FixedStore(new ConfigSnapshot(1, [new SaveConfig(ConfigType.Connection, "c", Config, 0).ToDocument(1)])), _secrets,
            logger ?? NullLogger<ScreenDatabase>.Instance);

    /// <param name="config">省略すれば、参照用と更新用に同じアカウントを使う接続。</param>
    public ScreenWriter CreateScreenWriter(ConnectionConfig? config = null)
        => new(new FixedStore(new ConfigSnapshot(1, [new SaveConfig(ConfigType.Connection, "c", config ?? Config, 0).ToDocument(1)])), _secrets,
            NullLogger<ScreenWriter>.Instance);

    public ScreenDatabase CreateScreenDatabase(ConnectionConfig config)
        => new(new FixedStore(new ConfigSnapshot(1, [new SaveConfig(ConfigType.Connection, "c", config, 0).ToDocument(1)])), _secrets,
            NullLogger<ScreenDatabase>.Instance);

    /// <summary>表を作るなど、結果を返さない SQL を実行する。</summary>
    public async Task ExecuteAsync(params IEnumerable<string> statements)
    {
        await using var connection = SqlDialect.For(Config.Provider).CreateConnection(Config, Config.Read!.UserName, Password);
        await connection.OpenAsync();
        foreach (var sql in statements)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.CommandTimeout = 120;
            await command.ExecuteNonQueryAsync();
        }
    }

    private async Task CreateTableAsync()
    {
        foreach (var sql in CleanUpSql)
        {
            try
            {
                await ExecuteAsync(sql);
            }
            catch (DbException)
            {
                // まだない
            }
        }

        await ExecuteAsync(new[]
        {
            $"CREATE TABLE APP_USERS (USER_ID {TextType}, USER_NAME {TextType}, DEPT {TextType})",
            $"INSERT INTO APP_USERS VALUES ('U1', {TextPrefix}'佐藤 健', {TextPrefix}'営業部')",
            $"INSERT INTO APP_USERS VALUES ('U2', {TextPrefix}'髙橋 蓮', NULL)",
            $"INSERT INTO APP_USERS VALUES ('U3', {TextPrefix}'田中 美咲', {TextPrefix}'営業部')",
        }.Concat(ExtraSql)
            .Append($"CREATE TABLE FILTER_CASES (ID {Types.Number}(9), T {Types.Text}, C CHAR(10), N {Types.Number}(12, 2), "
                + $"BIG {Types.Number}(38), D {Types.Date}, TS {Types.Timestamp}, B {Types.Boolean})")
            .Concat(FilterCases.Rows.Select(ToInsert))
            .Append($"CREATE TABLE PAGING_CASES (CODE VARCHAR(20), T {Types.NationalText}, V VARCHAR(100), N {Types.Number}(9, 2), "
                + $"BIG {Types.Number}(38), TS {Types.Timestamp}, C CHAR(10))")
            .Concat(PagingCases.Rows.Select(ToInsert))
            .Append($"CREATE TABLE LARGE_CASES (ID INT, NAME {Types.NationalText}, PRICE INT)")
            .Append($"INSERT INTO LARGE_CASES SELECT N, {TextPrefix}'品名', 100000 + (CASE WHEN N <= 50000 THEN 1 ELSE 0 END) FROM ({LargeNumbersSql}) x"));
    }

    private string ToInsert(FilterCaseRow x)
    {
        string Text(string? value) => value is null ? "NULL" : $"{TextPrefix}'{value}'";
        return $"INSERT INTO FILTER_CASES VALUES ({x.Id}, {Text(x.Text)}, {Text(x.Code)}, {x.Number ?? "NULL"}, {x.Big ?? "NULL"}, "
            + $"{(x.Time is null ? "NULL" : Date(x.Time[..10]))}, {(x.Time is null ? "NULL" : Timestamp(x.Time))}, "
            + $"{(x.Flag is { } flag ? Boolean(flag) : "NULL")})";
    }

    private string ToInsert(PagingCaseRow x)
    {
        string Text(string? value, string prefix = "") => value is null ? "NULL" : $"{prefix}'{value}'";
        return $"INSERT INTO PAGING_CASES VALUES ('{x.Code}', {Text(x.Text, TextPrefix)}, {Text(x.Ascii)}, {x.Number ?? "NULL"}, "
            + $"{x.Big ?? "NULL"}, {(x.Time is null ? "NULL" : Timestamp(x.Time))}, {Text(x.Fixed)})";
    }

    protected sealed record ColumnTypes(string Number, string Date, string Timestamp, string Boolean, string Text, string NationalText);

    private sealed class FixedStore(ConfigSnapshot snapshot) : IConfigStore
    {
        public ValueTask<ConfigSnapshot> GetSnapshotAsync(CancellationToken ct) => ValueTask.FromResult(snapshot);

        public Task<ConfigSnapshot> ApplyAsync(IReadOnlyList<ConfigChange> changes, string changedBy, CancellationToken ct)
            => throw new NotSupportedException();
    }
}
