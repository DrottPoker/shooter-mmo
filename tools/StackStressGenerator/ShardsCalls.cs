using System.Collections.Concurrent;
using System.Diagnostics;

namespace Mmorpg.Tools.StackStressGenerator;

// The kinds of calls that a Shard's worker and its players make, by their report names.
public static class ShardsCallKind
{
    public const string RegistryHeartbeat = "registry_heartbeat";
    public const string SessionComparison = "session_comparison";
    public const string Checkpoint = "checkpoint";
    public const string CharacterCreate = "character_create";
    public const string Kit = "kit";
    public const string JoinTicket = "join_ticket";
    public const string JoinConsume = "join_consume";
    public const string QuestLogRead = "quest_log_read";
    public const string ItemMove = "item_move";
    public const string MobLootGrant = "mob_loot_grant";
    public const string ItemStateRead = "item_state_read";
    public const string SessionRelease = "session_release";
    public const string WorkerOffline = "worker_offline";

    public static readonly IReadOnlyList<string> All =
    [
        RegistryHeartbeat, SessionComparison, Checkpoint, CharacterCreate, Kit, JoinTicket, JoinConsume, QuestLogRead,
        ItemMove, MobLootGrant, ItemStateRead, SessionRelease, WorkerOffline
    ];
}

// Counts and times every call of a game-service run. A call exists from the moment it is due, so
// one that is never answered, or never even sent, is still there when the run ends.
public sealed class ShardsCalls
{
    public const string UnansweredCode = "unanswered";

    // The response time that a failed call counts with at least. Its player got no result, so a
    // quick refusal must not make GameService look fast. As long as a worker waits for an answer.
    public const double FailedCallMilliseconds = 5_000;

    private readonly Dictionary<string, Kind> kinds;
    private readonly ConcurrentDictionary<Call, byte> open = new();
    private readonly object latenessGate = new();
    private readonly StressLatencyAccumulator lateness;
    private long neverSent;
    private long steadyStart = long.MaxValue;
    private long steadyEnd = long.MaxValue;

    public ShardsCalls(int seed)
    {
        kinds = ShardsCallKind.All
            .Select((name, index) => (name, kind: new Kind(name, unchecked(seed + index + 1))))
            .ToDictionary(entry => entry.name, entry => entry.kind, StringComparer.Ordinal);
        lateness = new StressLatencyAccumulator(seed);
    }

    // Counts the calls around the stop of a GameService process, or null for a run without one.
    public StressGameServiceStopTracker? Stop { get; init; }

    public int Open => open.Count;

    public long Failures => kinds.Values.Sum(kind => kind.Failures);

    public long Total => kinds.Values.Sum(kind => kind.Calls);

    // The steady interval holds the calls due from start until end.
    public void BeginSteady(long timestamp) => Volatile.Write(ref steadyStart, timestamp);

    public void EndSteady(long timestamp) => Volatile.Write(ref steadyEnd, timestamp);

    // Sends a scheduled call on the thread pool, so the schedule never waits for an answer. How
    // long the schedule and the thread pool took to get to it is the generator's own lateness.
    // Returns whether the call succeeded.
    public Task<bool> Start(string kind, long due, Func<CancellationToken, Task<string?>> send, CancellationToken cancellationToken)
    {
        var call = Add(kind, due);
        return Task.Run(() =>
        {
            call.IsSent = true;
            RecordLateness(call, Stopwatch.GetTimestamp());
            return SendAsync(call, send, cancellationToken);
        });
    }

    // Makes a call now for a caller that waits for it, and returns whether it succeeded.
    public Task<bool> RunAsync(string kind, Func<CancellationToken, Task<string?>> send, CancellationToken cancellationToken)
    {
        var call = Add(kind, Stopwatch.GetTimestamp());
        call.IsSent = true;
        return SendAsync(call, send, cancellationToken);
    }

    // Every call that is still open has no answer and never gets one that counts. The schedule
    // names the calls that it never even started.
    public void Close(int neverStarted)
    {
        Interlocked.Add(ref neverSent, neverStarted);
        var now = Stopwatch.GetTimestamp();
        foreach (var call in open.Keys)
        {
            if (!open.TryRemove(call, out _))
            {
                continue;
            }

            if (call.IsSent)
            {
                call.Kind.Unanswered(SteadyMilliseconds(call, now, failed: true));
                Stop?.Record(call.Kind.Name, Stopwatch.GetElapsedTime(call.Due, now).TotalMilliseconds, UnansweredCode);
                continue;
            }

            Interlocked.Increment(ref neverSent);
            RecordLateness(call, now);
        }
    }

