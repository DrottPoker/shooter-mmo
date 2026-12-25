using Microsoft.Extensions.DependencyInjection;
using Mmorpg.DirectoryService.Config;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Testing;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Sessions;
using Mmorpg.Testing;

namespace Mmorpg.Integration.Tests;

// DirectoryService and GameService as they run live: each as its Program.cs builds it, with its
// background services, a database of its own and real sockets between them. The players and the
// worker of the local Shard reach them over HTTP too.
internal sealed class TwoServices : IAsyncDisposable
{
    public const string ShardId = "local-shard-1";
    public const string RuntimeId = PlayedGroup.RuntimeId;

    private readonly PlayedGroup group;

    private TwoServices(PostgresIntegrationTestContext database, DirectoryTestService directory, GameTestService game)
    {
        group = new PlayedGroup(database, game, ShardId);
        Directory = directory;
    }

    // The database of GameService, for what the test looks at and prepares in it.
    public PostgresIntegrationTestContext Database => group.Database;

    public DirectoryTestService Directory { get; }

    public GameTestService Game => group.Game;

    public ItemScenarioWorld World => group.World;

    public GameServiceClient Worker => group.Worker;

    // Both services on the database of a game, which the caller owns, and none of them started. The
    // directory's database is empty of players.
    public static async Task<TwoServices> CreateAsync(
        PostgresIntegrationTestContext database,
        PostgresTestTemplate? directoryTemplate = null)
    {
        var gameAddress = TestServiceProcess.FreeAddress();
        var directory = await DirectoryTestService.CreateAsync(
            new()
            {
                [$"ShardGroups:{ShardGroups.First}:ServiceAddresses"] = gameAddress.ToString(),
                [$"ShardGroups:{ShardGroups.First}:PublicAddress"] = gameAddress.ToString(),
                ["RateLimiting:Authentication:PermitLimit"] = "1000",
                [ImportSettings.GameDatabaseKey] = database.ConnectionString
            },
            directoryTemplate);
        return new TwoServices(
            database, directory, new GameTestService(database.ConnectionString, directory.Address, gameAddress));
    }

    // Starts both, and waits until players see the Shard of the worker. The settings that GameService
    // ships name other Shards than those of the kit, so its migrate comes first, as in every release.
    public async Task StartAsync()
    {
        var migrated = await Game.RunAsync("migrate");
        Assert.True(migrated.ExitCode == 0, migrated.Error);
        await Directory.StartAsync();
        await Game.StartAsync();
        await OpenShardAsync();
    }

    // The worker comes, and the group tells the directory so within a few seconds.
    public async Task OpenShardAsync()
    {
        await HeartbeatAsync();
        using var player = NewPlayer();
        await UntilAsync(
            async () => (await player.ReadShardsAsync()).Any(shard => shard.Id == ShardId && shard.IsOnline),
            "The directory never showed the Shard as online.");
    }

    public PlayerClient NewPlayer()
    {
        return new PlayerClient(Directory.Address);
    }

    public async Task<PlayerClient> RegisterAsync(string name)
    {
        var player = NewPlayer();
        await player.RegisterAsync(name);
        return player;
    }

    public Task<SimulationWorkerHeartbeatResponse> HeartbeatAsync(IEnumerable<SimulationSessionChange>? confirmed = null)
    {
        return group.HeartbeatAsync(confirmed);
    }

    public Task<ActiveSimulationSession> ConsumeAsync(JoinShardResponse ticket)
    {
        return group.ConsumeAsync(ticket);
    }

    public async Task<ActiveSimulationSession> EnterAsync(PlayerClient player, Guid characterId)
    {
        return await ConsumeAsync(await player.JoinAsync(characterId));
    }

    public Task SaveAsync(ActiveSimulationSession session, long sequence, float x)
    {
        return group.SaveAsync(session, sequence, x);
    }

    public Task MoveItemAsync(ActiveSimulationSession session, Guid itemId, int slotIndex)
    {
        return group.MoveItemAsync(session, itemId, slotIndex);
    }

    public Task LeaveAsync(ActiveSimulationSession session)
    {
        return group.LeaveAsync(session);
    }

    public Task<Guid> GrantAsync(Guid characterId, int slotIndex)
    {
        return group.GrantAsync(characterId, slotIndex);
    }

    // Gives gold with its row in the ledger.
    public static async Task CreditAsync(PostgresIntegrationTestContext context, Guid characterId, long amount)
    {
        var wallet = context.Services.GetRequiredService<ICharacterWallet>();
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var credit = await wallet.CreditAsync(
            new PostgresTransactionScope(connection, transaction),
            characterId,
            amount,
            new CurrencyChangeSource(CurrencySourceKinds.Development, "two_services_test", null),
            CancellationToken.None);
        Assert.True(credit.Succeeded);
        await transaction.CommitAsync();
    }

    // How the plays of a character stand in the directory, oldest first.
    public Task<string> DirectoryPlaysAsync(Guid characterId)
    {
        return ReadDirectoryAsync(
            $"""
            select coalesce(string_agg(
                case when ended_at is not null then 'ended' when started_at is not null then 'in world' else 'open' end,
                ', ' order by opened_at), '')
            from account_plays where character_id = '{characterId}';
            """);
    }

    // The background service of the group reports a play right after each change, and again every few
    // seconds while the directory does not answer.
    public async Task UntilPlaysAsync(Guid characterId, string expected)
    {
        var plays = "";
        for (var attempt = 0; attempt < 450 && plays != expected; attempt++)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
            plays = await DirectoryPlaysAsync(characterId);
        }

        Assert.Equal(expected, plays);
    }

    // Nothing waits, the audit across both databases finds nothing, and neither does the one of the
    // items and the gold.
    public async Task AssertBothSidesAgreeAsync()
    {
        await UntilAsync(
            async () => await Database.ExecuteScalarIntAsync("select count(*) from simulation_plays where unreported;") == 0
                && await ReadDirectoryAsync("select count(*)::text from account_notes;") == "0",
            "The two sides never told each other everything.");
        var (exitCode, output, error) = await Directory.RunAsync("opening-check", "--audit");
        Assert.True(exitCode == 0, output + error);
        await EconomyAudit.AssertCleanAsync(Database);
    }

    public async Task<string> ReadDirectoryAsync(string sql)
    {
        await using var command = Directory.DataSource.CreateCommand(sql);
        return (string)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    // Longer than every pause between two rounds of a background service.
    public static async Task UntilAsync(Func<Task<bool>> isTrue, string otherwise)
    {
        for (var attempt = 0; attempt < 450; attempt++)
        {
            if (await isTrue())
            {
                return;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.Fail(otherwise);
    }

    public async ValueTask DisposeAsync()
    {
        await group.DisposeAsync();
        await Directory.DisposeAsync();
    }
}
