using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Mmorpg.Server.Common.Networking;

// The processes of one service that answer for each other, and which of them the next call goes to:
// the one with the fewest calls under way among those that say they are ready, in turn when they
// have the same. A process that does not answer, or says that it stops, gets no call while another
// one does. When none is ready the calls go to those that at least answer, so a dependency that is
// down for all of them, such as Redis, never keeps a call from being tried.
//
// With several addresses each process is asked for its readiness every ProbeInterval, from the
// first call until the pool is disposed. With one address there is nothing to choose, so nothing is
// asked and every call goes as it would without the pool. Thread-safe.
public sealed class ServiceEndpointPool : IDisposable
{
    public const string MeterName = "Mmorpg.Server.ServiceEndpoints";
    public const string ReadinessPath = "/health/ready";
    public const string StoppingStatus = "stopping";

    // A process that stops says so for its whole drain, 10 seconds by default, and a machine that
    // went away without closing its connections is found after one interval and one timeout. Both
    // fit well inside the shortest timeout of a call, so a call that waits for such a machine still
    // has time to go to another process.
    public static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(2);

    // How long a call waits for a connection before it goes to another process. A probe has found a
    // machine that went away by then. Any shorter, and a busy computer has calls give up connections
    // that were about to open and ask for new ones, which keeps it busy.
    public static readonly TimeSpan ConnectTimeout = ProbeInterval + ProbeTimeout;

    private const string NotConnectedReason = "not_connected";
    private const string CutOffReason = "cut_off";

    private readonly string service;
    private readonly ILogger logger;
    private readonly TimeProvider timeProvider;
    private readonly PooledEndpoint[] endpoints;
    private readonly HttpClient prober;
    private readonly CancellationTokenSource stopping = new();
    private readonly Lock sync = new();
    private readonly Meter meter = new(MeterName);
    private readonly Counter<long> movedCalls;
    private int turn = -1;
    private int probing;
    private long callsNotConnected;
    private long callsRepeated;
    private bool disposed;

    public ServiceEndpointPool(
        string service,
        IReadOnlyList<Uri> addresses,
        ILogger<ServiceEndpointPool> logger,
        TimeProvider? timeProvider = null,
        HttpMessageHandler? probeHandler = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(service);
        ArgumentNullException.ThrowIfNull(addresses);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfZero(addresses.Count);

        this.service = service;
        this.logger = logger;
        this.timeProvider = timeProvider ?? TimeProvider.System;
        endpoints = [.. addresses.Select(address => new PooledEndpoint(address))];
        prober = new HttpClient(probeHandler ?? CreatePrimaryHandler()) { Timeout = Timeout.InfiniteTimeSpan };

        var tag = new KeyValuePair<string, object?>("service", service);
        movedCalls = meter.CreateCounter<long>("service.endpoints.moved_calls");
        meter.CreateObservableGauge(
            "service.endpoints.configured",
            () => new Measurement<int>(endpoints.Length, tag));
        meter.CreateObservableGauge(
            "service.endpoints.ready",
            () => new Measurement<int>(endpoints.Count(endpoint => endpoint.State <= EndpointState.Ready), tag));
    }

    public bool HasOneAddress => endpoints.Length == 1;

    // Off in tests that ask for readiness themselves.
    internal bool ProbesByItself { get; init; } = true;

    // The calls that found no connection to one process and went to another; nothing had been sent.
    public long CallsNotConnected => Interlocked.Read(ref callsNotConnected);

    // The calls that were cut off after they were sent and were sent once more to another process.
    public long CallsRepeated => Interlocked.Read(ref callsRepeated);