    public IReadOnlyDictionary<string, ShardsCallSummary> Capture()
    {
        return ShardsCallKind.All.ToDictionary(name => name, name => kinds[name].Capture(), StringComparer.Ordinal);
    }

    public (StressLatencySummary? Lateness, long NeverSent) CaptureLateness()
    {
        lock (latenessGate)
        {
            return (lateness.CaptureSummary(), Interlocked.Read(ref neverSent));
        }
    }

    private Call Add(string kind, long due)
    {
        var call = new Call(kinds[kind], due);
        open[call] = 0;
        return call;
    }

    private void RecordLateness(Call call, long now)
    {
        if (!IsSteady(call.Due))
        {
            return;
        }

        lock (latenessGate)
        {
            lateness.Record(Math.Max(0d, Stopwatch.GetElapsedTime(call.Due, now).TotalMilliseconds));
        }
    }

    // The send returns null for a success and otherwise the code of its failure.
    private async Task<bool> SendAsync(Call call, Func<CancellationToken, Task<string?>> send, CancellationToken cancellationToken)
    {
        string? code;
        try
        {
            code = await send(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The run stopped waiting for it; Close counts it.
            return false;
        }
        catch (FullStackApiException exception)
        {
            code = exception.Code;
        }
        catch (Exception exception)
        {
            // The type alone: a message may hold what was sent.
            code = "generator_" + exception.GetType().Name;
        }

        var answered = Stopwatch.GetTimestamp();
        if (!open.TryRemove(call, out _))
        {
            return false;
        }

        call.Kind.Answered(code, SteadyMilliseconds(call, answered, failed: code is not null));
        Stop?.Record(call.Kind.Name, Stopwatch.GetElapsedTime(call.Due, answered).TotalMilliseconds, code);
        return code is null;
    }

    // Null for a call that was not due in the steady interval.
    private double? SteadyMilliseconds(Call call, long ended, bool failed)
    {
        if (!IsSteady(call.Due))
        {
            return null;
        }

        var elapsed = Stopwatch.GetElapsedTime(call.Due, ended).TotalMilliseconds;
        return failed ? Math.Max(elapsed, FailedCallMilliseconds) : elapsed;
    }

    private bool IsSteady(long due) => due >= Volatile.Read(ref steadyStart) && due < Volatile.Read(ref steadyEnd);

    private sealed class Call(Kind kind, long due)
    {
        private volatile bool sent;

        public Kind Kind => kind;

        public long Due => due;

        public bool IsSent
        {
            get => sent;
            set => sent = value;
        }
    }

    private sealed class Kind(string name, int seed)
    {
        public string Name => name;

        private readonly object gate = new();
        private readonly StressLatencyAccumulator latencies = new(seed);
        private readonly Dictionary<string, long> failureCodes = new(StringComparer.Ordinal);
        private long calls;
        private long steadyCalls;
        private long failures;
        private long unanswered;

        public long Calls => Interlocked.Read(ref calls);

        public long Failures => Interlocked.Read(ref failures);

        public void Answered(string? code, double? steadyMilliseconds)
        {
            lock (gate)
            {
                Count(steadyMilliseconds);
                if (code is not null)
                {
                    Fail(code);
                }
            }
        }

        public void Unanswered(double? steadyMilliseconds)
        {
            lock (gate)
            {
                Count(steadyMilliseconds);
                unanswered++;
                Fail(UnansweredCode);
            }
        }

        public ShardsCallSummary Capture()
        {
            lock (gate)
            {
                return new ShardsCallSummary(
                    calls,
                    steadyCalls,
                    failures,
                    unanswered,
                    new SortedDictionary<string, long>(failureCodes, StringComparer.Ordinal),
                    latencies.CaptureSummary());
            }
        }

        private void Count(double? steadyMilliseconds)
        {
            calls++;
            if (steadyMilliseconds is { } milliseconds)
            {
                steadyCalls++;
                latencies.Record(milliseconds);
            }
        }

        private void Fail(string code)
        {
            failures++;
            failureCodes[code] = failureCodes.GetValueOrDefault(code) + 1;
        }
    }
}
