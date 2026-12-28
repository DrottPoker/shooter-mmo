using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Persistence;
using Mmorpg.GameService.Accounts.Social;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Testing;
using Mmorpg.Server.Common.Social;
using Mmorpg.SimulationWorker.Sessions;
using Mmorpg.Testing;

namespace Mmorpg.Integration.Tests;

// The release that gave the directory a database and a service of its own, as an operator installs it
// on a game with accounts, characters, items, gold and players in the World: DirectoryService's
// migrate and import, GameService's migrate, and then both services.
public sealed class DirectoryUpgradeIntegrationTests
{
    [PostgresIntegrationFact]
    public async Task AGameFromBeforeGoesOnWithItsDirectoryInAnotherDatabase()
    {
        await using var game = await PostgresIntegrationTestContext.CreateOldGameAsync();
        var old = await FillAsync(game);
        var before = await ReadGroupAsync(game);
        var tables = await ReadTableNamesAsync(game);
        await using var services = await TwoServices.CreateAsync(game, PostgresTestTemplate.Empty);

        // Whoever forgets the import, or has it in the wrong order, loses nothing.
        await using (var early = new GameTestService(
            game.ConnectionString, services.Directory.Address, TestServiceProcess.FreeAddress()))
        {
            var refused = await early.RunAsync("migrate");
            Assert.Equal(1, refused.ExitCode);
            Assert.Contains("This game has not been imported", refused.Error, StringComparison.Ordinal);
            Assert.Contains("import command of DirectoryService", refused.Error, StringComparison.Ordinal);
            Assert.Equal(tables, await ReadTableNamesAsync(game));
            AssertSameGroup(before, await ReadGroupAsync(game));
        }

        await RunAsync(() => services.Directory.RunAsync("migrate"));
        await RunAsync(() => services.Directory.RunAsync("import"));
        await RunAsync(() => services.Game.RunAsync("migrate"));
        game.DataSource.Clear();

        AssertSameGroup(before, await ReadGroupAsync(game));
        Assert.Equal(tables.Except(SplitGameService.DirectoryTables), await ReadTableNamesAsync(game));
        Assert.Equal(0, await game.ExecuteScalarIntAsync(
            """
            select (select count(*) from pg_namespace where nspname = 'moved_to_directory')
                + (select count(*) from pg_sequences where sequencename = 'account_facts_revisions')
                + (select count(*) from pg_proc where proname in (
                    'register_account_character', 'use_up_tickets_with_login', 'use_up_ticket_of_ended_login',
                    'give_simulation_session_a_play'));
            """));
        await services.StartAsync();

        // The worker kept its players, and hears what it had not heard before the services stopped.
        var changes = (await services.HeartbeatAsync()).SessionChanges.ToDictionary(change => change.SimulationSessionId);
        Assert.Equal(
            new[] { old.Sessions["replaced"].SimulationSessionId, old.Sessions["muted"].SimulationSessionId }.Order(),
            changes.Keys.Order());
        Assert.Equal(
            SimulationAccountSessionEndCodes.Replaced,
            changes[old.Sessions["replaced"].SimulationSessionId].Facts.AccountSessionEnded);
        var muted = changes[old.Sessions["muted"].SimulationSessionId].Facts;
        Assert.Equal("spam", muted.ChatMuteReason);
        Assert.Equal([old.Blocked], muted.BlockedAccounts!);
        await services.HeartbeatAsync(changes.Values);
        await services.SaveAsync(old.Sessions["playing"], sequence: 1, x: 3f);

        // The player on the way arrives, although nobody asked the new service for the ticket.
        var arrived = await services.ConsumeAsync(old.Ticket);
        Assert.False(arrived.IsReconnect);
        await services.UntilPlaysAsync(old.Players["arriving"].Character.Id, "in world");
        await services.AssertBothSidesAgreeAsync();

        foreach (var (name, player) in old.Players)
        {
            using var client = services.NewPlayer();
            await client.LogInAsync(name);

            var character = Assert.Single(await client.ReadCharactersAsync());
            Assert.Equal(
                (player.Character.Id, player.Character.Name, player.Character.BodyModel),
                (character.Id, character.Name, character.BodyModel));
            var session = await services.EnterAsync(client, character.Id);
            Assert.Equal(name == "arriving" || old.Sessions.ContainsKey(name), session.IsReconnect);
            if (old.Sessions.TryGetValue(name, out var kept))
            {
                Assert.Equal(kept.SimulationSessionId, session.SimulationSessionId);
            }

            Assert.Equal(old.Gold[name], await game.ExecuteScalarIntAsync(
                $"select currency::integer from characters where id = '{character.Id}';"));
            await services.MoveItemAsync(session, old.Items[name], slotIndex: 7);
            await services.LeaveAsync(session);
        }

        await services.AssertBothSidesAgreeAsync();
        Assert.Equal("0", await services.ReadDirectoryAsync("select count(*)::text from account_plays where ended_at is null;"));
    }

