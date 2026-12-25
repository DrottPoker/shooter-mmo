using System.Net;
using Mmorpg.DirectoryService.Config;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.Integration.Tests;

// DirectoryService and two Shard Groups as they run live, each with its background services, a
// database of its own and a worker, and with a FaultyWire in front of the second group in both
// directions.
internal sealed class TwoGroups : IAsyncDisposable
{
    private const string SecondId = "group-2";

    private readonly FaultyWire? toDirectory;

    private TwoGroups(
        DirectoryTestService directory, PlayedGroup first, PlayedGroup second, FaultyWire toSecond, FaultyWire toDirectory)
    {
        Directory = directory;
        First = first;
        Second = second;
        ToSecond = toSecond;
        this.toDirectory = toDirectory;
    }

    public DirectoryTestService Directory { get; }

    public PlayedGroup First { get; }

    public PlayedGroup Second { get; }

    // What the directory asks of the second group.
    public FaultyWire ToSecond { get; }

    // What the second group tells the directory.
    public FaultyWire FromSecond => toDirectory!;

    public static async Task<TwoGroups> StartAsync()
    {
        var firstDatabase = await PostgresIntegrationTestContext.CreateShardGroupAsync();
        var secondDatabase = await PostgresIntegrationTestContext.CreateShardGroupAsync(
            configuration => configuration with
            {
                Placement = configuration.Placement with { ShardGroupId = SecondId }
            },
            isInitialized: false);
        var firstAddress = TestServiceProcess.FreeAddress();
        var secondAddress = TestServiceProcess.FreeAddress();
        var toSecond = await FaultyWire.StartAsync(secondAddress);
        var directory = await DirectoryTestService.CreateAsync(new()
        {
            [$"ShardGroups:{ShardGroups.First}:ServiceAddresses"] = firstAddress.ToString(),
            [$"ShardGroups:{ShardGroups.First}:PublicAddress"] = firstAddress.ToString(),
            [$"ShardGroups:{SecondId}:ServiceAddresses"] = toSecond.Address.ToString(),
            [$"ShardGroups:{SecondId}:PublicAddress"] = secondAddress.ToString(),
            [$"ServiceAuthentication:ShardGroups:{SecondId}"] = SplitServiceHost.SecretOf(SecondId),
            ["RateLimiting:Authentication:PermitLimit"] = "1000",
            [ImportSettings.GameDatabaseKey] = firstDatabase.ConnectionString
        });
        var fromSecond = await FaultyWire.StartAsync(directory.Address);
        var groups = new TwoGroups(
            directory,
            new PlayedGroup(
                firstDatabase,
                new GameTestService(firstDatabase.ConnectionString, directory.Address, firstAddress),
                TwoServices.ShardId),
            new PlayedGroup(
                secondDatabase,
                new GameTestService(
                    secondDatabase.ConnectionString, fromSecond.Address, secondAddress, (SecondId, "second-shard-1")),
                "second-shard-1"),
            toSecond,
            fromSecond);
        try
        {
            foreach (var group in groups.Both)
            {
                var migrated = await group.Game.RunAsync("migrate");
                Assert.True(migrated.ExitCode == 0, migrated.Error);
            }

            await directory.StartAsync();
            foreach (var group in groups.Both)
            {
                await group.Game.StartAsync();
                await groups.OpenShardAsync(group);
            }

            return groups;
        }
        catch
        {
            await groups.DisposeAsync();
            throw;
        }
    }

    public IReadOnlyList<PlayedGroup> Both => [First, Second];

    // The worker comes, and the group tells the directory so within a few seconds.
    public async Task OpenShardAsync(PlayedGroup group)
    {
        await group.HeartbeatAsync();
        await UntilShardAsync(group, isOnline: true);
    }

    public async Task UntilShardAsync(PlayedGroup group, bool isOnline)
    {
        using var player = new PlayerClient(Directory.Address);
        await TwoServices.UntilAsync(
            async () => (await player.ReadShardsAsync()).Any(shard => shard.Id == group.ShardId && shard.IsOnline == isOnline),
            $"The directory never showed {group.ShardId} as {(isOnline ? "online" : "offline")}.");
    }

