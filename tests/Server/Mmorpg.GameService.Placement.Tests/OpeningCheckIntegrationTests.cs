using Dapper;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Opening;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// What the game does after one of its three databases came back from an earlier moment, as
// docs/GAME_SERVICE_MODULES.md describes under The Opening Check. The databases really go back: a
// test copies one, lets the game go on, and puts the copy in its place.
public sealed class OpeningCheckIntegrationTests
{
    [PostgresIntegrationFact]
    public Task ADirectoryThatGoesBackDuringAMoveLosesNothing() => GoBackDuringMovesAsync(ClosedDatabases.Directory);

    [PostgresIntegrationFact]
    public Task AnOldHomeThatGoesBackDuringAMoveLosesNothing() => GoBackDuringMovesAsync(ShardGroups.First);

    [PostgresIntegrationFact]
    public Task ANewHomeThatGoesBackDuringAMoveLosesNothing() => GoBackDuringMovesAsync("group-2");

    // The database goes back to every moment of a move: before it, between each two of its calls,
    // and after it. The player has left the World again when that happens.
    private static async Task GoBackDuringMovesAsync(string database)
    {
        await using var game = await SplitGameService.CreateAsync();
        var (_, bystander) = await MovingHeroes.CreateHeroAsync(game, "bystander");
        for (var moment = 0; moment <= MoveFaults.Steps.Length; moment++)
        {
            var name = $"back{(char)('a' + moment)}";
            var (account, hero) = await MovingHeroes.CreateHeroAsync(game, name);
            var before = await MovingHeroes.InventoryAsync(game);
            var session = await SaveDuringAsync(
                game, database, moment, () => game.EnterAsync(account, game.Second, hero));
            await MovingHeroes.LeaveAsync(game.Second, session);
            if (moment == MoveFaults.Steps.Length)
            {
                await game.ContextOf(database).SaveDatabaseAsync();
            }

            await game.RestoreAsync(database);
            await OpenAsync(game);

            Assert.StartsWith("group-2", await MovingHeroes.HomeAsync(game, hero), StringComparison.Ordinal);
            Assert.Equal("group-1 1", await MovingHeroes.HomeAsync(game, bystander));
            Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
            await MovingHeroes.AssertAtHomeAsync(game);

            // The player goes on as if nothing had happened, after a new login where the old one is
            // gone.
            account = await game.LogInAsync(name);
            await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(account, game.First, hero));
            await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
            Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
            await MovingHeroes.AssertAtHomeAsync(game);
        }

