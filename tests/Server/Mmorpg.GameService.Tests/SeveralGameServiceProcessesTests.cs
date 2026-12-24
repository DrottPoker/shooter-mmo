using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Testing;
using Mmorpg.Server.Common.Contracts;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.GameService.Tests;

// Several GameService processes on one database: starting together, beside a process of another
// release, and with a catalog that the running ones do not have.
public sealed class SeveralGameServiceProcessesTests
{
    // One process migrates and seeds, and the other waits its turn and finds nothing to do. The
    // waiting one is not taken for a process that serves, which the first could not seed beside.
    [PostgresIntegrationFact]
    public async Task TwoProcessesThatStartTogetherOnAnEmptyDatabaseBothStart()
    {
        await using var database = await PostgresTestDatabase.LeaseAsync(PostgresTestTemplate.Empty);
        await using var first = new Process(database.ConnectionString);
        await using var second = new Process(database.ConnectionString);

        var changes = await Task.WhenAll(
            first.Initializer.InitializeAsync(TestContext.Current.CancellationToken),
            second.Initializer.InitializeAsync(TestContext.Current.CancellationToken));

        Assert.Single(changes, change => change.IsEmpty);
        Assert.Single(changes, change => change.Migrations.Count > 0 && change.SeedChanges.Count > 0);
        Assert.Equal([second.Peer], await first.Peers.ReadAsync(TestContext.Current.CancellationToken));
        Assert.Equal([first.Peer], await second.Peers.ReadAsync(TestContext.Current.CancellationToken));
    }

    [PostgresIntegrationFact]
    public async Task AProcessThatIsGoneIsNoPeer()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        await using var survivor = new Process(context.ConnectionString);
        await using (var stopped = new Process(context.ConnectionString))
        {
            await stopped.Initializer.EnsureCurrentAsync(TestContext.Current.CancellationToken);
            Assert.Equal([stopped.Peer], await survivor.Peers.ReadAsync(TestContext.Current.CancellationToken));
        }

