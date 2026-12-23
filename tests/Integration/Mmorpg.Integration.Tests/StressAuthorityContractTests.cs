using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameProtocol;
using Mmorpg.GameService.Testing;
using Mmorpg.Server.Common.Contracts;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Integration.Tests;

// Worker-only stress runs replace GameService with the tool's in-memory authority. Its
// responses must keep passing the worker's own GameService validation, or every bot is
// rejected with invalid_auth_response. A session comparison answers only what differs.
public sealed class StressAuthorityContractTests
{
    private const string WorkerSecret = "stress-contract-test-worker-secret-2026";

    [Fact]
    public async Task WorkerAcceptsTheStressAuthorityRegistrationJoinHeartbeatAndRelease()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var options = StressGeneratorOptions.Parse(
            ["--worker-secret", WorkerSecret],
            Directory.GetCurrentDirectory());
        var authority = new StressAuthorityState(options);
        await using var app = StressAuthorityHost.Create(authority, "http://127.0.0.1:0");
        await app.StartAsync(cancellationToken);
        var address = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var httpClient = new HttpClient { BaseAddress = new Uri(address) };
        httpClient.DefaultRequestHeaders.Add(
            GameServiceAuthenticationHandler.SimulationWorkerIdHeader,
            options.WorkerId);
        httpClient.DefaultRequestHeaders.Add(
            GameServiceAuthenticationHandler.SimulationWorkerSecretHeader,
            WorkerSecret);
        var client = new GameServiceClient(httpClient);
        const string runtimeId = "stress-contract-runtime";

        var registration = await client.HeartbeatSimulationWorkerAsync(
            options.WorkerId,
            new SimulationWorkerHeartbeatRequest(
                options.FleetId,
                options.NodeId,
                options.ShardId,
                options.WorldId,
                runtimeId,
                DateTime.UtcNow,
                options.WorkerHost,
                options.WorkerUdpPort,
                100,
                0,
                RealtimeProtocol.Version,
                "simulation-revision",
                "collision-revision",
                "item-catalog-revision",
                "quest-catalog-revision",
                "ability-catalog-revision",
                ServiceContract.Version),
            cancellationToken);
        Assert.True(registration.Succeeded, registration.Error?.Code);
        Assert.True(registration.Value!.SessionLeaseSeconds > 0);

        var ticket = authority.IssueTicket(1);
        var joined = await client.ConsumeJoinTicketAsync(
            JoinTicketProofs.JoinRequest(ticket.TicketId, ticket.TransportKey, options.ShardId),
            options.WorkerId,
            runtimeId,
            options.ShardId,
            cancellationToken);
        Assert.True(joined.Succeeded, joined.Error?.Code);
        var session = joined.Value!;
        // A synthetic player's session lives in the authority's memory and not on the worker's lease.
        Assert.True(session.IsSyntheticBot);
        Assert.Null(session.SessionLeaseEpoch);

        var unknown = Guid.NewGuid();
        var comparison = await client.CompareSimulationSessionsAsync(
            options.WorkerId,
            new SimulationSessionComparisonRequest(
                runtimeId,
                [
                    new SimulationSessionComparisonEntry(session.SimulationSessionId, session.SimulationSessionToken),
                    new SimulationSessionComparisonEntry(unknown, "unknown-token")
                ]),
            cancellationToken);
        Assert.True(comparison.Succeeded, comparison.Error?.Code);
        var difference = Assert.Single(comparison.Value!.Differences);
        Assert.Equal(unknown, difference.SimulationSessionId);
        Assert.Equal("simulation_session_not_found", difference.Error!.Code);
        Assert.Equal((1L, 1L), (authority.CaptureCounters().ComparedSessions, authority.CaptureCounters().SessionComparisons));

        var release = await client.ReleaseSimulationSessionAsync(
            session.SimulationSessionId,
            runtimeId,
            session.SimulationSessionToken,
            cancellationToken);
        Assert.True(release.Succeeded, release.Error?.Code);
        Assert.True(release.Value!.Released);

        await app.StopAsync(cancellationToken);
    }
}
