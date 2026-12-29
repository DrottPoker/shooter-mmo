using Mmorpg.Testing;
using Mmorpg.Testing.Load;

namespace Mmorpg.DirectoryService.Tests;

// What the load measurements share, where a mistake would give a wrong number instead of an error.
public sealed class LoadToolsTests
{
    // A hybrid computer: fast processors in three places and slow ones between them.
    private static readonly (int Index, int Class)[] Hybrid =
        [.. Enumerable.Range(0, 24).Select(index => (index, index is 0 or 1 or (>= 10 and <= 13) or 22 or 23 ? 1 : 0))];

    [Fact]
    public void ScheduleSpreadsTheCallsEvenlyOverTheTime()
    {
        var schedule = LoadClock.Schedule(perSecond: 4, seconds: 2);

        Assert.Equal([0.125, 0.375, 0.625, 0.875, 1.125, 1.375, 1.625, 1.875], schedule);
        Assert.Equal(833, LoadClock.Schedule(100_000 / 3_600d, 30).Count);
    }

    [Fact]
    public void ScheduleHasOneCallWhenTheRateIsTooLowForOne() =>
        Assert.Equal([1.5], LoadClock.Schedule(perSecond: 0.01, seconds: 3));

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void ScheduleRefusesNoRateAndNoTime(double perSecond, double seconds) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => LoadClock.Schedule(perSecond, seconds));

    // The thread pool may start the work any time after it is due, so only that is certain.
    [Fact]
    public async Task ClockStartsWorkAtItsTimeWhileTheWorkBeforeItStillRuns()
    {
        using var clock = new LoadClock();
        using var release = new ManualResetEventSlim();
        var token = TestContext.Current.CancellationToken;
        var first = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var start = LoadClock.Now;
        var firstDue = LoadClock.After(start, 0.02);
        var secondDue = LoadClock.After(start, 0.04);

        // Scheduled in another order than they are due, behind work that is not due in this test.
        clock.At(LoadClock.After(start, 3600), () => second.TrySetException(new InvalidOperationException("Not due.")));
        clock.At(secondDue, () => second.TrySetResult(LoadClock.Now));
        clock.At(firstDue, () =>
        {
            first.TrySetResult(LoadClock.Now);
            release.Wait(TimeSpan.FromSeconds(60), token);
        });
        try
        {
            Assert.True(await first.Task.WaitAsync(TimeSpan.FromSeconds(30), token) >= firstDue);
            Assert.True(await second.Task.WaitAsync(TimeSpan.FromSeconds(30), token) >= secondDue);
        }
        finally
        {
            release.Set();
        }

        var last = LoadClock.After(LoadClock.Now, 0.02);
        await clock.UntilAsync(last);
        Assert.True(LoadClock.Now >= last);
    }

    [Fact]
    public void ServicesGetTheFastProcessorsAndTheClientsTheOthers()
    {
        var sets = ProcessorSets.Choose(Hybrid, services: 2, perService: 4, allowMixed: false);

        Assert.Equal([[0, 1, 10, 11], [12, 13, 22, 23]], sets.Services);
        Assert.Equal([2, 3, 4, 5, 6, 7, 8, 9, 14, 15, 16, 17, 18, 19, 20, 21], sets.Clients);
        Assert.False(sets.Mixed);
    }

    [Fact]
    public void FastProcessorsThatNoServiceNeedsGoToTheClients()
    {
        var sets = ProcessorSets.Choose(Hybrid, services: 1, perService: 2, allowMixed: false);

        Assert.Equal([[0, 1]], sets.Services);
        Assert.Contains(22, sets.Clients);
        Assert.Equal(22, sets.Clients.Count);
    }

    [Fact]
    public void ServicesGetSlowProcessorsOnlyWhenThatIsAllowed()
    {
        var refused = Assert.Throws<InvalidOperationException>(() => ProcessorSets.Choose(Hybrid, 3, 4, allowMixed: false));
        var sets = ProcessorSets.Choose(Hybrid, 3, 4, allowMixed: true);

        Assert.Contains("-MixedProcessors", refused.Message, StringComparison.Ordinal);
        Assert.Equal([2, 3, 4, 5], sets.Services[2]);
        Assert.True(sets.Mixed);
    }

    [Fact]
    public void ServicesGetTheFirstProcessorsWhenAllAreAlike()
    {
        var alike = Enumerable.Range(0, 8).Select(index => (index, 0)).ToArray();

        var sets = ProcessorSets.Choose(alike, services: 2, perService: 2, allowMixed: false);

        Assert.Equal([[0, 1], [2, 3]], sets.Services);
        Assert.Equal([4, 5, 6, 7], sets.Clients);
        Assert.False(sets.Mixed);
        Assert.Throws<InvalidOperationException>(() => ProcessorSets.Choose(alike, 2, 4, allowMixed: true));
    }

    [Fact]
    public void ProcessorClassesAreReadFromWhatWindowsAnswers()
    {
        byte[] Entry(byte processor, byte efficiencyClass)
        {
            var entry = new byte[32];
            entry[0] = 32;
            entry[14] = processor;
            entry[18] = efficiencyClass;
            return entry;
        }

        Assert.Equal([(0, 1), (7, 0)], ProcessorSets.ParseCpuSets([.. Entry(0, 1), .. Entry(7, 0)]));
        Assert.Throws<InvalidOperationException>(() => ProcessorSets.ParseCpuSets(Entry(0, 1).AsSpan(0, 20)));
        Assert.Equal(0b1100_0000_0011, ProcessorSets.MaskOf([0, 1, 10, 11]));
    }

    [Fact]
    public void PhaseHoldsWhenItsCallsWereAnsweredInTime()
    {
        var recorder = Record(planned: 100, answered: 98, milliseconds: 900);

        Assert.Null(LoadRule.WhyNot(recorder));
        Assert.Equal(new LoadCalls(100, 98, 0, 98), recorder.Calls()["join"]);
        Assert.Equal(new LoadLatency(900, 900, 900), recorder.Latencies()["join"]);
    }

    [Fact]
    public void PhaseDoesNotHoldWhenTooFewCallsWereAnswered() =>
        Assert.Contains("97 of 100", LoadRule.WhyNot(Record(planned: 100, answered: 97, milliseconds: 5)), StringComparison.Ordinal);

    [Fact]
    public void PhaseDoesNotHoldWhenOneKindOfCallIsSlow()
    {
        var recorder = Record(planned: 1_000, answered: 1_000, milliseconds: 5);
        recorder.Plan("logout", 1);
        recorder.Answered("logout", 1_001);

        Assert.Equal("p99 of logout was 1001 ms", LoadRule.WhyNot(recorder));
        Assert.Null(LoadRule.WhyNot(recorder, isOpen: false));
    }

    [Fact]
    public void PhaseDoesNotHoldAfterOneFailedCall()
    {
        var recorder = Record(planned: 1_000, answered: 999, milliseconds: 5);
        recorder.Failed("join", "answered with 503");

        Assert.Equal("1 calls failed, the first one join: answered with 503", LoadRule.WhyNot(recorder));
        Assert.NotNull(LoadRule.WhyNot(recorder, isOpen: false));
    }

    [Fact]
    public void PercentilesAreSamplesAndNotBetweenThem()
    {
        Assert.Equal(new LoadLatency(50, 95, 99), LoadLatency.Of(Enumerable.Range(1, 100).Reverse().Select(value => (double)value)));
        Assert.Equal(new LoadLatency(0, 0, 0), LoadLatency.Of([]));
    }

    // A change of the deployed files must not leave a proxy that measures nothing.
    [Theory]
    [InlineData(LoadProxy.DirectoryUpstreams)]
    [InlineData(LoadProxy.SocialUpstreams)]
    public void DeployedProxyCanBePointedAtTheServicesUnderTest(string upstreams)
    {
        var deploy = Path.Combine(RepositoryPaths.Root, "deploy");
        var changed = LoadProxy.ReplaceUpstreams(File.ReadAllText(Path.Combine(deploy, "Caddyfile")), upstreams, [5001, 5002]);

        Assert.Contains("host.docker.internal:5001 host.docker.internal:5002", changed, StringComparison.Ordinal);
        Assert.DoesNotContain(upstreams, changed, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => LoadProxy.ReplaceUpstreams(changed, upstreams, [5001]));
        Assert.StartsWith("caddy:", LoadProxy.ImageOf(File.ReadAllText(Path.Combine(deploy, "docker-compose.production-like.yml"))), StringComparison.Ordinal);
    }

    // Windows gives ports from 49152 to outgoing connections and Linux from 32768.
    [Fact]
    public void ServicePortsAreDistinctAndNeverThoseOfOutgoingConnections()
    {
        var ports = Enumerable.Range(0, 200).Select(_ => LoopbackPorts.Take()).ToArray();

        Assert.Equal(ports.Length, ports.Distinct().Count());
        Assert.All(ports, port => Assert.InRange(port, 1024, 32_767));
    }

    private static LoadRecorder Record(int planned, int answered, double milliseconds)
    {
        var recorder = new LoadRecorder();
        recorder.Plan("join", planned);
        for (var call = 0; call < answered; call++)
        {
            recorder.Sent("join");
            recorder.Answered("join", milliseconds);
        }

        return recorder;
    }
}
