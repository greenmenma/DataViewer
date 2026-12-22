using DataViewer.Core.Configuration;
using DataViewer.Core.Queries;
using DataViewer.Infrastructure.External;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.DataProtection;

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

    /// <summary>関数を通して書き込む、見た目は参照だけの SQL。</summary>
    public virtual string? WriteThroughFunctionSql => null;

    protected virtual string[] ExtraSql => [];

    protected virtual string TextType => "VARCHAR(100)";

    protected virtual string TextPrefix => "";

    protected abstract IContainer Build();

    protected abstract ConnectionConfig Describe(IContainer container);

    public async ValueTask InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable("DOCKER_HOST") is null)
        {
            Unavailable = "DOCKER_HOST が未設定のため、実物の DB でのテストは未実施です（README を参照）。";
            return;
        }

        _container = Build();
        await _container.StartAsync();
        var config = Describe(_container);
        Config = config with { Read = Account(config.Read!.UserName, Password) };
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

    private async Task CreateTableAsync()
    {
        await using var connection = SqlDialect.For(Config.Provider).CreateConnection(Config, Config.Read!.UserName, Password);
        await connection.OpenAsync();
        foreach (var sql in new[]
        {
            $"CREATE TABLE APP_USERS (USER_ID {TextType}, USER_NAME {TextType}, DEPT {TextType})",
            $"INSERT INTO APP_USERS VALUES ('U1', {TextPrefix}'佐藤 健', {TextPrefix}'営業部')",
            $"INSERT INTO APP_USERS VALUES ('U2', {TextPrefix}'髙橋 蓮', NULL)",
            $"INSERT INTO APP_USERS VALUES ('U3', {TextPrefix}'田中 美咲', {TextPrefix}'営業部')",
        }.Concat(ExtraSql))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }
    }

    private sealed class FixedStore(ConfigSnapshot snapshot) : IConfigStore
    {
        public ValueTask<ConfigSnapshot> GetSnapshotAsync(CancellationToken ct) => ValueTask.FromResult(snapshot);

        public Task<ConfigSnapshot> ApplyAsync(IReadOnlyList<ConfigChange> changes, string changedBy, CancellationToken ct)
            => throw new NotSupportedException();
    }
}
