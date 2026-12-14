using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// A character's action bar across Characters and Placement, as the ability bar's: the worker
// receives the stored bar with the join ticket, none for a character that never changed it, and
// stores a whole new bar through the live session it holds, as long as the account session lasts.
public sealed class SimulationActionBarIntegrationTests
{
    private const string WorkerId = "local-simulation-worker-1";
    private const string RuntimeId = "integration-worker-runtime";
    private const string ShardId = "local-shard-1";

    private static readonly string?[] Bar =
        ["potion.minor_healing", null, null, "potion.minor_mana", null, null, null, null, null, "potion.minor_healing"];

    [PostgresIntegrationFact]
    public async Task TheConsumedTicketCarriesNoBarUntilTheSessionStoresOneAndTheReconnectCarriesIt()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var session = await JoinAsync(context, player.Account, player.Character.Id);
        Assert.Null(session.ActionBar);

        var stored = await ChangeAsync(context, session.SimulationSessionId, WorkerId, session.SimulationSessionToken, Bar);

        Assert.True(stored.Succeeded, stored.Error?.Message);
        Assert.Equal(Bar, stored.Value!.Slots);
        var reconnect = await JoinAsync(context, player.Account, player.Character.Id);
        Assert.True(reconnect.IsReconnect);
        Assert.Equal(Bar, reconnect.ActionBar!.Slots);
    }

    [PostgresIntegrationFact]
    public async Task OnlyTheWorkerThatHoldsALiveSessionStoresAWellFormedBar()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var session = await JoinAsync(context, player.Account, player.Character.Id);

        var wrongToken = await ChangeAsync(context, session.SimulationSessionId, WorkerId, "another-session-token", Bar);
        var wrongWorker = await ChangeAsync(context, session.SimulationSessionId, "another-worker", session.SimulationSessionToken, Bar);
        var unknownSession = await ChangeAsync(context, Guid.NewGuid(), WorkerId, session.SimulationSessionToken, Bar);
        var missingSlots = await ChangeAsync(context, session.SimulationSessionId, WorkerId, session.SimulationSessionToken, null);
        var badId = await ChangeAsync(
            context,
            session.SimulationSessionId,
            WorkerId,
            session.SimulationSessionToken,
            ["Not An Id", null, null, null, null, null, null, null, null, null]);
        var release = await context.SimulationSessionService.ReleaseAsync(
            session.SimulationSessionId,
            WorkerId,
            new SimulationSessionReleaseRequest(RuntimeId, session.SimulationSessionToken),
            CancellationToken.None);
        Assert.True(release.Succeeded, release.Error?.Message);
        var released = await ChangeAsync(context, session.SimulationSessionId, WorkerId, session.SimulationSessionToken, Bar);

        Assert.Equal(
            (StatusCodes.Status401Unauthorized, "invalid_simulation_session"),
            (wrongToken.StatusCode, wrongToken.Error!.Code));
        Assert.Equal(StatusCodes.Status401Unauthorized, wrongWorker.StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, unknownSession.StatusCode);
        Assert.Equal(
            (StatusCodes.Status400BadRequest, "invalid_action_bar"),
            (missingSlots.StatusCode, missingSlots.Error!.Code));
        Assert.Equal("invalid_action_bar", badId.Error!.Code);
        Assert.Equal(
            (StatusCodes.Status401Unauthorized, "invalid_simulation_session"),
            (released.StatusCode, released.Error!.Code));
        Assert.Equal(0, await context.ExecuteScalarIntAsync("select count(*) from character_action_bars;"));
    }

    // A change of the bar, which a client asks for, is refused with the code of the end once the
    // account session ended, while the session itself still lives.
    [PostgresIntegrationFact]
    public async Task AChangeAfterTheAccountSessionEndedIsRefusedWithTheCodeOfTheEnd()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var session = await JoinAsync(context, player.Account, player.Character.Id);
        var logout = await context.SessionService.RevokeAsync(
            player.Registration.AccountId,
            player.Registration.SessionId,
            AccountSessionRevocationReason.Logout,
            CancellationToken.None);
        Assert.True(logout.Succeeded, logout.Error?.Message);

        var refused = await ChangeAsync(context, session.SimulationSessionId, WorkerId, session.SimulationSessionToken, Bar);

        Assert.Equal(
            (StatusCodes.Status401Unauthorized, SimulationAccountSessionEndCodes.Ended),
            (refused.StatusCode, refused.Error!.Code));
        Assert.Equal(0, await context.ExecuteScalarIntAsync("select count(*) from character_action_bars;"));
    }

    private static Task<ServiceResult<SimulationActionBar>> ChangeAsync(
        PostgresIntegrationTestContext context,
        Guid simulationSessionId,
        string workerId,
        string sessionToken,
        string?[]? slots)
    {
        return context.Services.GetRequiredService<SimulationActionBarService>().ChangeAsync(
            simulationSessionId,
            workerId,
            new SimulationActionBarChangeRequest(RuntimeId, sessionToken, slots),
            CancellationToken.None);
    }

    private static async Task<ConsumedSimulationJoinTicketResponse> JoinAsync(
        PostgresIntegrationTestContext context,
        AuthenticatedAccount account,
        Guid characterId)
    {
        var join = await context.ShardService.CreateJoinTicketAsync(
            account,
            ShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(characterId),
            CancellationToken.None);
        Assert.True(join.Succeeded, join.Error?.Message);
        var consumed = await context.ShardService.ConsumeJoinTicketAsync(
            JoinTicketProofs.Consume(join.Value!, WorkerId, RuntimeId, ShardId),
            CancellationToken.None);
        Assert.True(consumed.Succeeded, consumed.Error?.Message);
        return consumed.Value!;
    }
}
