using System.Net;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.Integration.Tests;

// DirectoryService and GameService as two processes would be, and what goes on when one of them is
// gone.
public sealed class TwoServicesIntegrationTests
{
    [PostgresIntegrationFact]
    public async Task APlayerPlaysAcrossBothServices()
    {
        await using var database = await PostgresIntegrationTestContext.CreateShardGroupAsync();
        await using var services = await TwoServices.CreateAsync(database);
        await services.StartAsync();
        using var player = await services.RegisterAsync("traveller");

        var hero = await player.CreateCharacterAsync("Traveller");
        Assert.Equal(["Traveller"], (await player.ReadCharactersAsync()).Select(character => character.Name));
        var group = new Uri((await player.ReadShardsAsync()).Single(shard => shard.Id == TwoServices.ShardId).GameServiceAddress!);
        var session = await services.EnterAsync(player, hero.Id);
        Assert.False(session.IsReconnect);
        await services.UntilPlaysAsync(hero.Id, "in world");
        var itemId = await services.GrantAsync(hero.Id, slotIndex: 0);
        await services.MoveItemAsync(session, itemId, slotIndex: 3);
        await services.SaveAsync(session, sequence: 1, x: 4f);
        Assert.Equal((HttpStatusCode.OK, null), await player.TryReadItemsAsync(group, hero.Id));

        // A login elsewhere ends this one, which the worker hears from the group.
        using var elsewhere = services.NewPlayer();
        await elsewhere.LogInAsync("traveller");
        SimulationWorkerEnd[] ends = [];
        await TwoServices.UntilAsync(
            async () =>
            {
                ends = [.. (await services.HeartbeatAsync()).SessionChanges
                    .Select(change => new SimulationWorkerEnd(change.SimulationSessionId, change.Facts.AccountSessionEnded))];
                return ends.Length > 0;
            },
            "The worker never heard that the login ended.");
        Assert.Equal(
            new SimulationWorkerEnd(session.SimulationSessionId, SimulationAccountSessionEndCodes.Replaced), Assert.Single(ends));
        Assert.Equal(HttpStatusCode.Unauthorized, (await player.TryDestroyItemAsync(group, hero.Id)).Status);

        // A reconnect goes on with the play that is open.
        var again = await services.EnterAsync(elsewhere, hero.Id);
        Assert.Equal(session.SimulationSessionId, again.SimulationSessionId);
        await services.LeaveAsync(again);
        await services.UntilPlaysAsync(hero.Id, "ended");
        await services.AssertBothSidesAgreeAsync();
    }

