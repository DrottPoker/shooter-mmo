using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.Realtime;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// The join handshake timeout covers the wait for the join request, not a join that already started:
// that one waits for GameService, whose calls can take longer than the timeout together, and each of
// them is bounded by its own call timeout.
public sealed class RealtimeSlowJoinTests
{
    [Fact]
    public async Task AJoinThatWaitsForGameServiceLongerThanTheHandshakeTimeoutStillCompletes()
    {
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            JoinHandshakeTimeout = TimeSpan.FromMilliseconds(500)
        });
        var character = harness.AddCharacter("Slow Hero");
        // The consume takes three times the timeout, as a GameService behind a busy database can.
        harness.GameService.OnConsume = async (request, cancellationToken) =>
        {
            await Task.Delay(TimeSpan.FromMilliseconds(1_500), cancellationToken);
            return harness.GameService.DefaultConsume(request);
        };
        await harness.StartAsync();

        var client = await harness.JoinAsync(character);

        Assert.NotNull(client.JoinAccepted);
        Assert.Null(client.ServerDisconnect);
        Assert.Null(client.JoinRejected);
        Assert.Single(harness.SessionStore.ListActiveSessions());
    }

    // Nor does a new connection take its place meanwhile, as it takes that of a silent one.
    [Fact]
    public async Task AJoinThatWaitsForGameServiceKeepsItsPlace()
    {
        var time = new SteppedTimeProvider(DateTimeOffset.UnixEpoch);
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            AdmissionGuard = new PeerAdmissionGuard(new AdmissionConfig(1, 8, 100, 100, 1_024), time) { ExemptsLoopback = false }
        });
        var character = harness.AddCharacter("Waiting Hero");
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.GameService.OnConsume = async (request, cancellationToken) =>
        {
            asked.TrySetResult();
            await answer.Task.WaitAsync(cancellationToken);
            return harness.GameService.DefaultConsume(request);
        };
        await harness.StartAsync();

        var client = harness.Connect("waiting", character.Ticket);
        await harness.PollUntilAsync(() => asked.Task.IsCompleted, "the join to reach GameService");
        time.Advance(PeerAdmissionGuard.SilentPeerGrace);
        var other = harness.Connect("other");
        await harness.PollUntilAsync(() => other.IsDisconnected, "the other connection to be refused");
        answer.SetResult();

        await harness.PollUntilAsync(() => client.JoinAccepted is not null, "the join");
    }

    // A peer that sends no join request is still timed out, join started or not decided by its silence.
    [Fact]
    public async Task APeerThatSendsNoJoinRequestIsStillTimedOut()
    {
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            JoinHandshakeTimeout = TimeSpan.FromMilliseconds(500)
        });
        await harness.StartAsync();

        var client = harness.Connect("silent");

        await RealtimeProtocolRejectionTests.AssertRejectedAsync(harness, client, "join_timeout", beforeKeys: true);
    }
}
