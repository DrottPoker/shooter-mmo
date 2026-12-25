using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Moves;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// How a new character comes to its first home, with a database for the directory and one for each of
// two Shard Groups, as docs/GAME_SERVICE_MODULES.md describes under Moves. A call that is lost
// stands for a process that stopped before it, and a lost answer for one that stopped after the
// other side had committed.
public sealed class FirstJoinIntegrationTests
{
    [PostgresIntegrationFact]
    public async Task TheFirstJoinBringsTheCharacterToTheGroupOfTheShard()
    {
        await using var game = await CreateGameAsync();
        var account = await game.RegisterAsync("newborn");
        var character = await game.CreateCharacterAsync(account, "Newborn");
        Assert.Equal("no home", await HomeAsync(game));
        var born = await ListOneAsync(game, account);
        Assert.Equal(0, await CharactersAsync(game));

        await game.EnterAsync(account, game.Second, character);

        Assert.Equal("group-2 1", await HomeAsync(game));
        Assert.Equal(1, await CharactersAsync(game));
        Assert.Equal(1, await game.Second.Context.ExecuteScalarIntAsync("select count(*) from characters where home_number = 1;"));
        Assert.Equal(0, await PlacesAsync(game.Second));

        // The home shows the character that the directory showed before.
        var home = await ListOneAsync(game, account);
        Assert.True(born.Currency > 0);
        Assert.Equal((born.Name, born.Currency, born.BodyModel, born.Level), (home.Name, home.Currency, home.BodyModel, home.Level));
        Assert.Equal(born.Preview!.Choices, home.Preview!.Choices);
        Assert.Equal(born.Preview.Equipment, home.Preview.Equipment);
        await AssertWholeAsync(game);
    }

    [PostgresIntegrationFact]
    public Task AFirstJoinThatNeverReachedTheGroupGoesOn() => CheckLostAsync(nameof(IGroupPlays.JoinAsync), 1, LineFault.LosesTheRequest);

    [PostgresIntegrationFact]
    public Task AFirstJoinWhosePlaceWasNeverConfirmedGoesOn() => CheckLostAsync(nameof(IGroupPlays.JoinAsync), 1, LineFault.LosesTheAnswer);

    [PostgresIntegrationFact]
    public Task AFirstJoinWhosePackageNeverArrivedGoesOn() => CheckLostAsync(nameof(IGroupMoves.UnpackAsync), 1, LineFault.LosesTheRequest);

    [PostgresIntegrationFact]
    public Task AFirstJoinWhoseArrivalWasNeverConfirmedGoesOn() => CheckLostAsync(nameof(IGroupMoves.UnpackAsync), 1, LineFault.LosesTheAnswer);

    [PostgresIntegrationFact]
    public Task AFirstJoinWhoseTicketWasNeverAskedForGoesOn() => CheckLostAsync(nameof(IGroupPlays.JoinAsync), 2, LineFault.LosesTheRequest);

    [PostgresIntegrationFact]
    public Task AFirstJoinWhoseTicketWasLostGoesOn() => CheckLostAsync(nameof(IGroupPlays.JoinAsync), 2, LineFault.LosesTheAnswer);

    // The call with this number to the method is lost. The next join goes on where that one stopped.
    private static async Task CheckLostAsync(string method, int number, LineFault fault)
    {
        await using var game = await CreateGameAsync();
        var account = await game.RegisterAsync("lost");
        var character = await game.CreateCharacterAsync(account, "Lost");
        var line = game.First.FromDirectory;
        line.Choose = call => call.Method == method && line.CallsOf(method).Count == number ? fault : null;

        var lost = await game.JoinAsync(account, game.First, character);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, lost.StatusCode);
        Assert.Single((await game.Directory.CharacterService.ListAsync(account.AccountId, CancellationToken.None)).Value!);
        line.Choose = null;
        await game.EnterAsync(account, game.First, character);