    // A player whose character lives in the first group with two items and gold, and stands nowhere.
    public async Task<(PlayerClient Player, Guid CharacterId)> CreateHeroAsync(string name)
    {
        var player = new PlayerClient(Directory.Address);
        await player.RegisterAsync(name);
        var hero = await player.CreateCharacterAsync(char.ToUpperInvariant(name[0]) + name[1..]);
        var session = await EnterAsync(player, hero.Id, First);
        await First.GrantAsync(hero.Id, slotIndex: 0);
        await First.GrantAsync(hero.Id, slotIndex: 4);
        await TwoServices.CreditAsync(First.Database, hero.Id, 777);
        await LeaveAsync(First, session);
        return (player, hero.Id);
    }

    // As a player does it: once more when the game says that something did not answer.
    public async Task<ActiveSimulationSession> EnterAsync(PlayerClient player, Guid characterId, PlayedGroup group)
    {
        for (var attempt = 0; ; attempt++)
        {
            // The worker beats all the time, however long the test took to come here.
            await group.HeartbeatAsync();
            var (ticket, status, code) = await player.AskToJoinAsync(characterId, group.ShardId);
            if (ticket is not null)
            {
                return await group.ConsumeAsync(ticket);
            }

            Assert.True(
                attempt < 60 && status is HttpStatusCode.ServiceUnavailable or HttpStatusCode.Conflict,
                $"The join to {group.ShardId} got {status} {code}.");
            await Task.Delay(500, TestContext.Current.CancellationToken);
        }
    }

    public async Task LeaveAsync(PlayedGroup group, ActiveSimulationSession session)
    {
        await group.LeaveAsync(session);
        await TwoServices.UntilAsync(
            async () => await ReadDirectoryAsync(
                $"select count(*)::text from account_plays where character_id = '{session.CharacterId}' and ended_at is null;") == "0",
            "The directory never heard that the play ended.");
    }

    // Every item and all gold of the game, wherever it is, with the group of each character.
    public async Task<string> ReadBelongingsAsync()
    {
        var lines = new List<string>();
        foreach (var group in Both)
        {
            lines.Add(await group.Database.ExecuteScalarStringAsync(
                """
                select coalesce((select string_agg(concat_ws(' ', id, definition_id, quantity, container_slot_index), ', ' order by id)
                                 from item_instances), '');
                """) ?? "");
            lines.Add(await group.Database.ExecuteScalarStringAsync(
                "select coalesce(string_agg(id || ' ' || currency, ', ' order by id), '') from characters where moved_away_at is null;") ?? "");
        }

        return string.Join("; ", lines.Where(line => line.Length > 0));
    }

    public async Task<string> ReadHomeAsync(Guid characterId)
    {
        return await ReadDirectoryAsync($"select home_group from account_characters where id = '{characterId}';");
    }

    // No move is open, nothing waits, and no audit finds anything in a group or between the databases.
    public async Task AssertAllAgreeAsync()
    {
        await TwoServices.UntilAsync(
            async () => await ReadDirectoryAsync(
                    """
                    select ((select count(*) from character_moves where ended_at is null)
                        + (select count(*) from account_notes))::text;
                    """) == "0"
                && await First.Database.ExecuteScalarIntAsync("select count(*) from simulation_plays where unreported;") == 0
                && await Second.Database.ExecuteScalarIntAsync("select count(*) from simulation_plays where unreported;") == 0,
            "The services never told each other everything.");
        var (exitCode, output, error) = await Directory.RunAsync("opening-check", "--audit");
        Assert.True(exitCode == 0, output + error);
        foreach (var group in Both)
        {
            await EconomyAudit.AssertCleanAsync(group.Database);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var group in Both)
        {
            await group.DisposeAsync();
        }

        await Directory.DisposeAsync();
        await ToSecond.DisposeAsync();
        await FromSecond.DisposeAsync();
        foreach (var group in Both)
        {
            await group.Database.DisposeAsync();
        }
    }

    private async Task<string> ReadDirectoryAsync(string sql)
    {
        await using var command = Directory.DataSource.CreateCommand(sql);
        return (string)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }
}