    // Players who are in the World, one whose login ended, one with a mute and a block, one with a
    // ticket, one who is not there, and one whose character was in another group meanwhile. Every
    // one has an item and gold.
    private static async Task<OldGame> FillAsync(PostgresIntegrationTestContext game)
    {
        // The players join with the code of this release, which also reads tables that the old game
        // never had.
        await game.ExecuteAsync(RetiringShardGroupsMigration.Sql);
        await game.ExecuteAsync(OperatorModerationMigration.Sql);
        var world = new ItemScenarioWorld(game);
        var old = new OldGame();
        foreach (var name in new[] { "playing", "replaced", "muted", "arriving", "resting", "moved" })
        {
            var player = await game.RegisterPlayerAsync(
                $"{name}@example.com", $"{name}_player", $"{char.ToUpperInvariant(name[0])}{name[1..]} Hero");
            var inventory = (await world.LoadStateAsync(player.Character.Id)).PermanentInventoryContainerId;
            old.Items[name] = await world.GrantAsync(player.Character.Id, "fixture.potion", 1, inventory, 0);
            old.Gold[name] = 10 + old.Players.Count;
            await TwoServices.CreditAsync(game, player.Character.Id, old.Gold[name]);
            old.Players[name] = player;
        }

        using var worker = new InProcessWorkerSessions(game);
        foreach (var name in new[] { "playing", "replaced", "muted" })
        {
            old.Sessions[name] = await worker.ConsumeAsync(
                old.Players[name].Account, old.Players[name].Character.Id, TestContext.Current.CancellationToken);
        }

        await game.ReportPlaysAsync();
        Succeeded(await game.AccountService.LoginAsync(
            new LoginAccountRequest("replaced_player", "TestPass123!"), CancellationToken.None));
        var mutedAccount = old.Players["muted"].Registration.AccountId;
        Assert.Equal(0, await ChatCommandLine.TryRunAsync(game.Services, ["chat-mute", mutedAccount.ToString(), "60", "spam"]));
        await SocialEndpoints.Project(
            new BlockFilter(mutedAccount, 1, [old.Blocked]),
            game.Services.GetRequiredService<AccountNotes>(),
            game.DataSource,
            CancellationToken.None);
        await MoveThereAndBackAsync(game, old.Players["moved"]);
        old.Ticket = await TicketAsync(game, old.Players["arriving"]);
        await game.ExecuteAsync("drop table retiring_shard_groups, account_bans, operator_actions;");
        return old;
    }

    // Its group has the package and the arrival, and the directory both moves.
    private static async Task MoveThereAndBackAsync(PostgresIntegrationTestContext game, IntegrationPlayer player)
    {
        await MovedCharacters.ComeBackAsync(game, player, await MovedCharacters.LeaveAsync(game, player));
        await game.ExecuteAsync(
            $"""
            insert into character_moves (
                id, character_id, from_group, from_number, to_group, to_number, ended_at, has_arrived, confirmed_at)
            select move_id, character_id, 'group-1', home_number, to_group, home_number + 1, now(), true, now()
            from character_departures where character_id = '{player.Character.Id}'
            union all
            select move_id, character_id, 'group-2', home_number - 1, 'group-1', home_number, now(), true, now()
            from character_arrivals
            where character_id = '{player.Character.Id}'
              and home_number = (select home_number from characters where id = '{player.Character.Id}');
            update account_characters
            set home_number = (select home_number from characters where id = '{player.Character.Id}')
            where id = '{player.Character.Id}';
            """);
    }

    private static async Task<JoinShardResponse> TicketAsync(PostgresIntegrationTestContext game, IntegrationPlayer player)
    {
        return Succeeded(await game.PlayService.JoinAsync(
            player.Account,
            TwoServices.ShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None));
    }

    private static T Succeeded<T>(ServiceResult<T> result)
        where T : class
    {
        Assert.True(result.Succeeded, result.Error?.Message);
        return result.Value!;
    }

    private static async Task RunAsync(Func<Task<(int ExitCode, string Output, string Error)>> command)
    {
        var (exitCode, _, error) = await command();
        Assert.Equal((0, ""), (exitCode, error));
    }

    private static async Task<string[]> ReadTableNamesAsync(PostgresIntegrationTestContext game)
    {
        await using var connection = await game.DataSource.OpenConnectionAsync();
        return [.. await connection.QueryAsync<string>(
            "select tablename::text from pg_tables where schemaname = 'public' order by tablename collate \"C\";")];
    }

    private static void AssertSameGroup(Dictionary<string, string> before, Dictionary<string, string> after)
    {
        Assert.Equal(before.Keys, after.Keys);
        // The migrate of every release sets the Shards up as its settings say.
        Assert.All(before.Where(table => table.Key != "shards"), table => Assert.Equal((table.Key, table.Value), (table.Key, after[table.Key])));
    }

    // Every row of the group's tables but the history of the migrations: the items, the gold, the
    // characters and who is in the World.
    private static async Task<Dictionary<string, string>> ReadGroupAsync(PostgresIntegrationTestContext game)
    {
        var contents = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var table in (await ReadTableNamesAsync(game)).Except(SplitGameService.DirectoryTables).Except(["schema_migrations"]))
        {
            contents[table] = await game.ExecuteScalarStringAsync(
                $"select string_agg(to_jsonb(content)::text, ' ' order by to_jsonb(content)::text) from {table} content;") ?? "";
        }

        Assert.NotEqual("", contents["item_instances"]);
        Assert.NotEqual("", contents["character_currency_ledger"]);
        return contents;
    }

    private sealed class OldGame
    {
        public Dictionary<string, IntegrationPlayer> Players { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, Guid> Items { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, int> Gold { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, ActiveSimulationSession> Sessions { get; } = new(StringComparer.Ordinal);

        public JoinShardResponse Ticket { get; set; } = null!;

        public Guid Blocked { get; } = Guid.NewGuid();
    }
}