    // The handler that a client of the service sends with. Connections are renewed now and then, so
    // a changed DNS answer is followed. With one address nobody else can be asked, so a connection
    // that opens slowly has the caller's whole timeout.
    public SocketsHttpHandler CreatePrimaryHandler()
    {
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = HasOneAddress ? Timeout.InfiniteTimeSpan : ConnectTimeout,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        };
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
        }

        stopping.Cancel();
        prober.Dispose();
        meter.Dispose();
    }

    // Starts asking for readiness, once.
    internal void EnsureProbing()
    {
        if (HasOneAddress || !ProbesByItself || Volatile.Read(ref probing) != 0 || Interlocked.Exchange(ref probing, 1) != 0)
        {
            return;
        }

        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            foreach (var endpoint in endpoints)
            {
                _ = Task.Run(() => ProbeUntilStoppedAsync(endpoint, stopping.Token));
            }
        }
    }

    // The process that the next call goes to, or null when the call tried all of them.
    internal PooledEndpoint? Choose(IReadOnlyCollection<PooledEndpoint> tried)
    {
        var first = unchecked((uint)Interlocked.Increment(ref turn));
        PooledEndpoint? best = null;
        var bestRank = (State: EndpointState.Silent, Calls: int.MaxValue);
        for (var offset = 0u; offset < endpoints.Length; offset++)
        {
            var endpoint = endpoints[(first + offset) % (uint)endpoints.Length];
            if (tried.Contains(endpoint))
            {
                continue;
            }

            // A process that was not asked yet counts as ready.
            var rank = (State: endpoint.State == EndpointState.Unknown ? EndpointState.Ready : endpoint.State, Calls: endpoint.CallsUnderWay);
            if (best is null || rank.CompareTo(bestRank) < 0)
            {
                best = endpoint;
                bestRank = rank;
            }
        }

        return best;
    }

    // The process refused a connection or broke one, so it is gone until it answers a probe again.
    internal void LostConnection(PooledEndpoint endpoint)
    {
        ChangeState(endpoint, EndpointState.Unreachable);
    }

    // An answer, whatever it says, shows that the process is alive.
    internal void Answered(PooledEndpoint endpoint)
    {
        endpoint.AnsweredAt(timeProvider.GetTimestamp());
    }

    internal void RecordMove(PooledEndpoint from, PooledEndpoint to, CallLoss loss, RepeatRule rule)
    {
        var wasSent = loss == CallLoss.CutOff;
        Interlocked.Increment(ref wasSent ? ref callsRepeated : ref callsNotConnected);
        movedCalls.Add(
            1,
            new KeyValuePair<string, object?>("service", service),
            new KeyValuePair<string, object?>("reason", wasSent ? CutOffReason : NotConnectedReason));
        if (wasSent)
        {
            logger.LogInformation(
                "A call to {Service} at {Address} was cut off and is sent once more to {OtherAddress}, which its repeat rule {RepeatRule} allows.",
                service,
                from.Address,
                to.Address,
                rule);
        }

        if (loss == CallLoss.SlowConnection)
        {
            logger.LogInformation(
                "A call found no connection to {Service} at {Address} in time and goes to {OtherAddress}.",
                service,
                from.Address,
                to.Address);
            return;
        }

        // The process is gone, so these are told together when it is back.
        from.CallMovedAway();
    }

    // Asks one process for its readiness and keeps the answer. False when it had no time for the
    // question but is alive, so the question is still open.
    internal async Task<bool> ProbeAsync(PooledEndpoint endpoint, CancellationToken cancellationToken)
    {
        var asked = timeProvider.GetTimestamp();
        using var timeout = new CancellationTokenSource(ProbeTimeout, timeProvider);
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        EndpointState state;
        try
        {
            using var response = await prober.GetAsync(new Uri(endpoint.Address, ReadinessPath), ended.Token);
            state = response.IsSuccessStatusCode
                ? EndpointState.Ready
                : SaysStopping(await response.Content.ReadAsStringAsync(ended.Token))
                    ? EndpointState.Stopping
                    : EndpointState.NotReady;
            Answered(endpoint);
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return true;
            }

            // A process that answered a call just now is only busy, and calls that left it would
            // make the other one busy too.
            var justNow = timeProvider.GetTimestamp() - (long)(ProbeInterval.TotalSeconds * timeProvider.TimestampFrequency);
            if (exception is OperationCanceledException && endpoint.HasAnsweredSince(justNow))
            {
                return false;
            }

            state = exception is OperationCanceledException ? EndpointState.Silent : EndpointState.Unreachable;
        }

        ChangeState(endpoint, state);
        // A refused or broken connection has ended the calls under way itself, but a silent process
        // may keep them for ever. They leave it when another one has answered meanwhile: a pause
        // that hits all of them ends sooner than the same work done twice.
        if (state == EndpointState.Silent && endpoints.Any(other => other != endpoint && other.HasAnsweredSince(asked)))
        {
            endpoint.CutOffCalls();
        }

        return true;
    }

    internal IReadOnlyList<PooledEndpoint> Endpoints => endpoints;

    private async Task ProbeUntilStoppedAsync(PooledEndpoint endpoint, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                try
                {
                    if (!await ProbeAsync(endpoint, cancellationToken))
                    {
                        continue;
                    }
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    logger.LogError(exception, "The readiness of {Service} at {Address} could not be read.", service, endpoint.Address);
                }

                await Task.Delay(ProbeInterval, timeProvider, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void ChangeState(PooledEndpoint endpoint, EndpointState state)
    {
        var before = endpoint.Exchange(state);
        if (before == state || (before == EndpointState.Unknown && state == EndpointState.Ready))
        {
            return;
        }

        if (state == EndpointState.Ready)
        {
            logger.LogInformation(
                "{Service} at {Address} is ready again and gets calls. {MovedCalls} calls on their way to it went to another process.",
                service,
                endpoint.Address,
                endpoint.TakeMovedCalls());
            return;
        }

        if (state == EndpointState.Stopping)
        {
            logger.LogInformation("{Service} at {Address} is stopping, so calls go to the other processes.", service, endpoint.Address);
            return;
        }

        // Unreachable and silent are the same news.
        if (state >= EndpointState.Unreachable && before >= EndpointState.Unreachable)
        {
            return;
        }

        logger.LogWarning(
            "{Service} at {Address} is {State}, so calls go to the other processes while they answer better.",
            service,
            endpoint.Address,
            state switch
            {
                EndpointState.NotReady => "not ready",
                EndpointState.Unreachable => "not reachable",
                _ => "not answering"
            });
    }

    private static bool SaysStopping(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("status", out var status)
                && status.ValueKind == JsonValueKind.String
                && status.ValueEquals(StoppingStatus);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

// In the order in which a call prefers them.
internal enum EndpointState
{
    Unknown = 0,
    Ready = 1,

    // Answers, but says that a dependency of it does not.
    NotReady = 2,

    // Finishes what it has and takes no more soon.
    Stopping = 3,

    // Refuses or breaks connections.
    Unreachable = 4,

    // Says nothing: a machine that went away, or a process that hangs.
    Silent = 5
}

internal sealed class PooledEndpoint(Uri address)
{
    private int state = (int)EndpointState.Unknown;
    private int callsUnderWay;
    private int movedCalls;
    private long lastAnswer = long.MinValue;
    private CancellationTokenSource silence = new();

    public Uri Address { get; } = address;

    public EndpointState State => (EndpointState)Volatile.Read(ref state);

    public int CallsUnderWay => Volatile.Read(ref callsUnderWay);

    // Cancelled when the process went silent while another one answers.
    public CancellationToken Silence => Volatile.Read(ref silence).Token;

    public void BeginCall()
    {
        Interlocked.Increment(ref callsUnderWay);
    }

    public void EndCall()
    {
        Interlocked.Decrement(ref callsUnderWay);
    }

    public void AnsweredAt(long timestamp)
    {
        Volatile.Write(ref lastAnswer, timestamp);
    }

    public bool HasAnsweredSince(long timestamp)
    {
        return Volatile.Read(ref lastAnswer) >= timestamp;
    }

    public void CallMovedAway()
    {
        Interlocked.Increment(ref movedCalls);
    }

    // The calls that moved away since the last time this was asked.
    public int TakeMovedCalls()
    {
        return Interlocked.Exchange(ref movedCalls, 0);
    }

    public EndpointState Exchange(EndpointState next)
    {
        return (EndpointState)Interlocked.Exchange(ref state, (int)next);
    }

    // The source is not disposed: a call that starts now may still read its token.
    public void CutOffCalls()
    {
        Interlocked.Exchange(ref silence, new CancellationTokenSource()).Cancel();
    }
}
