using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// Players of the local worker runtime, each with an account and a character of its own.
internal static class JoinedPlayers
{
    public const string WorkerId = "local-simulation-worker-1";
    public const string RuntimeId = "integration-worker-runtime";
    public const string ShardId = "local-shard-1";

    // Registers an account with a character, both called after the name.
    public static Task<IntegrationPlayer> RegisterAsync(PostgresIntegrationTestContext context, string name)
    {
        return context.RegisterPlayerAsync(
            $"{name}@example.com",
            $"{name}_player",
            $"{char.ToUpperInvariant(name[0])}{name[1..]} Hero");
    }

    // Registers a player and joins with its character.
    public static async Task<ConsumedSimulationJoinTicketResponse> JoinAsync(
        PostgresIntegrationTestContext context,
        string name)
    {
        return await JoinAsync(context, await RegisterAsync(context, name));
    }

    // Joins with the player's character: a reconnect while its session lives.
    public static async Task<ConsumedSimulationJoinTicketResponse> JoinAsync(
        PostgresIntegrationTestContext context,
        IntegrationPlayer player,
        string runtimeId = RuntimeId)
    {
        var ticket = await TicketAsync(context, player);
        var consumed = await ConsumeAsync(context, ticket, runtimeId);
        Assert.True(consumed.Succeeded, consumed.Error?.Message);
        await context.ReportPlaysAsync();
        return consumed.Value!;
    }

    public static async Task<JoinShardResponse> TicketAsync(
        PostgresIntegrationTestContext context,
        IntegrationPlayer player)
    {
        var join = await context.PlayService.JoinAsync(
            player.Account,
            ShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(join.Succeeded, join.Error?.Message);
        return join.Value!;
    }

    public static Task<ServiceResult<ConsumedSimulationJoinTicketResponse>> ConsumeAsync(
        PostgresIntegrationTestContext context,
        JoinShardResponse ticket,
        string runtimeId = RuntimeId)
    {
        return context.ShardService.ConsumeJoinTicketAsync(
            JoinTicketProofs.Consume(ticket, WorkerId, runtimeId, ShardId),
            CancellationToken.None);
    }

    public static async Task ReleaseAsync(
        PostgresIntegrationTestContext context,
        ConsumedSimulationJoinTicketResponse session)
    {
        var release = await context.SimulationSessionService.ReleaseAsync(
            session.SimulationSessionId,
            WorkerId,
            new SimulationSessionReleaseRequest(RuntimeId, session.SimulationSessionToken),
            CancellationToken.None);
        Assert.True(release.Succeeded, release.Error?.Message);
        await context.ReportPlaysAsync();
    }

    // Whether the session is live, unreleased without a lease to live on, or released.
    public static Task<string?> StateAsync(PostgresIntegrationTestContext context, Guid simulationSessionId)
    {
        return context.ExecuteScalarStringAsync(
            $"""
            select case
                when simulation_session.released_at is not null then 'released'
                when {SimulationSessionLeaseSql.IsLive("simulation_session")} then 'live'
                else 'expired'
            end
            from character_simulation_sessions simulation_session
            where simulation_session.id = '{simulationSessionId}';
            """);
    }
}
