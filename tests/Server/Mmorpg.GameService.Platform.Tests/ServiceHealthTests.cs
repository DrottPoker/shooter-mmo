using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.GameService.Platform.Health;
using Mmorpg.GameService.Platform.Hosting;
using Mmorpg.Server.Common.Health;

namespace Mmorpg.GameService.Platform.Tests;

// Readiness runs the dependency checks of one process once for every caller that asks within a
// second, since the health routes carry no rate limit and each check asks every dependency.
public sealed class ServiceHealthTests
{
    [Fact]
    public async Task CallersThatAskWhileACheckRunsOrWithinItsLifetimeShareIt()
    {
        var time = new StepTimeProvider();
        var shared = new SharedHealthCheck(TimeSpan.FromSeconds(1), time);
        var started = 0;
        var gate = new TaskCompletionSource<ServiceHealth>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<ServiceHealth> Check()
        {
            Interlocked.Increment(ref started);
            return gate.Task;
        }

        var callers = Enumerable.Range(0, 50)
            .Select(_ => shared.GetAsync(Check, CancellationToken.None))
            .ToArray();
        gate.SetResult(Health("ready"));
        await Task.WhenAll(callers);
        time.Advance(TimeSpan.FromMilliseconds(900));
        await shared.GetAsync(Check, CancellationToken.None);

        Assert.Equal(1, started);

        time.Advance(TimeSpan.FromMilliseconds(100));
        await shared.GetAsync(Check, CancellationToken.None);

        Assert.Equal(2, started);
    }

    // A caller that stops waiting leaves the check running for the others.
    [Fact]
    public async Task ACallerThatGivesUpDoesNotCancelTheCheckOfTheOthers()
    {
        var shared = new SharedHealthCheck(TimeSpan.FromSeconds(1), new StepTimeProvider());
        var gate = new TaskCompletionSource<ServiceHealth>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancelled = new CancellationTokenSource();
        var impatient = shared.GetAsync(() => gate.Task, cancelled.Token);
        var patient = shared.GetAsync(() => gate.Task, CancellationToken.None);

        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => impatient);
        gate.SetResult(Health("ready"));

        Assert.Equal("ready", (await patient).Status);
    }

    [Fact]
    public async Task AStoppingProcessAnswersStoppingAtOnceWhateverIsCached()
    {
        var options = new PlatformOptions(TestService.Identity, "Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x", TimeSpan.FromMilliseconds(200), false);
        var stop = new ServiceStopState();
        using var dataSource = Npgsql.NpgsqlDataSource.Create(options.PostgresConnectionString);
        var service = new ServiceHealthService(
            [new PostgresHealthProbe(dataSource, options)],
            options,
            stop);
        Assert.Equal("not_ready", (await service.CheckReadinessAsync(CancellationToken.None)).Status);

        typeof(ServiceStopState).GetMethod("MarkStopping", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(stop, null);

        Assert.Equal(ServiceHealthService.StoppingStatus, (await service.CheckReadinessAsync(CancellationToken.None)).Status);
    }

    // The probes run at the same time, and the answers keep the order of registration, whichever
    // answers first.
    [Fact]
    public async Task EveryRegisteredProbeRunsAndIsListedInOrderOfRegistration()
    {
        var slow = new TestProbe("slow");
        var fast = new TestProbe("fast");
        var service = new ServiceHealthService(
            [slow, fast],
            new PlatformOptions(TestService.Identity, string.Empty, TimeSpan.FromSeconds(1), false),
            new ServiceStopState());

        var readiness = service.CheckReadinessAsync(CancellationToken.None);
        Assert.True(slow.Asked && fast.Asked);
        fast.Answer(isReachable: false);
        slow.Answer(isReachable: true);
        var health = await readiness;

        Assert.Equal("TestService", health.Service);
        Assert.Equal("not_ready", health.Status);
        Assert.Equal(["slow", "fast"], health.Dependencies.Select(dependency => dependency.Name));
    }

    private static ServiceHealth Health(string status)
    {
        return new ServiceHealth("GameService", status, DateTimeOffset.UtcNow, []);
    }

    private sealed class TestProbe(string name) : IDependencyProbe
    {
        private readonly TaskCompletionSource<DependencyHealth> answer =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Asked { get; private set; }

        public Task<DependencyHealth> CheckAsync(CancellationToken cancellationToken)
        {
            Asked = true;
            return answer.Task;
        }

        public void Answer(bool isReachable)
        {
            answer.SetResult(new DependencyHealth(name, name, isReachable, null));
        }
    }

    private sealed class StepTimeProvider : TimeProvider
    {
        private long elapsedTicks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public void Advance(TimeSpan duration)
        {
            Interlocked.Add(ref elapsedTicks, duration.Ticks);
        }

        public override long GetTimestamp()
        {
            return TimeSpan.TicksPerDay + Interlocked.Read(ref elapsedTicks);
        }
    }
}