        // PostgreSQL drops the row a moment after the connection closed.
        await using var connection = await context.DataSource.OpenConnectionAsync(TestContext.Current.CancellationToken);
        for (var attempt = 0; attempt < 50 && (await survivor.Peers.ReadAsync(TestContext.Current.CancellationToken)).Count > 0; attempt++)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.Empty(await survivor.Peers.ReadAsync(TestContext.Current.CancellationToken));
    }

    // Workers of one contract version are refused by a GameService of another, so two versions
    // never serve one database together, whether the start migrates or not.
    [PostgresIntegrationFact]
    public async Task AStartBesideAProcessOfAnotherContractVersionIsRefused()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        await using var running = new Process(context.ConnectionString, ServiceContract.Version + 1);
        await running.ConnectAsync();
        await using var starting = new Process(context.ConnectionString);

        var refusal = await Assert.ThrowsAsync<ServicePeerException>(
            () => starting.Initializer.InitializeAsync(TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ServicePeerException>(
            () => starting.Initializer.EnsureCurrentAsync(TestContext.Current.CancellationToken));

        Assert.Equal([running.Peer], refusal.Peers);
        Assert.Contains($"version {ServiceContract.Version + 1}", refusal.Message, StringComparison.Ordinal);
    }

    // The running process and every worker go on with the catalog they started with, so a new one
    // waits until they have stopped, and nothing of it is written before that.
    [PostgresIntegrationFact]
    public async Task ACatalogIsNotReplacedWhileAnotherProcessRuns()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var older = new string('a', 64);
        await context.ExecuteAsync($"update quest_catalogs set revision = '{older}' where catalog_id = 'core';");
        await using var starting = new Process(context.ConnectionString);
        await using (var running = new Process(context.ConnectionString))
        {
            await running.ConnectAsync();

            var refusal = await Assert.ThrowsAsync<ServicePeerException>(
                () => starting.Initializer.MigrateAsync(TestContext.Current.CancellationToken));

            Assert.Equal([running.Peer], refusal.Peers);
            Assert.Contains("Quest catalog core", refusal.Message, StringComparison.Ordinal);
            Assert.Equal(older, await context.ExecuteScalarStringAsync("select revision from quest_catalogs;"));
        }

        await Task.Delay(TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken);
        var changes = await starting.Initializer.MigrateAsync(TestContext.Current.CancellationToken);

        Assert.Contains(changes.SeedChanges, change => change.StartsWith("Quest catalog", StringComparison.Ordinal));
    }

    // A migrate that found no other process is replacing the catalog. A start of the older build must
    // not pass its checks against the database as it was and then serve with the catalog it has, so it
    // waits, unseen by the migrate, and is refused by what it finds afterwards.
    [PostgresIntegrationFact]
    public async Task AStartWaitsForAMigrateAndThenSeesItsCatalog()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        await using var migrating = new Process(context.ConnectionString);
        await using var starting = new Process(context.ConnectionString);

        Task<IReadOnlyList<string>> start;
        await using (await migrating.Runner.HoldOperationLockAsync(TestContext.Current.CancellationToken))
        {
            start = starting.Initializer.EnsureCurrentAsync(TestContext.Current.CancellationToken);
            await Task.Delay(TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken);
            Assert.False(start.IsCompleted, "A start waits while another process migrates and seeds.");
            Assert.Empty(await migrating.Peers.ReadAsync(TestContext.Current.CancellationToken));
            await context.ExecuteAsync($"update quest_catalogs set revision = '{new string('a', 64)}' where catalog_id = 'core';");
        }

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => start);
        Assert.Contains("Quest catalog core", refusal.Message, StringComparison.Ordinal);
    }

    // No seeder mirrors the ability catalog, and every join to a worker with another one is refused,
    // so a build with a new one waits until the workers have stopped too.
    [PostgresIntegrationFact]
    public async Task ABuildWithAnotherAbilityCatalogThanTheWorkersDoesNotStartBesideAProcess()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await using var running = new Process(context.ConnectionString);
        await running.ConnectAsync();
        await using var starting = new Process(context.ConnectionString);
        await starting.Initializer.EnsureCurrentAsync(TestContext.Current.CancellationToken);

        await context.ExecuteAsync($"update simulation_workers set ability_catalog_revision = '{new string('a', 64)}';");
        var migrating = await Assert.ThrowsAsync<ServicePeerException>(
            () => starting.Initializer.MigrateAsync(TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ServicePeerException>(
            () => starting.Initializer.EnsureCurrentAsync(TestContext.Current.CancellationToken));
        Assert.Contains("runs another ability catalog", migrating.Message, StringComparison.Ordinal);

        await context.ExecuteAsync("update simulation_workers set is_online = false;");
        await starting.Initializer.EnsureCurrentAsync(TestContext.Current.CancellationToken);
    }

    [PostgresIntegrationFact]
    public async Task WhatLivesInTheMemoryOfOneProcessRefusesASecondOne()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        await using var starting = new Process(context.ConnectionString);
        await starting.Peers.EnsureAloneAsync("it keeps something", TestContext.Current.CancellationToken);

        await using var running = new Process(context.ConnectionString);
        await running.ConnectAsync();

        var refusal = await Assert.ThrowsAsync<ServicePeerException>(
            () => starting.Peers.EnsureAloneAsync("it keeps something", TestContext.Current.CancellationToken));
        Assert.Equal([running.Peer], refusal.Peers);
        Assert.Contains("it keeps something", refusal.Message, StringComparison.Ordinal);
    }

    // While one process replaces another, the older one keeps running on the newer schema and must
    // stop judging what the newer release writes.
    [PostgresIntegrationFact]
    public async Task ARunningProcessSeesThatANewerReleaseMigratedTheDatabase()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var ahead = new DatabaseAheadState();
        ahead.Record([.. context.Services.GetRequiredService<ServiceSchema>().Migrations.Select(migration => migration.Id)], []);

        await ahead.RefreshAsync(context.DataSource, TestContext.Current.CancellationToken);
        Assert.False(ahead.IsAhead);

        await context.ExecuteAsync("insert into schema_migrations (id) values ('209912315959_from_a_newer_release');");
        await ahead.RefreshAsync(context.DataSource, TestContext.Current.CancellationToken);
        Assert.Equal(["209912315959_from_a_newer_release"], ahead.UnknownMigrations);
    }

    [PostgresIntegrationFact]
    public async Task APoolThatPostgresCannotServeForEveryProcessIsReported()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        await using var other = new Process(context.ConnectionString);
        await other.ConnectAsync();
        var allowed = await context.ExecuteScalarIntAsync("select current_setting('max_connections')::int;");
        await using var fits = new Process(context.ConnectionString, maximumPoolSize: 2);
        await using var tooLarge = new Process(context.ConnectionString, maximumPoolSize: allowed / 2 + 1);

        Assert.Null(await fits.Peers.FindConnectionShortageAsync(TestContext.Current.CancellationToken));
        var shortage = await tooLarge.Peers.FindConnectionShortageAsync(TestContext.Current.CancellationToken);

        Assert.Contains("GameService processes", shortage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Mmorpg.GameService/4/0a1b2c3d", 4)]
    [InlineData("Mmorpg.GameService", null)]
    [InlineData("Mmorpg.GameService.Startup", null)]
    [InlineData("Mmorpg.GameService/x/0a1b2c3d", null)]
    [InlineData("psql", null)]
    public void OnlyANameWithAVersionAndAProcessIsAPeer(string applicationName, int? version)
    {
        Assert.Equal(version, ServicePeers.Parse(GameServiceIdentity.Value, applicationName)?.ContractVersion);
    }

    // The database part of one GameService process: a pool under a name of its own, as
    // PlatformOptions gives it.
    private sealed class Process : IAsyncDisposable
    {
        private readonly NpgsqlDataSource dataSource;
        private readonly ServiceProvider services;

        public Process(string connectionString, int? contractVersion = null, int maximumPoolSize = 8)
        {
            Peer = ServicePeers.Parse(
                GameServiceIdentity.Value,
                ServicePeers.CreateApplicationName(GameServiceIdentity.Value))!;
            Peer = Peer with { ContractVersion = contractVersion ?? Peer.ContractVersion };
            var named = new NpgsqlConnectionStringBuilder(connectionString)
            {
                ApplicationName = $"Mmorpg.GameService/{Peer.ContractVersion}/{Peer.ProcessId}",
                MaxPoolSize = maximumPoolSize
            }.ConnectionString;
            dataSource = NpgsqlDataSource.Create(named);
            services = GameServiceTestComposition.BuildServiceProvider(
                dataSource,
                GameServiceTestComposition.CreateConfiguration(named));
        }

        public ServicePeer Peer { get; }

        public ServiceDatabaseInitializer Initializer => services.GetRequiredService<ServiceDatabaseInitializer>();

        public DatabaseMigrationRunner Runner => services.GetRequiredService<DatabaseMigrationRunner>();

        public ServicePeers Peers => services.GetRequiredService<ServicePeers>();

        // Leaves one connection in the pool, as a process that serves does.
        public async Task ConnectAsync()
        {
            await using var connection = await dataSource.OpenConnectionAsync(TestContext.Current.CancellationToken);
            await connection.ExecuteAsync("select 1;");
        }

        public async ValueTask DisposeAsync()
        {
            await services.DisposeAsync();
            await dataSource.DisposeAsync();
        }
    }
}