    // Whoever is in a World plays on, as docs/GAME_SERVICE_MODULES.md describes under The Login Of A
    // Request To A Group and Plays, and nothing of it is lost.
    [PostgresIntegrationFact]
    public async Task APlayerInAWorldGoesOnWhileTheDirectoryIsGone()
    {
        await using var database = await PostgresIntegrationTestContext.CreateShardGroupAsync();
        await using var services = await TwoServices.CreateAsync(database);
        await services.StartAsync();
        using var staying = await services.RegisterAsync("staying");
        var stayingHero = await staying.CreateCharacterAsync("Staying");
        var stayingSession = await services.EnterAsync(staying, stayingHero.Id);
        using var leaving = await services.RegisterAsync("leaving");
        var leavingHero = await leaving.CreateCharacterAsync("Leaving");
        var leavingSession = await services.EnterAsync(leaving, leavingHero.Id);
        using var arriving = await services.RegisterAsync("arriving");
        var arrivingHero = await arriving.CreateCharacterAsync("Arriving");
        using var outside = await services.RegisterAsync("outside");
        var outsideHero = await outside.CreateCharacterAsync("Outside");
        var itemId = await services.GrantAsync(stayingHero.Id, slotIndex: 0);
        await services.UntilPlaysAsync(stayingHero.Id, "in world");
        await services.UntilPlaysAsync(leavingHero.Id, "in world");
        var ticket = await arriving.JoinAsync(arrivingHero.Id);

        await services.Directory.StopAsync();

        // GameService does not need the directory to start either.
        await services.Game.StopAsync();
        await services.Game.StartAsync();
        Assert.True((await services.Worker.CheckReadinessAsync(TestContext.Current.CancellationToken)).IsReachable);
        Assert.Empty((await services.HeartbeatAsync()).SessionChanges);
        await services.MoveItemAsync(stayingSession, itemId, slotIndex: 5);
        await services.SaveAsync(stayingSession, sequence: 1, x: 7f);
        var arrivingSession = await services.ConsumeAsync(ticket);
        await services.LeaveAsync(leavingSession);

        // The group reads for a player whom it has in the World, and does nothing else for a login
        // that it cannot check.
        var group = services.Game.Address;
        Assert.Equal((HttpStatusCode.OK, null), await staying.TryReadItemsAsync(group, stayingHero.Id));
        Assert.Equal(
            (HttpStatusCode.ServiceUnavailable, "directory_unavailable"),
            await staying.TryDestroyItemAsync(group, stayingHero.Id));
        Assert.Equal(
            (HttpStatusCode.ServiceUnavailable, "directory_unavailable"),
            await outside.TryReadItemsAsync(group, outsideHero.Id));

        // A join begins at the directory, so there is nobody to ask.
        await Assert.ThrowsAsync<HttpRequestException>(() => outside.TryJoinAsync(outsideHero.Id));

        await services.Directory.StartAsync();

        await services.UntilPlaysAsync(leavingHero.Id, "ended");
        await services.UntilPlaysAsync(arrivingHero.Id, "in world");
        await services.UntilPlaysAsync(stayingHero.Id, "in world");
        await services.AssertBothSidesAgreeAsync();
        await services.LeaveAsync(stayingSession);
        await services.LeaveAsync(arrivingSession);
        await services.EnterAsync(outside, outsideHero.Id);
        await services.UntilPlaysAsync(outsideHero.Id, "in world");
        await services.AssertBothSidesAgreeAsync();
    }

    [PostgresIntegrationFact]
    public async Task LoginAndCharacterSelectGoOnWhileTheShardGroupIsGone()
    {
        await using var database = await PostgresIntegrationTestContext.CreateShardGroupAsync();
        await using var services = await TwoServices.CreateAsync(database);
        await services.StartAsync();
        using var player = await services.RegisterAsync("waiting");
        var hero = await player.CreateCharacterAsync("Waiting");
        var before = Assert.Single(await player.ReadCharactersAsync());

        await services.Game.StopAsync();

        await player.LogInAsync("waiting");
        var kept = Assert.Single(await player.ReadCharactersAsync());
        Assert.Equal((before.Id, before.Name, before.BodyModel, before.Level), (kept.Id, kept.Name, kept.BodyModel, kept.Level));
        Assert.Equal(
            (HttpStatusCode.ServiceUnavailable, "shard_group_unavailable"), await player.TryJoinAsync(hero.Id));
        await TwoServices.UntilAsync(
            async () => (await player.ReadShardsAsync()).All(shard => !shard.IsOnline),
            "The Shards of a silent group are still shown as online.");

        await services.Game.StartAsync();
        await services.OpenShardAsync();
        var session = await services.EnterAsync(player, hero.Id);
        await services.LeaveAsync(session);
        await services.AssertBothSidesAgreeAsync();
    }

    // As docs/GAME_SERVICE_MODULES.md describes under Running Migrations: each service makes its own.
    [PostgresIntegrationFact]
    public async Task ANewGameStartsWithTwoEmptyDatabases()
    {
        await using var database = await PostgresIntegrationTestContext.CreateAsync(initializeDatabase: false);
        await using var services = await TwoServices.CreateAsync(database, PostgresTestTemplate.Empty);

        var directory = await services.Directory.RunAsync("migrate");
        var game = await services.Game.RunAsync("migrate");

        Assert.Equal((0, ""), (directory.ExitCode, directory.Error));
        Assert.Equal((0, ""), (game.ExitCode, game.Error));
        await services.StartAsync();
        using var player = await services.RegisterAsync("first");
        var hero = await player.CreateCharacterAsync("Firstborn");
        await services.LeaveAsync(await services.EnterAsync(player, hero.Id));
        await services.UntilPlaysAsync(hero.Id, "ended");
        await services.AssertBothSidesAgreeAsync();
    }

    private sealed record SimulationWorkerEnd(Guid SimulationSessionId, string? Reason);
}