        Assert.Equal("group-1 1", await HomeAsync(game));
        Assert.Equal(1, await CharactersAsync(game));
        await AssertWholeAsync(game);
    }

    // The player gives up after the group unpacked the character and before anyone heard of it.
    [PostgresIntegrationFact]
    public async Task AMoveThatNobodyGoesOnWithIsResumed()
    {
        await using var game = await CreateGameAsync();
        var account = await game.RegisterAsync("gaveup");
        var character = await game.CreateCharacterAsync(account, "Gaveup");
        var line = game.First.FromDirectory;
        line.Choose = call => call.Method == nameof(IGroupMoves.UnpackAsync) ? LineFault.LosesTheAnswer : null;
        await game.JoinAsync(account, game.First, character);

        Assert.Equal(0, await game.Moves.ResumeAsync(CancellationToken.None));
        await AgeMovesAsync(game);
        Assert.Equal(0, await game.Moves.ResumeAsync(CancellationToken.None));
        Assert.Equal("no home", await HomeAsync(game));
        line.Choose = null;
        Assert.Equal(1, await game.Moves.ResumeAsync(CancellationToken.None));
        Assert.Equal(0, await game.Moves.ResumeAsync(CancellationToken.None));

        Assert.Equal("group-1 1", await HomeAsync(game));
        await AssertWholeAsync(game);
    }

    // With several groups nobody chooses a home for a character that never joined.
    [PostgresIntegrationFact]
    public async Task ACharacterThatNeverJoinedKeepsWaitingForItsHome()
    {
        await using var game = await CreateGameAsync();
        var account = await game.RegisterAsync("waiting");
        await game.CreateCharacterAsync(account, "Waiting");
        await game.Directory.ExecuteAsync("update account_characters set created_at = created_at - interval '1 day';");

        Assert.Equal(0, await game.Moves.ResumeAsync(CancellationToken.None));

        Assert.Equal("no home", await HomeAsync(game));
        Assert.Single((await game.Directory.CharacterService.ListAsync(account.AccountId, CancellationToken.None)).Value!);
    }

    // Any group knows the looks, so one that hangs delays a new character and does not stop it.
    [PostgresIntegrationFact]
    public async Task ACharacterIsCreatedWhileAGroupHangs()
    {
        await using var game = await CreateGameAsync();
        var account = await game.RegisterAsync("hangs");
        game.First.FromDirectory.Fault = LineFault.Hangs;

        Assert.True((await game.Directory.CharacterService.ReadAppearancesAsync(TestContext.Current.CancellationToken)).Succeeded);
        var character = await game.CreateCharacterAsync(account, "Hangs");
        await game.EnterAsync(account, game.Second, character);

        Assert.Equal("group-2 1", await HomeAsync(game));
    }

    // The next group is asked after a while, and the first one that is only slow still counts.
    [PostgresIntegrationFact]
    public async Task ACharacterIsCreatedByASlowGroupWhileTheOtherIsGone()
    {
        await using var game = await CreateGameAsync();
        var account = await game.RegisterAsync("slow");
        game.First.FromDirectory.OnTheWay = _ => Task.Delay(CharacterService.OtherGroupTime + TimeSpan.FromSeconds(1));
        game.Second.FromDirectory.Fault = LineFault.LosesTheRequest;

        await game.CreateCharacterAsync(account, "Slow");

        Assert.Equal("no home", await HomeAsync(game));
    }

    // The same package comes again, also after the character has played.
    [PostgresIntegrationFact]
    public async Task APackageThatComesAgainChangesNothing()
    {
        await using var game = await CreateGameAsync();
        var account = await game.RegisterAsync("again");
        var character = await game.CreateCharacterAsync(account, "Again");
        var session = await game.EnterAsync(account, game.First, character);
        var unpack = Assert.Single(game.First.FromDirectory.CallsOf(nameof(IGroupMoves.UnpackAsync)));
        await game.First.Context.ExecuteAsync("update characters set level = 7;");

        await Task.WhenAll(unpack.SendAgainAsync(), unpack.SendAgainAsync());
        await game.First.ReleaseAsync(session);
        await game.First.Context.ReportPlaysAsync();

        Assert.Equal(7, (await ListOneAsync(game, account)).Level);
        Assert.Equal("group-1 1", await HomeAsync(game));
        await AssertWholeAsync(game);
    }

    // The directory was away for so long that the group has forgotten the move.
    [PostgresIntegrationFact]
    public async Task AMoveThatTheGroupForgotIsStillConfirmed()
    {
        await using var game = await CreateGameAsync();
        var account = await game.RegisterAsync("forgotten");
        var character = await game.CreateCharacterAsync(account, "Forgotten");
        var line = game.First.FromDirectory;
        line.Choose = call => call.Method == nameof(IGroupMoves.UnpackAsync) ? LineFault.LosesTheAnswer : null;
        await game.JoinAsync(account, game.First, character);
        line.Choose = null;
        await game.First.Context.ExecuteAsync("delete from character_arrivals;");
        await AgeMovesAsync(game);

        Assert.Equal(1, await game.Moves.ResumeAsync(CancellationToken.None));

        Assert.Equal("group-1 1", await HomeAsync(game));
        Assert.Equal(1, await CharactersAsync(game));
        await game.EnterAsync(account, game.First, character);
        await AssertWholeAsync(game);
    }

    // A package that was damaged on its way leaves nothing behind, so the same move still arrives.
    [PostgresIntegrationFact]
    public async Task ADamagedPackageIsNotUnpacked()
    {
        await using var game = await CreateGameAsync();
        var account = await game.RegisterAsync("damaged");
        var character = await game.CreateCharacterAsync(account, "Damaged");
        var line = game.First.FromDirectory;
        line.Choose = call => call.Method == nameof(IGroupMoves.UnpackAsync) ? LineFault.LosesTheRequest : null;
        await game.JoinAsync(account, game.First, character);
        var sent = (CharacterArrival)Assert.Single(line.CallsOf(nameof(IGroupMoves.UnpackAsync))).Arguments[0]!;
        var damaged = sent with { Package = sent.Package with { Content = sent.Package.Content + " " } };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            game.First.Context.Services.GetRequiredService<IGroupMoves>().UnpackAsync(damaged, CancellationToken.None));

        Assert.Equal(0, await CharactersAsync(game));
        Assert.Equal(0, await game.First.Context.ExecuteScalarIntAsync("select count(*) from character_arrivals;"));
        line.Choose = null;
        await game.EnterAsync(account, game.First, character);
        Assert.Equal("group-1 1", await HomeAsync(game));
    }

    // Another join ended the play while this one waited for its place, and chose another Shard.
    [PostgresIntegrationFact]
    public async Task AJoinWhosePlayEndedMovesNobody()
    {
        await using var game = await CreateGameAsync();
        var account = await game.RegisterAsync("overtaken");
        var character = await game.CreateCharacterAsync(account, "Overtaken");

        var move = await game.Moves.BringAsync(
            character, game.Shards.Find("group-1")!, playId: Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(MoveOutcome.Settled, move.Outcome);
        Assert.Equal("no home", await HomeAsync(game));
        Assert.Equal(0, await game.Directory.ExecuteScalarIntAsync("select count(*) from character_moves;"));
    }

    // The player starts three clients and chooses a Shard in each group. The last one that gets
    // through decides, and none of them leaves anything in the way of the next join.
    [PostgresIntegrationFact]
    public async Task SeveralFirstJoinsAtOnceGiveOneHome()
    {
        await using var game = await CreateGameAsync();
        for (var round = 0; round < 10; round++)
        {
            var name = $"twice{(char)('a' + round)}";
            var account = await game.RegisterAsync(name);
            var character = await game.CreateCharacterAsync(account, name);

            await Task.WhenAll(
                game.JoinAsync(account, game.First, character),
                game.JoinAsync(account, game.Second, character),
                game.JoinAsync(account, game.First, character));

            Assert.Equal(round + 1, await CharactersAsync(game));
            var later = await game.JoinAsync(account, game.Groups[round % 2], character);
            Assert.True(later.Succeeded, later.Error?.Message);
        }

        await AssertWholeAsync(game);
    }

    // Nobody moves to a Shard that has no room.
    [PostgresIntegrationFact]
    public async Task AFullShardLeavesTheCharacterWithoutAHome()
    {
        await using var game = await CreateGameAsync();
        var account = await game.RegisterAsync("full");
        var character = await game.CreateCharacterAsync(account, "Full");
        var other = await game.RegisterAsync("first");
        await game.EnterAsync(other, game.First, await game.CreateCharacterAsync(other, game.First, "First"));
        await game.First.Context.ExecuteAsync("update simulation_workers set max_connections = 1;");

        var refused = await game.JoinAsync(account, game.First, character);

        Assert.Equal("shard_unavailable", refused.Error!.Code);
        Assert.Equal("group-1 1, no home", await HomeAsync(game));
        Assert.Equal(0, await game.Directory.ExecuteScalarIntAsync(
            $"select count(*) from account_plays where account_id = '{account.AccountId}';"));
        Assert.Equal(1, await game.Directory.ExecuteScalarIntAsync("select count(*) from character_moves;"));

        // The other Shard has room.
        await game.EnterAsync(account, game.Second, character);
        Assert.Equal("group-1 1, group-2 1", await HomeAsync(game));
    }

    // The last place belongs to the character that is on its way, until its join is over.
    [PostgresIntegrationFact]
    public async Task ThePlaceIsKeptWhileTheCharacterMovesIn()
    {
        await using var game = await CreateGameAsync();
        var account = await game.RegisterAsync("keeps");
        var character = await game.CreateCharacterAsync(account, "Keeps");
        var other = await game.RegisterAsync("comes");
        var otherCharacter = await game.CreateCharacterAsync(other, game.First, "Comes");
        await game.First.Context.ExecuteAsync("update simulation_workers set max_connections = 1;");
        string? between = null;
        bool? listedOnline = null;
        game.First.FromDirectory.OnTheWay = async call =>
        {
            if (call.Method == nameof(IGroupMoves.UnpackAsync))
            {
                between = (await game.JoinAsync(other, game.First, otherCharacter)).Error?.Code;
                listedOnline = (await game.First.Context.ShardService.ListShardsAsync(CancellationToken.None))
                    .Value!.Single(shard => shard.Id == game.First.ShardId).IsOnline;
            }
        };

        var ticket = await game.JoinAsync(account, game.First, character);

        Assert.True(ticket.Succeeded, ticket.Error?.Message);
        Assert.Equal("shard_unavailable", between);
        Assert.False(listedOnline);
        Assert.Equal(0, await PlacesAsync(game.First));
    }

    // A place that nobody came for is free again after a minute, also before the sweep.
    [PostgresIntegrationFact]
    public async Task APlaceThatNobodyCameForIsFreeAgain()
    {
        await using var game = await CreateGameAsync();
        var account = await game.RegisterAsync("nobody");
        var character = await game.CreateCharacterAsync(account, "Nobody");
        var other = await game.RegisterAsync("comes");
        var otherCharacter = await game.CreateCharacterAsync(other, game.First, "Comes");
        await game.First.Context.ExecuteAsync("update simulation_workers set max_connections = 1;");
        game.First.FromDirectory.Choose =
            call => call.Method == nameof(IGroupMoves.UnpackAsync) ? LineFault.LosesTheRequest : null;
        await game.JoinAsync(account, game.First, character);
        Assert.Equal("shard_unavailable", (await game.JoinAsync(other, game.First, otherCharacter)).Error!.Code);

        await game.First.Context.ExecuteAsync(
            "update simulation_plays set reserved_until = reserved_until - interval '61 seconds' where reserved_until is not null;");

        Assert.True((await game.JoinAsync(other, game.First, otherCharacter)).Succeeded);
    }

    // The group runs another version that does not know the look. The refusal stands for this move,
    // so a late request can never bring the character there, and the next move has a new number.
    [PostgresIntegrationFact]
    public async Task ARefusedPackageNeverArrivesLater()
    {
        await using var game = await CreateGameAsync();
        var account = await game.RegisterAsync("unknown");
        var character = await game.CreateCharacterAsync(account, "Unknown");
        var look = await game.Directory.ExecuteScalarStringAsync("select birth_look::text from account_characters;");
        await game.Directory.ExecuteAsync(
            "update account_characters set birth_look = jsonb_set(birth_look, '{bodyModel}', '\"another\"');");

        var refused = await game.JoinAsync(account, game.First, character);
        Assert.Equal("shard_not_updated", refused.Error!.Code);
        await game.First.FromDirectory.CallsOf(nameof(IGroupMoves.UnpackAsync))[0].SendAgainAsync();
        Assert.Equal(0, await CharactersAsync(game));
        Assert.Equal("no home", await HomeAsync(game));
        Assert.Equal(0, await PlacesAsync(game.First));

        // The group remembers it for good, also when it could unpack the package by now.
        await game.First.Context.ExecuteAsync("update character_arrivals set arrived_at = now() - interval '1 year';");
        await RetentionPasses.RunAsync(game.First.Context, TimeSpan.FromDays(1), TimeSpan.FromDays(1));
        Assert.Equal(1, await game.First.Context.ExecuteScalarIntAsync(
            "select count(*) from character_arrivals where refusal_code is not null and content is null;"));

        await game.Directory.ExecuteAsync($"update account_characters set birth_look = '{look}'::jsonb;");
        await game.EnterAsync(account, game.First, character);

        Assert.Equal("group-1 2", await HomeAsync(game));
        await AssertWholeAsync(game);
    }

    // The home does not answer, so character select shows what it said last.
    [PostgresIntegrationFact]
    public async Task CharacterSelectShowsTheLastPreviewOfASilentHome()
    {
        await using var game = await CreateGameAsync();
        var account = await game.RegisterAsync("silent");
        var character = await game.CreateCharacterAsync(account, game.First, "Silent");
        await game.CreateCharacterAsync(account, game.Second, "Loud");
        var session = await game.EnterAsync(account, game.First, character);
        await game.First.Context.ExecuteAsync("update characters set level = 5;");
        await game.First.ReleaseAsync(session);
        await game.First.Context.ReportPlaysAsync();
        await game.First.Context.ExecuteAsync("update characters set level = 6;");
        await game.Second.Context.ExecuteAsync("update characters set level = 9;");

        game.First.FromDirectory.Fault = LineFault.LosesTheAnswer;
        Assert.Equal("Loud 9, Silent 5", await LevelsAsync(game, account));
        game.First.FromDirectory.Fault = LineFault.None;
        Assert.Equal("Loud 9, Silent 6", await LevelsAsync(game, account));
        game.First.FromDirectory.Fault = LineFault.LosesTheRequest;
        game.Second.FromDirectory.Fault = LineFault.LosesTheRequest;
        Assert.Equal("Loud 9, Silent 6", await LevelsAsync(game, account));
    }

    private static async Task<CharacterResponse> ListOneAsync(SplitGameService game, AuthenticatedAccount account)
    {
        return Assert.Single((await game.Directory.CharacterService.ListAsync(account.AccountId, CancellationToken.None)).Value!);
    }

    // Two groups whose new characters get gold once, which the test catalog gives none.
    private static async Task<SplitGameService> CreateGameAsync()
    {
        var game = await SplitGameService.CreateAsync();
        foreach (var group in game.Groups)
        {
            await group.Context.ExecuteAsync("update item_system_settings set starting_currency_balance = 100;");
        }

        return game;
    }

    private static async Task<string> LevelsAsync(SplitGameService game, AuthenticatedAccount account)
    {
        var characters = (await game.Directory.CharacterService.ListAsync(account.AccountId, CancellationToken.None)).Value!;
        return string.Join(", ", characters
            .Select(character => $"{character.Name} {character.Level}")
            .Order(StringComparer.Ordinal));
    }

    private static async Task<string?> HomeAsync(SplitGameService game)
    {
        return await game.Directory.ExecuteScalarStringAsync(
            """
            select string_agg(case when home_number = 0 then 'no home' else home_group || ' ' || home_number end, ', ' order by name)
            from account_characters;
            """);
    }

    // The characters that live in one of the groups.
    private static async Task<int> CharactersAsync(SplitGameService game)
    {
        const string sql = "select count(*) from characters where moved_away_at is null;";
        return await game.First.Context.ExecuteScalarIntAsync(sql) + await game.Second.Context.ExecuteScalarIntAsync(sql);
    }

    // The places that the group keeps for characters on their way.
    private static Task<int> PlacesAsync(SplitShardGroup group)
    {
        return group.Context.ExecuteScalarIntAsync(
            "select count(*) from simulation_plays where reserved_until is not null and ended_at is null;");
    }

    private static Task AgeMovesAsync(SplitGameService game)
    {
        return game.Directory.ExecuteAsync("update character_moves set started_at = started_at - interval '11 seconds';");
    }

    // Everything is where it should be, and every character got what a new one gets once, also when
    // it has moved on since.
    private static async Task AssertWholeAsync(SplitGameService game)
    {
        await MovingHeroes.AssertAtHomeAsync(game);
        var starts = 0;
        foreach (var group in game.Groups)
        {
            starts += await group.Context.ExecuteScalarIntAsync(
                "select count(*) from character_currency_ledger where source_kind = 'starting_balance';");
            Assert.Equal(0, await group.Context.ExecuteScalarIntAsync(
                """
                select count(*)
                from characters character
                where character.moved_away_at is null
                  and (not exists (select 1 from character_item_states state where state.character_id = character.id)
                      or not exists (select 1 from character_appearances look where look.character_id = character.id));
                """));
        }

        Assert.Equal(await CharactersAsync(game), starts);
    }
}
