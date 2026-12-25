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

    // Of a scenario whose players move to the other group. A group move is one wait of the player and
    // holds other calls, so it is no call to a service itself.
    public const string MoveJoinTicket = "move_join_ticket";
    public const string GroupMove = "group_move";

    public static readonly IReadOnlyList<string> All =
    [
        RegistryHeartbeat, SessionComparison, Checkpoint, CharacterCreate, Kit, JoinTicket, JoinConsume, QuestLogRead,
        ItemMove, MobLootGrant, ItemStateRead, SessionRelease, WorkerOffline
    ];

    public static readonly IReadOnlyList<string> Moves = [MoveJoinTicket, GroupMove];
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

    // The same calls once more by their group, for a run with two; one group is the whole run.
    private readonly Dictionary<string, Kind>[] groups = [];
    private readonly ConcurrentDictionary<Call, byte> open = new();
    private readonly object latenessGate = new();
    private readonly StressLatencyAccumulator lateness;
    private long neverSent;
    private long steadyStart = long.MaxValue;
    private long steadyEnd = long.MaxValue;

    public ShardsCalls(int seed, int shardGroups = 1, bool hasMoves = false)
    {
        string[] names = hasMoves ? [.. ShardsCallKind.All, .. ShardsCallKind.Moves] : [.. ShardsCallKind.All];
        kinds = CreateKinds(seed);
        lateness = new StressLatencyAccumulator(seed);
        if (shardGroups > 1)
        {
            groups = Enumerable.Range(1, shardGroups).Select(group => CreateKinds(unchecked(seed + (group * 100)))).ToArray();
        }

        Dictionary<string, Kind> CreateKinds(int first)
        {
            return names
                .Select((name, index) => (name, kind: new Kind(name, unchecked(first + index + 1))))
                .ToDictionary(entry => entry.name, entry => entry.kind, StringComparer.Ordinal);
        }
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
    // Returns whether the call succeeded. The group is the one that does the work, or 0 for a call
    // that only DirectoryService answers.
    public Task<bool> Start(
        string kind,
        long due,
        Func<CancellationToken, Task<string?>> send,
        CancellationToken cancellationToken,
        int group = 0)
    {
        var call = Add(kind, due, group);
        return Task.Run(() =>
        {
            call.IsSent = true;
            RecordLateness(call, Stopwatch.GetTimestamp());
            return SendAsync(call, send, cancellationToken);
        });
    }

    // Makes a call now for a caller that waits for it, and returns whether it succeeded.
    public Task<bool> RunAsync(
        string kind,
        Func<CancellationToken, Task<string?>> send,
        CancellationToken cancellationToken,
        int group = 0)
    {
        var call = Add(kind, Stopwatch.GetTimestamp(), group);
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
                var steadyMilliseconds = SteadyMilliseconds(call, now, failed: true);
                call.Kind.Unanswered(steadyMilliseconds);
                call.OfGroup?.Unanswered(steadyMilliseconds);
                Stop?.Record(call.Kind.Name, Stopwatch.GetElapsedTime(call.Due, now).TotalMilliseconds, UnansweredCode);
                continue;
            }

            Interlocked.Increment(ref neverSent);
            RecordLateness(call, now);
        }
    }

    public IReadOnlyDictionary<string, ShardsCallSummary> Capture()
    {
        return Capture(kinds);
    }

    // The kinds of calls that this group, counted from 1, got.
    public IReadOnlyDictionary<string, ShardsCallSummary> CaptureGroup(int group)
    {
        return Capture(groups.Length == 0 ? kinds : groups[group - 1])
            .Where(call => call.Value.Calls > 0 && call.Key != ShardsCallKind.CharacterCreate)
            .ToDictionary(call => call.Key, call => call.Value, StringComparer.Ordinal);
    }

    private static Dictionary<string, ShardsCallSummary> Capture(Dictionary<string, Kind> kinds)
    {
        return kinds.ToDictionary(entry => entry.Key, entry => entry.Value.Capture(), StringComparer.Ordinal);
    }

    public (StressLatencySummary? Lateness, long NeverSent) CaptureLateness()
    {
        lock (latenessGate)
        {
            return (lateness.CaptureSummary(), Interlocked.Read(ref neverSent));
        }
    }

    private Call Add(string kind, long due, int group)
    {
        var call = new Call(kinds[kind], due, groups.Length == 0 || group == 0 ? null : groups[group - 1][kind]);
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

        var steadyMilliseconds = SteadyMilliseconds(call, answered, failed: code is not null);
        call.Kind.Answered(code, steadyMilliseconds);
        call.OfGroup?.Answered(code, steadyMilliseconds);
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

    private sealed class Call(Kind kind, long due, Kind? ofGroup)
    {
        private volatile bool sent;

        public Kind Kind => kind;

        // The same kind among the calls of its group, or null.
        public Kind? OfGroup => ofGroup;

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