        Assert.Equal(0, await HoldsAsync(game));
    }

    // What a player gave away in the seconds that the group lost went to another group, so the
    // giver has it once more. The copies that never moved are the older ones, wherever they lie: in
    // an inventory, as a bag with something in it, and in a corpse, also as its bag.
    [PostgresIntegrationFact]
    public async Task WhatWasPassedOnInTheLostSecondsIsNotDoubled()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (_, giver) = await MovingHeroes.CreateHeroAsync(game, "giver");
        var (account, taker) = await MovingHeroes.CreateHeroAsync(game, "taker");
        var (_, dead) = await MovingHeroes.CreateHeroAsync(game, "dead");
        var world = new ItemScenarioWorld(game.First.Context);
        var ring = await FindAsync(game.First, giver, "fixture.ring");
        var bag = await FindAsync(game.First, giver, "fixture.pack", "item.equipped_character_id is not null");
        var bagContents = (await world.LoadItemAsync(bag)).BagContentsContainerId!.Value;
        var contents = await world.GrantAsync(giver, "fixture.letter", 1, bagContents, 2);
        var loot = await FindAsync(game.First, dead, "fixture.sword");
        await world.ProcessDeathAsync(dead, game.First.ShardId);
        const string corpseBags = """
            from corpse_sections section
            join item_containers contents on contents.id = section.container_id
            join item_instances inside on inside.container_id = contents.id
            where section.section_kind = 'bag'
            """;
        var corpseBag = Guid.Parse((await game.First.Context.ExecuteScalarStringAsync(
            $"select distinct contents.bound_bag_item_instance_id::text {corpseBags};"))!);
        var bagInCorpse = await game.First.Context.ExecuteScalarStringAsync(
            $"select string_agg(concat_ws(' ', inside.id, inside.container_slot_index, contents.slot_capacity), ', ' order by inside.id) {corpseBags};");
        await game.First.Context.SaveDatabaseAsync();

        var target = await world.LoadStateAsync(taker);
        await game.First.Context.ExecuteAsync(
            $"""
            update item_instances
            set container_id = '{(await world.LoadStateAsync(giver)).PermanentInventoryContainerId}',
                container_slot_index = container_slot_index + 10
            where container_id = '{bagContents}';
            update item_instances item
            set container_id = '{(await world.LoadStateAsync(giver)).BankContainerId}',
                container_slot_index = item.container_slot_index + 30
            from item_containers contents
            where contents.id = item.container_id and contents.bound_bag_item_instance_id = '{corpseBag}';
            """);
        await PlaceAsync(game.First, corpseBag, target.BankContainerId, 23);
        await PlaceAsync(game.First, ring, target.BankContainerId, 20);
        await PlaceAsync(game.First, bag, target.BankContainerId, 21);
        await PlaceAsync(game.First, loot, target.BankContainerId, 22);
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, taker));

        await game.RestoreAsync(ShardGroups.First);
        await OpenAsync(game);

        foreach (var item in new[] { ring, bag, loot, corpseBag })
        {
            Assert.Equal("group-2 1", await PlaceOfAsync(game, item));
        }

        Assert.Equal("group-1 0", await PlaceOfAsync(game, contents));
        Assert.Equal(
            $"{giver} set_aside_bag",
            await game.First.Context.ExecuteScalarStringAsync(
                $"""
                select delivery.character_id || ' ' || delivery.source_kind
                from recovery_deliveries delivery
                join recovery_delivery_items link on link.recovery_delivery_id = delivery.id
                where link.item_instance_id = '{contents}';
                """));
        Assert.Equal(4, await game.First.Context.ExecuteScalarIntAsync("select count(*) from set_aside_items;"));
        Assert.NotNull(bagInCorpse);
        Assert.Equal(
            bagInCorpse,
            await game.First.Context.ExecuteScalarStringAsync(
                $"select string_agg(concat_ws(' ', inside.id, inside.container_slot_index, contents.slot_capacity), ', ' order by inside.id) {corpseBags};"));
        Assert.Equal(0, await HoldsAsync(game));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The item that was passed on has ended in the other group since, so no copy of it is left.
    [PostgresIntegrationFact]
    public async Task WhatEndedElsewhereDoesNotComeBack()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (_, giver) = await MovingHeroes.CreateHeroAsync(game, "giver");
        var (account, taker) = await MovingHeroes.CreateHeroAsync(game, "taker");
        var ring = await FindAsync(game.First, giver, "fixture.ring");
        await game.First.Context.SaveDatabaseAsync();
        await PlaceAsync(
            game.First, ring, (await new ItemScenarioWorld(game.First.Context).LoadStateAsync(taker)).BankContainerId, 20);
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, taker));
        await new ItemScenarioWorld(game.Second.Context).DestroyAsync(taker, ring);

        await game.RestoreAsync(ShardGroups.First);
        await OpenAsync(game);

        Assert.Null(await PlaceOfAsync(game, ring));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The other way round: the group where the item ended forgot that it did, and that it came. The
    // package brings it again, as when the seconds had never been.
    [PostgresIntegrationFact]
    public async Task WhatEndedInTheLostSecondsIsThereAgainOnce()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "ended");
        var ring = await FindAsync(game.First, hero, "fixture.ring");
        var before = await MovingHeroes.InventoryAsync(game);
        await game.Second.Context.SaveDatabaseAsync();
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        await new ItemScenarioWorld(game.Second.Context).DestroyAsync(hero, ring);

        await game.RestoreAsync("group-2");
        await OpenAsync(game);

        Assert.Equal("group-2 1", await PlaceOfAsync(game, ring));
        Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // Gold and stacks that changed hands in the lost seconds cannot be followed, so the character
    // that left with them waits for support, and nobody else does.
    [PostgresIntegrationFact]
    public async Task ACharacterThatLeftWithOtherAmountsIsHeld()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (giving, giver) = await MovingHeroes.CreateHeroAsync(game, "giver");
        var (rich, richer) = await MovingHeroes.CreateHeroAsync(game, "richer");
        var (poor, poorer) = await MovingHeroes.CreateHeroAsync(game, "poorer");
        var (same, unchanged) = await MovingHeroes.CreateHeroAsync(game, "same");
        await game.First.Context.SaveDatabaseAsync();
        await game.First.Context.SetCurrencyAsync(giver, 345);
        await game.First.Context.SetCurrencyAsync(richer, 24_345);
        await new ItemScenarioWorld(game.First.Context).DestroyAsync(poorer, await FindAsync(game.First, poorer, "fixture.potion"));
        await PlaceAsync(
            game.First,
            await FindAsync(game.First, unchanged, "fixture.letter"),
            (await new ItemScenarioWorld(game.First.Context).LoadStateAsync(unchanged)).BankContainerId,
            20);
        foreach (var (account, hero) in new[] { (rich, richer), (poor, poorer), (same, unchanged) })
        {
            await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        }

        await game.RestoreAsync(ShardGroups.First);
        await OpenAsync(game);

        Assert.Equal(2, await HoldsAsync(game));
        Assert.Equal(
            "amounts_differ 12345 24345",
            await game.Directory.ExecuteScalarStringAsync(
                $"""
                select concat_ws(' ', reason, details -> 'currency' ->> 'before', details -> 'currency' ->> 'after')
                from character_holds
                where character_id = '{richer}';
                """));
        Assert.Equal(
            "fixture.potion 9 0",
            await game.Directory.ExecuteScalarStringAsync(
                $"""
                select concat_ws(' ', stack ->> 'definitionId', stack ->> 'before', stack ->> 'after')
                from character_holds, jsonb_array_elements(details -> 'stacks') stack
                where character_id = '{poorer}';
                """));
        foreach (var (account, hero) in new[] { (rich, richer), (poor, poorer) })
        {
            Assert.Equal(CharacterHolds.ClosedCode, (await game.JoinAsync(account, game.Second, hero)).Error?.Code);
        }

        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(giving, game.First, giver));
        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(same, game.First, unchanged));

        // Support takes the gold back and lets the character go, and no later check holds it for the
        // same thing.
        await game.Second.Context.SetCurrencyAsync(richer, 12_345);
        var source = Guid.Parse((await game.Directory.ExecuteScalarStringAsync(
            $"select source_id::text from character_holds where character_id = '{richer}';"))!);
        Assert.True(await game.Holds.ReleaseAsync(richer, source, "The gold is back with its owner.", CancellationToken.None));
        Assert.False(await game.Holds.ReleaseAsync(richer, source, "Again.", CancellationToken.None));
        await game.Databases.CloseAsync([ShardGroups.First], CancellationToken.None);
        await OpenAsync(game);
        Assert.Equal(1, await HoldsAsync(game));
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(rich, game.Second, richer));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // Everything stays closed until every group has answered, and a check that stopped goes on: each
    // call of the check is the last one once, before and after it arrived.
    [PostgresIntegrationFact]
    public async Task ACheckThatStopsAnywhereGoesOn()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (_, giver) = await MovingHeroes.CreateHeroAsync(game, "giver");
        var (account, taker) = await MovingHeroes.CreateHeroAsync(game, "taker");
        var ring = await FindAsync(game.First, giver, "fixture.ring");
        await game.First.Context.SaveDatabaseAsync();
        await PlaceAsync(
            game.First, ring, (await new ItemScenarioWorld(game.First.Context).LoadStateAsync(taker)).BankContainerId, 20);
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, taker));
        await game.RestoreAsync(ShardGroups.First);
        await OpenAsync(game);
        var opened = await MovingHeroes.InventoryAsync(game);

        var stops = 0;
        for (var last = 1; ; last++)
        {
            await game.RestoreAsync(ShardGroups.First);
            var calls = 0;
            foreach (var group in game.Groups)
            {
                group.FromDirectory.Choose = _ => ++calls < last ? LineFault.None
                    : last % 2 == 0 ? LineFault.LosesTheRequest : LineFault.LosesTheAnswer;
            }

            var report = await game.Opening.RunAsync(CancellationToken.None);
            foreach (var group in game.Groups)
            {
                group.FromDirectory.Choose = null;
            }

            if (report.IsOpen)
            {
                break;
            }

            stops++;
            Assert.NotEmpty(report.Problems);
            Assert.Equal(
                StatusCodes.Status503ServiceUnavailable, (await game.JoinAsync(account, game.First, taker)).StatusCode);
            await OpenAsync(game);
            Assert.Equal(opened, await MovingHeroes.InventoryAsync(game));
            Assert.Equal("group-2 1", await PlaceOfAsync(game, ring));
        }

        Assert.InRange(stops, 10, 100);
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    [PostgresIntegrationFact]
    public async Task TwoChecksAtOnceAgree()
    {
        await using var game = await SplitGameService.CreateAsync();
        var players = new List<(AuthenticatedAccount Account, Guid CharacterId)>();
        for (var index = 0; index < 4; index++)
        {
            players.Add(await MovingHeroes.CreateHeroAsync(game, $"both{(char)('a' + index)}"));
        }

        var before = await MovingHeroes.InventoryAsync(game);
        await game.First.Context.SaveDatabaseAsync();
        foreach (var (account, hero) in players)
        {
            await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        }

        for (var round = 0; round < 3; round++)
        {
            await game.RestoreAsync(ShardGroups.First);
            await Task.WhenAll(
                game.Opening.RunAsync(CancellationToken.None),
                game.Opening.RunAsync(CancellationToken.None));
            await game.Databases.CloseAsync([ShardGroups.First], CancellationToken.None);
            await OpenAsync(game);

            Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
            await MovingHeroes.AssertAtHomeAsync(game);
        }

        Assert.Equal(0, await HoldsAsync(game));
    }

    // Nobody knows which logins ended in the seconds that the directory lost, so none from before
    // works, except that of a player in the World, who stays there and hears nothing of it.
    [PostgresIntegrationFact]
    public async Task ADirectoryThatWentBackKeepsPlayersInTheWorldAndNoOldLogin()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (outside, _) = await MovingHeroes.CreateHeroAsync(game, "outside");
        var (inside, hero) = await MovingHeroes.CreateHeroAsync(game, "inside");
        var (late, later) = await MovingHeroes.CreateHeroAsync(game, "later");
        var session = await game.EnterAsync(inside, game.Second, hero);
        await game.Directory.SaveDatabaseAsync();
        var stolen = outside;
        outside = await game.LogInAsync("outside");
        late = await game.LogInAsync("later");
        var other = await game.EnterAsync(late, game.Second, later);

        await game.RestoreAsync(ClosedDatabases.Directory);
        Assert.Equal(
            "1", await LoginsAsync(game, stolen.SessionId));
        await OpenAsync(game);

        Assert.Equal("0", await LoginsAsync(game, stolen.SessionId));
        Assert.Equal("0", await LoginsAsync(game, outside.SessionId));
        Assert.Equal("1", await LoginsAsync(game, inside.SessionId));
        Assert.Equal("1", await LoginsAsync(game, late.SessionId));
        Assert.Null(await DifferenceAsync(game.Second, session));
        Assert.Null(await DifferenceAsync(game.Second, other));

        // The player whose login the directory lost logs in again, which ends the play as always.
        var again = await game.LogInAsync("later");
        Assert.NotNull(await DifferenceAsync(game.Second, other));
        await MovingHeroes.LeaveAsync(game.Second, other);
        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(again, game.First, later));
        await MovingHeroes.LeaveAsync(game.Second, session);
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // A group, alone or with the directory, went back to before a character moved on, and there it is
    // still in play. The player who is in the World of the open group stays there with the login and
    // everything the character has, until the old play has run out and the check can open.
    [PostgresIntegrationFact]
    public Task APlayerWhoMovedOnStaysInTheWorldWhenTheOldHomeGoesBack() => StayAfterMovingOnAsync(ShardGroups.First);

    [PostgresIntegrationFact]
    public Task APlayerWhoMovedOnStaysInTheWorldWhenTheDirectoryGoesBackToo() =>
        StayAfterMovingOnAsync(ShardGroups.First, ClosedDatabases.Directory);

    private static async Task StayAfterMovingOnAsync(params string[] databases)
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "movedon");
        var old = await game.EnterAsync(account, game.First, hero);
        foreach (var database in databases)
        {
            await game.ContextOf(database).SaveDatabaseAsync();
        }

        await MovingHeroes.LeaveAsync(game.First, old);
        var before = await MovingHeroes.InventoryAsync(game);
        var session = await game.EnterAsync(account, game.Second, hero);
        foreach (var database in databases)
        {
            await game.RestoreAsync(database);
        }

        // A directory that went back does not know that the group is closed.
        await game.Databases.CloseAsync(databases, CancellationToken.None);
        for (var run = 0; run < 2; run++)
        {
            Assert.False((await game.Opening.RunAsync(CancellationToken.None)).IsOpen);
            Assert.Equal(1, await game.Second.Context.ExecuteScalarIntAsync(
                "select count(*) from character_simulation_sessions where released_at is null and account_session_end_reason is null;"));
            Assert.Equal("1", await LoginsAsync(game, account.SessionId));
        }

        await game.First.ReleaseAsync(old);
        await OpenAsync(game);
        Assert.Equal(0, await HoldsAsync(game));
        Assert.Null(await DifferenceAsync(game.Second, session));
        Assert.Equal("1", await LoginsAsync(game, account.SessionId));
        await MovingHeroes.LeaveAsync(game.Second, session);
        Assert.StartsWith("group-2", await MovingHeroes.HomeAsync(game, hero), StringComparison.Ordinal);
        Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // A mute after the restore reaches a group that had already taken newer facts.
    [PostgresIntegrationFact]
    public async Task AGroupTakesTheFactsOfADirectoryThatWentBack()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "muted");
        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(account, game.First, hero));
        await game.Directory.SaveDatabaseAsync();
        for (var time = 0; time < 3; time++)
        {
            await game.Directory.ExecuteAsync(
                $"update accounts set facts_revision = nextval('account_facts_revisions') where id = '{account.AccountId}';");
        }

        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(account, game.First, hero));
        await game.RestoreAsync(ClosedDatabases.Directory);
        await OpenAsync(game);

        await game.Directory.ExecuteAsync(
            $"""
            update accounts
            set chat_muted_until = now() + interval '1 hour', chat_mute_reason = 'test', facts_revision = nextval('account_facts_revisions')
            where id = '{account.AccountId}';
            """);
        await MovingHeroes.LeaveAsync(
            game.First, await game.EnterAsync(await game.LogInAsync("muted"), game.First, hero));
        Assert.Equal(1, await game.First.Context.ExecuteScalarIntAsync(
            "select count(*) from simulation_accounts where chat_muted_until > now();"));
    }

    // Characters from the lost seconds: the directory takes one in when it knows the account. One of
    // an account that is gone leaves the World before the databases open and waits for support, and
    // nobody else gets its name meanwhile.
    [PostgresIntegrationFact]
    public async Task CharactersThatTheDirectoryForgotAreTakenInOrHeld()
    {
        await using var game = await SplitGameService.CreateAsync();
        var known = await game.RegisterAsync("known");
        await game.Directory.SaveDatabaseAsync();
        var taken = await game.CreateCharacterAsync(known, game.First, "Taken");
        var lost = await game.RegisterAsync("lost");
        var held = await game.CreateCharacterAsync(lost, game.Second, "Held");
        var session = await game.EnterAsync(lost, game.Second, held);

        await game.RestoreAsync(ClosedDatabases.Directory);
        var report = await game.Opening.RunAsync(CancellationToken.None);

        Assert.False(report.IsOpen);
        Assert.Contains("does not know 1 plays", Assert.Single(report.Problems), StringComparison.Ordinal);
        Assert.Equal(1, await game.Second.Context.ExecuteScalarIntAsync(
            $"select count(*) from character_simulation_sessions where id = '{session.SimulationSessionId}' and account_session_ended_at is not null;"));
        await game.Second.ReleaseAsync(session);
        await OpenAsync(game);

        Assert.Equal("group-1 1", await MovingHeroes.HomeAsync(game, taken));
        Assert.Equal(
            $"{held} character_unknown HELD",
            await game.Directory.ExecuteScalarStringAsync(
                "select concat_ws(' ', character_id, reason, normalized_name) from character_holds;"));
        known = await game.LogInAsync("known");
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(known, game.Second, taken));
        var refused = await game.Directory.CharacterService.CreateAsync(
            known.AccountId, new CreateCharacterRequest("Held"), CancellationToken.None);
        Assert.Equal("character_name_taken", refused.Error?.Code);
    }

    // A new character is made of its birth again when the group forgot that it came, and waits for
    // support when its birth is gone too.
    [PostgresIntegrationFact]
    public async Task ACharacterThatItsFirstHomeForgotIsBornAgain()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("parent");
        await game.Second.Context.SaveDatabaseAsync();
        var born = await game.CreateCharacterAsync(account, game.Second, "Born");
        var before = await MovingHeroes.InventoryAsync(game);
        var missing = await game.CreateCharacterAsync(account, game.Second, "Missing");
        await game.Directory.ExecuteAsync(
            $"update account_characters set birth_look = null where id = '{missing}';");

        await game.RestoreAsync("group-2");
        await OpenAsync(game);

        Assert.Equal("group-2 2", await MovingHeroes.HomeAsync(game, born));
        Assert.Equal(ItemCount(before), ItemCount(await MovingHeroes.InventoryAsync(game)));
        Assert.Equal(
            $"{missing} character_missing",
            await game.Directory.ExecuteScalarStringAsync(
                "select concat_ws(' ', character_id, reason) from character_holds;"));
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, born));
        Assert.Equal(CharacterHolds.ClosedCode, (await game.JoinAsync(account, game.Second, missing)).Error?.Code);

        // A release says that the character is there again. When it is not, the next check says so.
        var source = Guid.Parse((await game.Directory.ExecuteScalarStringAsync(
            $"select source_id::text from character_holds where character_id = '{missing}';"))!);
        Assert.True(await game.Holds.ReleaseAsync(missing, source, "It is back.", CancellationToken.None));
        await game.Databases.CloseAsync(["group-2"], CancellationToken.None);
        await OpenAsync(game);
        Assert.Equal(1, await HoldsAsync(game));
        Assert.Equal(2, await game.Directory.ExecuteScalarIntAsync("select count(*) from character_holds;"));

        static int ItemCount(string inventory) =>
            inventory.Split('\n').Count(line => line.StartsWith("item_instances ", StringComparison.Ordinal));
    }

    // A login that somebody else replaced in the lost seconds stays ended, also while the body that it
    // left is still in the World.
    [PostgresIntegrationFact]
    public async Task ALoginThatItsGroupHeardTheEndOfStaysEnded()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "replaced");
        var session = await game.EnterAsync(account, game.First, hero);
        await game.Directory.SaveDatabaseAsync();
        await game.LogInAsync("replaced");
        Assert.NotNull(await DifferenceAsync(game.First, session));

        await game.RestoreAsync(ClosedDatabases.Directory);
        Assert.Equal("1", await LoginsAsync(game, account.SessionId));
        await OpenAsync(game);

        Assert.Equal("0", await LoginsAsync(game, account.SessionId));
        Assert.NotNull(await DifferenceAsync(game.First, session));
        await MovingHeroes.LeaveAsync(game.First, session);
        await MovingHeroes.LeaveAsync(
            game.Second, await game.EnterAsync(await game.LogInAsync("replaced"), game.Second, hero));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // Two logins came after the one that the directory went back to. The first of them has the body
    // that is still in the World, and nobody has a row of either.
    [PostgresIntegrationFact]
    public async Task ALoginThatALostLoginReplacedStaysEnded()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "twice");
        await game.EnterAsync(account, game.First, hero);
        await game.Directory.SaveDatabaseAsync();
        var session = await game.EnterAsync(await game.LogInAsync("twice"), game.First, hero);
        await game.LogInAsync("twice");
        Assert.Equal("0", await LoginsAsync(game, account.SessionId));

        await game.RestoreAsync(ClosedDatabases.Directory);
        Assert.Equal("1", await LoginsAsync(game, account.SessionId));
        await OpenAsync(game);

        Assert.Equal("0", await LoginsAsync(game, account.SessionId));
        await MovingHeroes.LeaveAsync(game.First, session);
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // A mute and a block from the lost seconds are still in the group where the player was.
    [PostgresIntegrationFact]
    public async Task AMuteAndABlockThatOnlyAGroupKnowsComeBack()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "muted");
        var (_, blocked) = await MovingHeroes.CreateHeroAsync(game, "blocked");
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        await game.Directory.SaveDatabaseAsync();
        await game.Directory.ExecuteAsync(
            $"""
            update accounts
            set chat_muted_until = '2100-01-01', chat_mute_reason = 'spam', facts_revision = nextval('account_facts_revisions')
            where id = '{account.AccountId}';
            insert into social_block_filters (account_id, revision, blocked) values ('{account.AccountId}', 7, array['{blocked}'::uuid]);
            """);
        const string facts = """
            select concat_ws(' ', account.facts_revision, account.chat_muted_until, account.chat_mute_reason, filter.revision, filter.blocked)
            from accounts account
            join social_block_filters filter on filter.account_id = account.id
            where account.normalized_username = 'MUTED_PLAYER';
            """;
        var known = await game.Directory.ExecuteScalarStringAsync(facts);
        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(account, game.First, hero));

        await game.RestoreAsync(ClosedDatabases.Directory);
        Assert.Null(await game.Directory.ExecuteScalarStringAsync(facts));
        await OpenAsync(game);

        Assert.NotNull(known);
        Assert.Equal(known, await game.Directory.ExecuteScalarStringAsync(facts));
        Assert.Equal(1, await game.Directory.ExecuteScalarIntAsync(
            $"select count(*) from social_account_changes where account_id = '{account.AccountId}';"));

        // The group that never heard of them hears it with the next join.
        await MovingHeroes.LeaveAsync(
            game.Second, await game.EnterAsync(await game.LogInAsync("muted"), game.Second, hero));
        Assert.Equal(1, await game.Second.Context.ExecuteScalarIntAsync(
            $"""
            select count(*) from simulation_accounts
            where account_id = '{account.AccountId}' and chat_mute_reason = 'spam' and blocked_accounts = array['{blocked}'::uuid];
            """));
    }

    // Somebody else checks and opens the databases while a check is at any of its calls, and the
    // players come back at once. The check that was overtaken changes nothing any more.
    [PostgresIntegrationFact]
    public async Task ACheckThatWasOvertakenChangesNothing()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (_, giver) = await MovingHeroes.CreateHeroAsync(game, "giver");
        var (_, hero) = await MovingHeroes.CreateHeroAsync(game, "overtaken");
        var ring = await FindAsync(game.First, giver, "fixture.ring");
        await game.First.Context.SaveDatabaseAsync();
        await PlaceAsync(
            game.First, ring, (await new ItemScenarioWorld(game.First.Context).LoadStateAsync(hero)).BankContainerId, 20);
        await MovingHeroes.LeaveAsync(
            game.Second, await game.EnterAsync(await game.LogInAsync("overtaken"), game.Second, hero));

        for (var moment = 1; ; moment++)
        {
            await game.RestoreAsync(ShardGroups.First);
            await game.Databases.CloseAsync([ClosedDatabases.Directory], CancellationToken.None);
            var calls = 0;
            AuthenticatedAccount? login = null;
            ConsumedSimulationJoinTicketResponse? session = null;
            var opened = string.Empty;
            foreach (var group in game.Groups)
            {
                group.FromDirectory.OnTheWay = async _ =>
                {
                    if (++calls != moment)
                    {
                        return;
                    }

                    Assert.True((await game.Opening.RunAsync(CancellationToken.None)).IsOpen);
                    login = await game.LogInAsync("overtaken");
                    session = await game.EnterAsync(login, moment % 2 == 0 ? game.First : game.Second, hero);
                    opened = await StateAsync(game);
                };
            }

            var report = await game.Opening.RunAsync(CancellationToken.None);
            foreach (var group in game.Groups)
            {
                group.FromDirectory.OnTheWay = null;
            }

            Assert.True(report.IsOpen, string.Join("\n", report.Problems));
            if (session is null)
            {
                Assert.InRange(moment, 15, 100);
                break;
            }

            var home = moment % 2 == 0 ? game.First : game.Second;
            Assert.Equal(opened, await StateAsync(game));
            Assert.Equal("1", await LoginsAsync(game, login!.SessionId));
            Assert.Null(await DifferenceAsync(home, session));
            Assert.Equal(0, await HoldsAsync(game));
            await MovingHeroes.LeaveAsync(home, session);
            await MovingHeroes.AssertAtHomeAsync(game);

            // Otherwise the character would have moved too often.
            await game.Directory.ExecuteAsync(
                "update character_moves set started_at = started_at - interval '1 hour', ended_at = ended_at - interval '1 hour';");
        }
    }

    // A database that is closed again during a check needs a check of its own.
    [PostgresIntegrationFact]
    public async Task ACheckOpensOnlyWhatItSaw()
    {
        await using var game = await SplitGameService.CreateAsync();
        await MovingHeroes.CreateHeroAsync(game, "seen");
        await game.Databases.CloseAsync([ShardGroups.First], CancellationToken.None);
        var before = game.Groups.Sum(group => group.FromDirectory.Calls.Count);
        Assert.True((await game.Opening.RunAsync(CancellationToken.None)).IsOpen);
        var calls = game.Groups.Sum(group => group.FromDirectory.Calls.Count) - before;
        foreach (var name in new[] { ShardGroups.First, "group-2" })
        {
            await game.Databases.CloseAsync([ShardGroups.First], CancellationToken.None);
            var left = calls;
            foreach (var group in game.Groups)
            {
                group.FromDirectory.OnTheWay = _ => --left == 0
                    ? game.Databases.CloseAsync([name], CancellationToken.None)
                    : Task.CompletedTask;
            }

            var report = await game.Opening.RunAsync(CancellationToken.None);

            Assert.False(report.IsOpen);
            Assert.NotEmpty(report.Problems);
            Assert.True((await game.Databases.ReadAsync(CancellationToken.None)).ContainsKey(name));
            foreach (var group in game.Groups)
            {
                group.FromDirectory.OnTheWay = null;
            }

            await OpenAsync(game);
        }
    }

    // A character whose own group cannot take it now waits, as it does while the game is open, and
    // keeps nobody else out. What it passed on or got in the lost seconds is there once all the same.
    [PostgresIntegrationFact]
    public async Task ACharacterThatNoGroupCanTakeKeepsNothingClosed()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero, sword) = await LoseAnArrivalAsync(game);
        await OpenAsync(game);

        Assert.Equal(1, await game.Directory.ExecuteScalarIntAsync("select count(*) from character_moves where ended_at is null;"));
        Assert.Null(await PlaceOfAsync(game, sword));
        Assert.Equal(0, await HoldsAsync(game));
        Assert.Equal(
            StatusCodes.Status503ServiceUnavailable, (await game.JoinAsync(account, game.First, hero)).StatusCode);

        await OfferEverythingAsync(game);
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        Assert.StartsWith("group-2 ", await PlaceOfAsync(game, sword), StringComparison.Ordinal);
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The group fails at the package every time, and the players of every other character play on.
    [PostgresIntegrationFact]
    public async Task AMoveThatAlwaysFailsKeepsNothingClosed()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "fails");
        var line = MoveFaults.Lose(game, MoveFaults.Steps[4], LineFault.LosesTheRequest);
        await game.JoinAsync(account, game.Second, hero);
        await game.Databases.CloseAsync([ClosedDatabases.Directory], CancellationToken.None);
        line.Choose = call => call.Method == nameof(IGroupMoves.UnpackAsync) ? LineFault.Fails : null;

        await OpenAsync(game);
        Assert.Equal(1, await game.Directory.ExecuteScalarIntAsync("select count(*) from character_moves where ended_at is null;"));

        line.Choose = null;
        account = await game.LogInAsync("fails");
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // Its home went back to before the character, whose birth is gone too, and fails at the move that
    // would leave it. Opened now, nobody would hear that the character is missing.
    [PostgresIntegrationFact]
    public async Task AFailedMoveOfACharacterThatNobodyHasKeepsTheDatabasesClosed()
    {
        await using var game = await SplitGameService.CreateAsync();
        await game.First.Context.SaveDatabaseAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "nobody");
        await game.Directory.ExecuteAsync($"update account_characters set birth_look = null where id = '{hero}';");
        MoveFaults.Lose(game, MoveFaults.Steps[3], LineFault.LosesTheRequest);
        await game.JoinAsync(account, game.Second, hero);
        await game.RestoreAsync(ShardGroups.First);
        game.First.FromDirectory.Choose = call => call.Method == nameof(IGroupMoves.CancelAsync) ? LineFault.Fails : null;

        Assert.False((await game.Opening.RunAsync(CancellationToken.None)).IsOpen);

        game.First.FromDirectory.Choose = null;
        await OpenAsync(game);
        Assert.Equal(
            $"{hero} character_missing",
            await game.Directory.ExecuteScalarStringAsync(
                "select concat_ws(' ', character_id, reason) from character_holds;"));
    }

    // The package would bring an older copy of an item to the game after the opening. It stays where
    // it is until support put that right, and nobody else waits for it.
    [PostgresIntegrationFact]
    public async Task ACharacterWhosePackageIsOutdatedIsHeld()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero, sword) = await LoseAnArrivalAsync(game);
        await game.First.Context.ExecuteAsync($"update item_instances set move_count = 9 where id = '{sword}';");
        await OpenAsync(game);

        Assert.Equal(
            CharacterHolds.PackageOutdated,
            await game.Directory.ExecuteScalarStringAsync("select reason from character_holds where released_at is null;"));
        await OfferEverythingAsync(game);
        await MovingHeroes.AgeMovesAsync(game);
        await game.Moves.ResumeAsync(CancellationToken.None);
        Assert.Equal(1, await game.Directory.ExecuteScalarIntAsync("select count(*) from character_moves where ended_at is null;"));
        Assert.Equal(CharacterHolds.ClosedCode, (await game.JoinAsync(account, game.Second, hero)).Error?.Code);

        await game.First.Context.ExecuteAsync($"update item_instances set move_count = 0 where id = '{sword}';");
        await game.Directory.ExecuteAsync(
            "update character_holds set released_at = now(), release_note = 'put right' where released_at is null;");
        await game.Databases.CloseAsync([ShardGroups.First], CancellationToken.None);
        await OpenAsync(game);
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        Assert.StartsWith("group-2 ", await PlaceOfAsync(game, sword), StringComparison.Ordinal);
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // A character came to the first group with a sword that somebody else had there before, and the
    // group went back to that moment. Its release does not offer an item of the package any more.
    private static async Task<(AuthenticatedAccount Account, Guid CharacterId, Guid SwordId)> LoseAnArrivalAsync(
        SplitGameService game)
    {
        var (_, giver) = await MovingHeroes.CreateHeroAsync(game, "giver");
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "stuck");
        var sword = await FindAsync(game.First, giver, "fixture.sword");
        await game.First.Context.SaveDatabaseAsync();
        await PlaceAsync(
            game.First, sword, (await new ItemScenarioWorld(game.First.Context).LoadStateAsync(hero)).BankContainerId, 20);
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        const string retire = "update item_definitions set is_active = false where id = 'fixture.ring';";
        game.First.FromDirectory.OnTheWay = async call =>
        {
            if (call.Method == nameof(IGroupMoves.UnpackAsync))
            {
                await game.First.Context.ExecuteAsync(retire);
                await game.Second.Context.ExecuteAsync(retire);
            }
        };
        Assert.Equal(
            StatusCodes.Status503ServiceUnavailable, (await game.JoinAsync(account, game.First, hero)).StatusCode);
        game.First.FromDirectory.OnTheWay = null;

        await game.RestoreAsync(ShardGroups.First);
        await game.First.Context.ExecuteAsync(retire);
        return (account, hero, sword);
    }

    private static async Task OfferEverythingAsync(SplitGameService game)
    {
        foreach (var group in game.Groups)
        {
            await group.Context.ExecuteAsync("update item_definitions set is_active = true;");
        }
    }

    // The databases open when a character that is held has left the World. The player loses the
    // connection and not the login, also when the check runs again meanwhile.
    [PostgresIntegrationFact]
    public async Task AHeldCharacterLeavesBeforeTheDatabasesOpen()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "rich");
        await game.First.Context.SaveDatabaseAsync();
        await game.First.Context.SetCurrencyAsync(hero, 24_345);
        var session = await game.EnterAsync(account, game.Second, hero);

        await game.RestoreAsync(ShardGroups.First);
        await AssertStaysClosedAsync();
        Assert.NotNull(await DifferenceAsync(game.Second, session));
        await game.Databases.CloseAsync([ClosedDatabases.Directory], CancellationToken.None);
        await AssertStaysClosedAsync();
        Assert.Equal("1", await LoginsAsync(game, account.SessionId));
        Assert.Equal(1, await HoldsAsync(game));

        await game.Second.ReleaseAsync(session);
        await OpenAsync(game);
        await game.Second.Context.ReportPlaysAsync();
        account = await game.LogInAsync("rich");
        Assert.Equal(CharacterHolds.ClosedCode, (await game.JoinAsync(account, game.Second, hero)).Error?.Code);

        async Task AssertStaysClosedAsync()
        {
            var report = await game.Opening.RunAsync(CancellationToken.None);
            Assert.False(report.IsOpen);
            Assert.Contains(report.Problems, problem => problem.Contains($"{hero} is held", StringComparison.Ordinal));
        }
    }

    // The directory did not hear yet that the player left, or that the player never came.
    [PostgresIntegrationFact]
    public async Task AHeldCharacterThatHasLeftKeepsNothingClosed()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "rich");
        await game.First.Context.SaveDatabaseAsync();
        await game.First.Context.SetCurrencyAsync(hero, 24_345);
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        Assert.True((await game.JoinAsync(account, game.Second, hero)).Succeeded);

        await game.RestoreAsync(ShardGroups.First);
        await OpenAsync(game);

        Assert.Equal(1, await HoldsAsync(game));
        Assert.Equal(0, await game.Directory.ExecuteScalarIntAsync(
            "select count(*) from account_plays where ended_at is null;"));
    }

    // A join that is under way when its character is held is finished first, so whoever ends the plays
    // of held characters afterwards finds it.
    [PostgresIntegrationFact]
    public async Task AHoldWaitsForAJoinOfItsAccount()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "joining");
        await game.Databases.CloseAsync([ShardGroups.First], CancellationToken.None);
        var closings = await game.Databases.ReadAsync(CancellationToken.None);
        await using var join = await HeldRowLock.AccountAsync(game.Directory, account.AccountId);

        var holding = game.Holds.StoreAsync(
            [new CharacterHold(hero, Guid.NewGuid(), CharacterHolds.AmountsDiffer, new { })], closings, CancellationToken.None);
        await HeldRowLock.ReachedAsync(() => HeldRowLock.IsWaitedForAsync(game.Directory));
        Assert.Equal(0, await HoldsAsync(game));

        await join.CommitAsync();
        await holding;
        Assert.Equal(1, await HoldsAsync(game));
    }

    // The player came back to a play that had been left behind, and ended the one with the other
    // character for it. The directory forgot both, and the round that ends such plays must not end
    // this one.
    [PostgresIntegrationFact]
    public async Task APlayThatWentOnInTheLostSecondsIsNoLongerLeftBehind()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "returned");
        await game.EnterAsync(account, game.First, hero);
        await game.Directory.ExecuteAsync("update account_plays set left_behind_at = now() where ended_at is null;");
        var other = await game.CreateCharacterAsync(account, game.Second, "Other");
        var played = await game.EnterAsync(account, game.Second, other);
        await game.Directory.SaveDatabaseAsync();
        await MovingHeroes.LeaveAsync(game.Second, played);
        var session = await game.EnterAsync(account, game.First, hero);
        const string leftBehind =
            "select count(*) from account_plays where ended_at is null and left_behind_at is not null;";
        Assert.Equal(0, await game.Directory.ExecuteScalarIntAsync(leftBehind));

        await game.RestoreAsync(ClosedDatabases.Directory);
        Assert.Equal(1, await game.Directory.ExecuteScalarIntAsync(leftBehind));
        await OpenAsync(game);

        Assert.Equal(0, await game.Directory.ExecuteScalarIntAsync(leftBehind));
        await game.Plays.SweepAsync(CancellationToken.None);
        Assert.Null(await DifferenceAsync(game.First, session));
        Assert.Equal("1", await LoginsAsync(game, account.SessionId));
        await MovingHeroes.LeaveAsync(game.First, session);
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The database is closed after the join looked and before the character gets its first home.
    [PostgresIntegrationFact]
    public async Task AFirstJoinDuringAClosingSaysToTryAgain()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("newborn");
        var hero = await game.CreateCharacterAsync(account, "Newborn");
        game.Second.FromDirectory.OnTheWay = _ => game.Databases.CloseAsync(["group-2"], CancellationToken.None);

        var refused = await game.JoinAsync(account, game.Second, hero);

        game.Second.FromDirectory.OnTheWay = null;
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, refused.StatusCode);
        await OpenAsync(game);
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // Who lives in a group that is open plays on while another one is closed, and a new character
    // may begin there. Nobody comes to the closed one, and nobody leaves a home.
    [PostgresIntegrationFact]
    public async Task OnlyTheClosedGroupIsClosed()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "home");
        var (away, guest) = await MovingHeroes.CreateHeroAsync(game, "guest");
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(away, game.Second, guest));
        var newborn = await game.CreateCharacterAsync(await game.RegisterAsync("fresh"), "Fresh");
        var fresh = await game.LogInAsync("fresh");
        await game.Databases.CloseAsync(["group-2"], CancellationToken.None);

        foreach (var (player, group, character) in new[]
        {
            (account, game.Second, hero), (away, game.Second, guest), (away, game.First, guest),
            (fresh, game.Second, newborn)
        })
        {
            Assert.Equal(StatusCodes.Status503ServiceUnavailable, (await game.JoinAsync(player, group, character)).StatusCode);
        }

        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(account, game.First, hero));
        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(fresh, game.First, newborn));
        Assert.Equal(0, await game.Moves.ResumeAsync(CancellationToken.None));

        // While the directory is closed, nobody begins to play anywhere, and nobody asks it anything.
        await game.Databases.CloseAsync([ClosedDatabases.Directory], CancellationToken.None);
        Assert.Equal(
            StatusCodes.Status503ServiceUnavailable, (await game.JoinAsync(account, game.First, hero)).StatusCode);
        var refusal = await Assert.ThrowsAsync<ServiceUnavailableException>(() => game.LogInAsync("home"));
        Assert.Equal(ClosedDatabases.ClosedCode, refusal.Code);
        await Assert.ThrowsAsync<ServiceUnavailableException>(() => game.Directory.Services
            .GetRequiredService<IDirectoryNotes>().ReadAsync(ShardGroups.First, [], 1, CancellationToken.None));

        await OpenAsync(game);
        await MovingHeroes.LeaveAsync(
            game.Second, await game.EnterAsync(await game.LogInAsync("home"), game.Second, hero));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The World of a closed group empties before the group opens.
    [PostgresIntegrationFact]
    public async Task AClosedGroupOpensOnlyWithoutPlayers()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "inside");
        var session = await game.EnterAsync(account, game.First, hero);
        await game.Databases.CloseAsync([ShardGroups.First], CancellationToken.None);

        var report = await game.Opening.RunAsync(CancellationToken.None);
        Assert.False(report.IsOpen);
        Assert.Contains(report.Problems, problem => problem.Contains("1 players", StringComparison.Ordinal));
        Assert.NotNull(await DifferenceAsync(game.First, session));

        await game.First.ReleaseAsync(session);
        await OpenAsync(game);
        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(account, game.First, hero));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The group settles one of the two plays, so its answer leaves the other one out. Nobody would
    // ask about that one later, so the databases stay closed until the group says how it stands.
    [PostgresIntegrationFact]
    public async Task ThePlayThatAnAnswerLeavesOutKeepsTheDatabasesClosed()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (stuck, stuckHero) = await MovingHeroes.CreateHeroAsync(game, "leftout");
        var (other, otherHero) = await MovingHeroes.CreateHeroAsync(game, "answered");
        Assert.True((await game.JoinAsync(stuck, game.First, stuckHero)).Succeeded);
        Assert.True((await game.JoinAsync(other, game.First, otherHero)).Succeeded);
        await game.Databases.CloseAsync([ClosedDatabases.Directory], CancellationToken.None);

        await using (var held = await HeldRowLock.BeginAsync(game.First.Context))
        {
            await held.ExecuteAsync(
                $"select 1 from simulation_accounts where account_id = '{stuck.AccountId}' for update;");
            var report = await game.Opening.RunAsync(CancellationToken.None);

            Assert.False(report.IsOpen);
            Assert.Contains(report.Problems, problem => problem.Contains("did not settle 1 plays", StringComparison.Ordinal));
        }

        await OpenAsync(game);
        Assert.Equal(0, await game.Directory.ExecuteScalarIntAsync(
            "select count(*) from account_plays where ended_at is null;"));
    }

    // Players who move, trade, throw away and die on lines that lose calls, and one database that
    // goes back to some moment in between. Every item is there once, and only a stack may be missing
    // that no hold names, because a hold counts stacks. Whatever ended in a database that did not go
    // back stays gone, and no gold appears without a hold.
    [PostgresIntegrationFact]
    public async Task AnyDatabaseGoesBackToAnyMoment()
    {
        await using var game = await SplitGameService.CreateAsync();
        string[] databases = [ClosedDatabases.Directory, ShardGroups.First, "group-2"];
        var players = new List<(string Name, Guid CharacterId)>();
        for (var index = 0; index < 5; index++)
        {
            var name = $"any{(char)('a' + index)}";
            players.Add((name, (await MovingHeroes.CreateHeroAsync(game, name)).CharacterId));
        }

        for (var round = 0; round < 3; round++)
        {
            await game.Directory.ExecuteAsync(
                "update character_holds set released_at = now(), release_note = 'next round' where released_at is null;");
            var followed = await ItemsAsync(game, "definition_id in (select id from item_definitions where maximum_stack_size = 1)");
            var gold = await GoldAsync(game);
            var database = databases[Random.Shared.Next(databases.Length)];
            const int events = 24;
            var saved = Random.Shared.Next(events);
            var story = new List<string>();
            foreach (var group in game.Groups)
            {
                group.FromDirectory.Choose = _ => Random.Shared.Next(12) switch
                {
                    0 => LineFault.LosesTheRequest,
                    1 => LineFault.LosesTheAnswer,
                    _ => LineFault.None
                };
            }

            for (var number = 0; number < events; number++)
            {
                if (number == saved)
                {
                    await game.ContextOf(database).SaveDatabaseAsync();
                    story.Add($"saved {database}");
                }

                story.Add(await PlaySomethingAsync(game, players));
            }

            foreach (var group in game.Groups)
            {
                group.FromDirectory.Choose = null;
            }

            HashSet<Guid> ended = [];
            HashSet<Guid> endedForGood = [];
            foreach (var group in game.Groups)
            {
                var ofGroup = await IdsAsync(group.Context, "select item_instance_id from item_destructions;");
                ended.UnionWith(ofGroup);
                if (group.Id != database)
                {
                    endedForGood.UnionWith(ofGroup);
                }
            }

            await game.RestoreAsync(database);
            await OpenAsync(game);

            var told = $"\n{string.Join("\n", story)}";
            var living = await ItemsAsync(game);
            var missing = await IdsAsync(
                game.Directory,
                """
                select (item ->> 'itemId')::uuid
                from character_holds, jsonb_array_elements(details -> 'missing') item
                where released_at is null;
                """);
            Assert.True(living.Count == living.Distinct().Count(), $"An item is there twice:{told}");
            var lost = followed.Except(ended).Except(living).Except(missing).ToArray();
            Assert.True(lost.Length == 0, $"{string.Join(", ", lost)} is gone:{told}");
            Assert.True(!living.Intersect(endedForGood).Any(), $"An item that ended is back:{told}");
            Assert.True(await HoldsAsync(game) > 0 || await GoldAsync(game) == gold, $"There is other gold:{told}");
            await MovingHeroes.AssertAtHomeAsync(game);
        }
    }

    // Saves the database right before the call of the move with this number. The last number is after
    // all of them.
    private static async Task<T> SaveDuringAsync<T>(
        SplitGameService game,
        string database,
        int moment,
        Func<Task<T>> play)
    {
        if (moment == MoveFaults.Steps.Length)
        {
            return await play();
        }

        var step = MoveFaults.Steps[moment];
        var line = (step.AtTheTarget ? game.Second : game.First).FromDirectory;
        var number = line.CallsOf(step.Method).Count + step.Number;
        var isSaved = false;
        line.OnTheWay = async call =>
        {
            if (call.Method == step.Method && line.CallsOf(step.Method).Count == number)
            {
                await game.ContextOf(database).SaveDatabaseAsync();
                isSaved = true;
            }
        };
        var result = await play();
        line.OnTheWay = null;
        Assert.True(isSaved);
        return result;
    }

    // The check opens the databases, and another one right after it finds nothing to do.
    private static async Task OpenAsync(SplitGameService game)
    {
        var closed = await game.Databases.ReadAsync(CancellationToken.None);
        Assert.NotEmpty(closed);
        var report = await game.Opening.RunAsync(CancellationToken.None);
        Assert.True(report.IsOpen, string.Join("\n", report.Problems));

        var opened = await StateAsync(game);
        await game.Databases.CloseAsync([.. closed.Keys], CancellationToken.None);
        report = await game.Opening.RunAsync(CancellationToken.None);
        Assert.True(report.IsOpen, string.Join("\n", report.Problems));
        Assert.Equal(opened, await StateAsync(game));
    }

    // Everything that a check may change.
    private static async Task<string> StateAsync(SplitGameService game)
    {
        var directory = await game.Directory.ExecuteScalarStringAsync(
            """
            select concat_ws(E'\n',
                (select string_agg(row::text, E'\n' order by id) from account_characters row),
                (select string_agg(row::text, E'\n' order by id) from character_moves row),
                (select string_agg(row::text, E'\n' order by id) from account_plays row),
                (select string_agg(row::text, E'\n' order by character_id, source_id) from character_holds row),
                (select string_agg(concat_ws(' ', id, facts_revision), E'\n' order by id) from accounts));
            """);
        return $"{directory}\n{await MovingHeroes.InventoryAsync(game)}";
    }

    private static Task<int> HoldsAsync(SplitGameService game)
    {
        return game.Directory.ExecuteScalarIntAsync("select count(*) from character_holds where released_at is null;");
    }

    private static async Task<Guid> FindAsync(
        SplitShardGroup group,
        Guid characterId,
        string definitionId,
        string condition = "true")
    {
        return Guid.Parse((await group.Context.ExecuteScalarStringAsync(
            $"""
            select item.id::text
            from characters character
            join item_instances item on item.definition_id = '{definitionId}'
            left join item_containers container on container.id = item.container_id
            left join item_instances bag on bag.id = container.bound_bag_item_instance_id
            left join item_containers outer_container on outer_container.id = bag.container_id
            where character.id = '{characterId}'
              and character.id in (
                  item.equipped_character_id, container.owner_character_id, bag.equipped_character_id,
                  outer_container.owner_character_id)
              and {condition}
            order by item.id
            limit 1;
            """))!);
    }

    // Hands an item over, as a trade would, without the operations of one.
    private static async Task PlaceAsync(SplitShardGroup group, Guid itemId, Guid containerId, int slotIndex)
    {
        await group.Context.ExecuteAsync(
            $"""
            update item_instances
            set container_id = '{containerId}', container_slot_index = {slotIndex},
                equipped_character_id = null, equipment_slot_id = null, revision = revision + 1
            where id = '{itemId}';
            """);
    }

    // The group that has the item and how often it moved there, or null when nobody has it.
    private static async Task<string?> PlaceOfAsync(SplitGameService game, Guid itemId)
    {
        var places = new List<string>();
        foreach (var group in game.Groups)
        {
            if (await group.Context.ExecuteScalarStringAsync(
                $"select move_count::text from item_instances where id = '{itemId}';") is { } count)
            {
                places.Add($"{group.Id} {count}");
            }
        }

        return places.Count == 0 ? null : string.Join(", ", places);
    }

    // How many of the logins still work.
    private static Task<string?> LoginsAsync(SplitGameService game, Guid accountSessionId)
    {
        return game.Directory.ExecuteScalarStringAsync(
            $"""
            select count(*)::text from account_sessions
            where id = '{accountSessionId}' and revoked_at is null and expires_at > now();
            """);
    }

    // What the worker hears of the session, or null when the player stays in the World.
    private static async Task<SimulationSessionDifference?> DifferenceAsync(
        SplitShardGroup group,
        ConsumedSimulationJoinTicketResponse session)
    {
        return (await group.Context.CompareSessionsAsync(
            [PostgresIntegrationTestContext.CreateComparisonEntry(session)], group.WorkerId, group.RuntimeId)).SingleOrDefault();
    }

    // One thing that happens in the game, and what it was.
    private static async Task<string> PlaySomethingAsync(
        SplitGameService game,
        IReadOnlyList<(string Name, Guid CharacterId)> players)
    {
        var (name, hero) = players[Random.Shared.Next(players.Count)];
        if (Random.Shared.Next(3) == 0)
        {
            var target = game.Groups[Random.Shared.Next(2)];
            var join = await game.JoinAsync(await game.LogInAsync(name), target, hero);
            if (!join.Succeeded)
            {
                return $"{name} did not come to {target.Id}: {join.Error?.Code}";
            }

            var session = await target.ConsumeAsync(join.Value!);
            Assert.True(session.Succeeded, session.Error?.Message);
            await target.Context.ReportPlaysAsync();
            await MovingHeroes.LeaveAsync(target, session.Value!);
            return $"{name} went to {target.Id}";
        }

        SplitShardGroup? home = null;
        foreach (var group in game.Groups)
        {
            if (await group.Context.ExecuteScalarIntAsync(
                $"select count(*) from characters where id = '{hero}' and moved_away_at is null;") == 1)
            {
                home = group;
            }
        }

        if (home is null)
        {
            return $"{name} is on its way";
        }

        var world = new ItemScenarioWorld(home.Context);
        switch (Random.Shared.Next(5))
        {
            case 0:
                await world.ProcessDeathAsync(hero, home.ShardId);
                return $"{name} died in {home.Id}";
            case 1:
                var partner = players[Random.Shared.Next(players.Count)].CharacterId;
                return partner != hero && await PayAsync(home, hero, partner, 100)
                    ? $"{name} paid {partner} in {home.Id}"
                    : $"{name} kept the gold";
            case 2 when await AnyItemAsync(home, $"owner.character_id = '{hero}' and bag.id is null") is { } thrown:
                await world.DestroyAsync(hero, thrown);
                return $"{name} threw {thrown} away in {home.Id}";
            default:
                if (await AnyItemAsync(home, $"owner.character_id is distinct from '{hero}'") is not { } item)
                {
                    return $"{name} found nothing in {home.Id}";
                }

                var bank = (await world.LoadStateAsync(hero)).BankContainerId;
                var slot = await home.Context.ExecuteScalarIntAsync(
                    $"""
                    select min(slot) from generate_series(5, 60) slot
                    where slot not in (select container_slot_index from item_instances where container_id = '{bank}');
                    """);
                await PlaceAsync(home, item, bank, slot);
                return $"{name} got {item} in {home.Id}";
        }
    }

    // False when the partner lives somewhere else or the gold is not there.
    private static async Task<bool> PayAsync(SplitShardGroup group, Guid from, Guid to, int amount)
    {
        const string currency = "select coalesce(max(currency), -1)::integer from characters where moved_away_at is null and id = ";
        var giver = await group.Context.ExecuteScalarIntAsync($"{currency}'{from}';");
        var taker = await group.Context.ExecuteScalarIntAsync($"{currency}'{to}';");
        if (giver < amount || taker < 0)
        {
            return false;
        }

        await group.Context.SetCurrencyAsync(from, giver - amount);
        await group.Context.SetCurrencyAsync(to, taker + amount);
        return true;
    }

    // An item of the group that is no stack and no bag with something in it, with a character or in
    // a corpse.
    private static async Task<Guid?> AnyItemAsync(SplitShardGroup group, string condition)
    {
        var item = await group.Context.ExecuteScalarStringAsync(
            $"""
            select item.id::text
            from item_instances item
            join item_definitions definition on definition.id = item.definition_id and definition.maximum_stack_size = 1
            left join item_containers container on container.id = item.container_id
            left join item_instances bag on bag.id = container.bound_bag_item_instance_id
            left join item_containers outer_container on outer_container.id = bag.container_id
            cross join lateral (
                select coalesce(
                    item.equipped_character_id, container.owner_character_id, bag.equipped_character_id,
                    outer_container.owner_character_id) as character_id) owner
            where not exists (select 1 from recovery_delivery_items link where link.item_instance_id = item.id)
              and not exists (select 1 from item_instance_policies policy where policy.item_instance_id = item.id)
              and not exists (
                  select 1 from item_containers contents
                  join item_instances inside on inside.container_id = contents.id
                  where contents.bound_bag_item_instance_id = item.id)
              and {condition}
            order by random()
            limit 1;
            """);
        return item is null ? null : Guid.Parse(item);
    }

    private static async Task<IReadOnlyList<Guid>> ItemsAsync(SplitGameService game, string condition = "true")
    {
        var items = new List<Guid>();
        foreach (var group in game.Groups)
        {
            items.AddRange(await IdsAsync(group.Context, $"select id from item_instances where {condition};"));
        }

        return items;
    }

    private static async Task<int> GoldAsync(SplitGameService game)
    {
        var gold = 0;
        foreach (var group in game.Groups)
        {
            gold += await group.Context.ExecuteScalarIntAsync("select coalesce(sum(currency), 0)::integer from characters;");
        }

        return gold;
    }

    private static async Task<IReadOnlyList<Guid>> IdsAsync(PostgresTestContext context, string sql)
    {
        await using var connection = await context.DataSource.OpenConnectionAsync();
        return (await connection.QueryAsync<Guid>(sql)).AsList();
    }
}
