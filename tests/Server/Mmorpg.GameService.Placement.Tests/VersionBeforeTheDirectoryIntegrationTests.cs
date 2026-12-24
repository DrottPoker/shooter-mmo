using Microsoft.AspNetCore.Http;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// GameService from before the directory runs beside this release while it is rolled out, and after a
// rollback. It marks the sessions of an ended login before it uses up the tickets, and it issues a
// ticket without asking whether the login ended. These are its statements, in its order, against
// joins of this release.
public sealed class VersionBeforeTheDirectoryIntegrationTests
{
    private static readonly TimeSpan MustFinishWithin = TimeSpan.FromSeconds(20);

    [PostgresIntegrationFact]
    public Task ItsLoginMarksTheSessionThatAConsumeUnderWayCreates()
    {
        return LogInDuringAConsumeAsync(isReconnect: false);
    }

    [PostgresIntegrationFact]
    public Task ItsLoginMarksTheSessionThatAConsumeUnderWayReturnsTo()
    {
        return LogInDuringAConsumeAsync(isReconnect: true);
    }

    // Its request for a ticket began before the login ended, and it writes the ticket after.
    [PostgresIntegrationFact]
    public async Task ItsTicketForAnEndedLoginIsUsedUpAtOnce()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "replaced");
        var issued = await JoinedPlayers.TicketAsync(context, player);
        await LogInAsync(context, player.Registration.AccountId);
        var late = issued with { JoinTicketId = Guid.NewGuid() };
        await context.ExecuteAsync(
            $"""
            insert into simulation_join_tickets (
                id, transport_key, protocol_version, account_id, account_session_id, character_id, shard_id,
                simulation_worker_id, worker_runtime_id, expires_at, simulation_session_id)
            select '{late.JoinTicketId}', '\x{Convert.ToHexString(late.TransportKey)}', protocol_version, account_id,
                account_session_id, character_id, shard_id, simulation_worker_id, worker_runtime_id, expires_at,
                simulation_session_id
            from simulation_join_tickets
            where id = '{issued.JoinTicketId}';
            """);

        var consumed = await JoinedPlayers.ConsumeAsync(context, late);

        Assert.Equal(StatusCodes.Status401Unauthorized, consumed.StatusCode);
        Assert.Equal(0, await context.ExecuteScalarIntAsync("select count(*) from character_simulation_sessions;"));
        Assert.Equal(0, await context.ExecuteScalarIntAsync(
            "select count(*) from simulation_join_tickets where consumed_at is null or transport_key is not null;"));
    }

    // The consume holds its ticket and has not come to its session.
    private static async Task LogInDuringAConsumeAsync(bool isReconnect)
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "entering");
        if (isReconnect)
        {
            await JoinedPlayers.JoinAsync(context, player);
        }

        var ticket = await JoinedPlayers.TicketAsync(context, player);
        Task<ServiceResult<ConsumedSimulationJoinTicketResponse>> consume;
        Task login;
        await using (var itemState = await HeldRowLock.ItemStateAsync(context, player.Character.Id))
        {
            consume = JoinedPlayers.ConsumeAsync(context, ticket);
            await HeldRowLock.ReachedAsync(() => HeldRowLock.IsTicketHeldAsync(context, player.Registration.AccountId));
            login = LogInAsync(context, player.Registration.AccountId);
            await Task.WhenAny(login, Task.Delay(TimeSpan.FromMilliseconds(500)));
            Assert.False(login.IsCompleted, "The login did not wait for the consume that holds its ticket.");
            await itemState.CommitAsync();
        }

        var consumed = await consume.WaitAsync(MustFinishWithin);
        await login.WaitAsync(MustFinishWithin);

        Assert.True(consumed.Succeeded, consumed.Error?.Message);
        Assert.Equal(isReconnect, consumed.Value!.IsReconnect);
        Assert.Equal(1, await context.ExecuteScalarIntAsync(
            $"select count(*) from character_simulation_sessions where id = '{consumed.Value.SimulationSessionId}' and account_session_ended_at is not null;"));
    }

    // Its login: the account, its logins, the sessions and only then the tickets.
    private static async Task LogInAsync(PostgresIntegrationTestContext context, Guid accountId)
    {
        await using var login = await HeldRowLock.AccountAsync(context, accountId);
        await login.ExecuteAsync(
            $"""
            update account_sessions
            set revoked_at = now(), revocation_reason = '{AccountSessionRevocationReason.SessionReplaced}'
            where account_id = '{accountId}' and revoked_at is null;
            """);
        await login.ExecuteAsync(
            $"""
            update character_simulation_sessions
            set account_session_ended_at = coalesce(account_session_ended_at, now())
            where account_id = '{accountId}' and released_at is null;
            """);
        await login.ExecuteAsync(
            $"""
            update simulation_join_tickets
            set consumed_at = now(), transport_key = null
            where account_id = '{accountId}' and consumed_at is null;
            """);
        await login.CommitAsync();
    }
}
