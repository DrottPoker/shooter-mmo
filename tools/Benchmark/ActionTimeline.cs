using System.Globalization;
using System.Text.Json.Serialization;

namespace Mmorpg.Tools.Benchmark;

internal sealed record Mark(long Ticks, string Role, string Stage, string Action, string Key)
{
    internal static Mark Parse(string line)
    {
        if (line.Split(' ') is [var time, "BenchA" or "BenchB", var stage, var action, var key] parts
            && long.TryParse(time, CultureInfo.InvariantCulture, out long ticks) && ticks > 0)
        {
            return new(ticks, parts[1], stage, action, key);
        }
        throw new InvalidDataException("Malformed action evidence.");
    }
}

internal sealed record ActionTime(string Player, string Action, string Key, double FrameMs,
    double? PredictionMs, double WorkerMs, double AfterDeliveryMs);
internal sealed record ClockWindow(double EarliestMs, double LatestMs)
{
    internal double UncertaintyMs => (LatestMs - EarliestMs) / 2;

    internal ClockWindow Intersect(ClockWindow other) =>
        new(Math.Max(EarliestMs, other.EarliestMs), Math.Min(LatestMs, other.LatestMs));

    internal void RequirePrecision(double milliseconds)
    {
        if (EarliestMs > LatestMs || UncertaintyMs > milliseconds)
        {
            throw new InvalidDataException(FormattableString.Invariant($"Clock uncertainty {UncertaintyMs:F1} ms cannot support {milliseconds} ms."));
        }
    }
}

internal sealed record SnapshotGap(string Role, long From, long Until)
{
    public double Milliseconds => (Until - From) / 10000d;

    internal bool Within(long from, long until) => From >= from && Until <= until;

    internal bool Expected(Link link, long outageDrops) =>
        link.OutageMs > 0 && outageDrops > 0 && Milliseconds >= link.OutageMs * 0.9 &&
        Milliseconds <= link.OutageMs + link.ResponseMs;
}

// One of the actions that both players repeat until the load ends, timed by the player's own clock.
internal sealed record Response(string Player, string Action, long From, long Until)
{
    internal double Milliseconds => (Until - From) / 10000d;

    internal bool Within(long from, long until) => From >= from && Until <= until;
}

internal sealed record ActionTimeline(ClockWindow Clock, List<ActionTime> Actions, List<SnapshotGap> Gaps)
{
    // Hundreds per run. The report keeps their percentiles and the archived traces the rest.
    [JsonIgnore]
    public Response[] Responses { get; init; } = [];

    private static double Ms(long delta) => delta / (double)TimeSpan.TicksPerMillisecond;

    internal static ActionTimeline Read(IEnumerable<Mark> evidence)
    {
        var marks = evidence.OrderBy(m => m.Ticks).ToArray();
        var times = new List<ActionTime>();
        double earliest = double.NegativeInfinity;
        double latest = double.PositiveInfinity;
        Mark Find(string role, string stage, string action, string? key = null, long after = 0) =>
            marks.FirstOrDefault(m => m.Role == role && m.Stage == stage && m.Action == action &&
                (key == null || m.Key == key) && m.Ticks >= after)
                ?? throw new InvalidDataException($"Missing {role} {action} {stage} {key}.");

        void Record(string role, string action, Mark input, Mark sent, Mark received, Mark response, Mark delivered, Mark frame)
        {
            if (input.Ticks > sent.Ticks || sent.Ticks > delivered.Ticks || delivered.Ticks > frame.Ticks
                || received.Ticks > response.Ticks)
            {
                throw new InvalidDataException($"Impossible order for {role} {action}.");
            }
            // Both players share one clock. Request and response causality bound server minus client time.
            latest = Math.Min(latest, Ms(received.Ticks - sent.Ticks));
            earliest = Math.Max(earliest, Ms(response.Ticks - delivered.Ticks));
            var prediction = marks.FirstOrDefault(m => m.Role == role && m.Action == action && m.Stage == "prediction"
                && m.Ticks >= input.Ticks && m.Ticks <= frame.Ticks);
            if (prediction == null && action == "move")
            {
                throw new InvalidDataException($"Missing {role} movement prediction.");
            }
            times.Add(new(role, action, frame.Key, Ms(frame.Ticks - input.Ticks),
                prediction == null ? null : Ms(prediction.Ticks - input.Ticks), Ms(response.Ticks - received.Ticks),
                Ms(frame.Ticks - delivered.Ticks)));
        }

        foreach (var role in new[] { "BenchA", "BenchB" })
        {
            long lastJoin = 0;
            foreach (var action in new[] { "login", "rejoin" })
            {
                var input = Find(role, "input", action);
                var frame = Find(role, "frame", action);
                var sent = Find(role, "sent", "login", after: input.Ticks);
                var received = Find(role, "received", "login", frame.Key, lastJoin + 1);
                var result = Find(role, "result", "login", frame.Key, received.Ticks);
                lastJoin = result.Ticks;
                Record(role, action, input, sent, received, result,
                    Find(role, "delivered", "login", frame.Key, sent.Ticks), frame);
            }
            var inputMove = Find(role, "input", "move");
            var receivedMove = Find(role, "received", "move");
            var move = Find(role, "sent", "move", receivedMove.Key, inputMove.Ticks);
            var ack = Find(role, "frame", "move");
            if (uint.Parse(ack.Key, CultureInfo.InvariantCulture) < uint.Parse(move.Key, CultureInfo.InvariantCulture))
            {
                throw new InvalidDataException("Stale movement acknowledgement.");
            }
            Record(role, "move", inputMove, move, receivedMove, Find(role, "result", "ack", ack.Key, receivedMove.Ticks),
                Find(role, "delivered", "ack", ack.Key, move.Ticks), ack);
        }
        foreach (string action in new[] { "inventory", "ability", "loot" })
        {
            var frame = Find("BenchA", "frame", action);
            var input = Find("BenchA", "input", action);
            var sent = Find("BenchA", "sent", action, frame.Key, input.Ticks);
            Record("BenchA", action, input, sent, Find("BenchA", "received", action, frame.Key),
                Find("BenchA", "result", action, frame.Key), Find("BenchA", "delivered", action, frame.Key), frame);
        }
        var attack = Find("BenchA", "input", "ability");
        var ability = Find("BenchA", "frame", "ability");
        var hit = Find("BenchA", "frame", "damage");
        // CombatReplicator.Hit carries neither the cast ID nor the tick. The route waits for this
        // hit on screen before starting auto-attack, so require the first hit after the cast.
        if (hit.Key.Split('/') is not [var source, var target, "0", var damage, var health, ""] ||
            source != Find("BenchA", "frame", "login").Key || target != attack.Key ||
            !int.TryParse(damage, out int amount) || amount <= 0 || !int.TryParse(health, out int remaining) || remaining < 0)
        {
            throw new InvalidDataException("Damage does not match the controlled Heavy Strike.");
        }
        foreach (string role in new[] { "BenchA", "BenchB" })
        {
            var received = Find("BenchA", "received", "ability", ability.Key);
            var first = Find(role, "result", "damage", after: received.Ticks);
            if (first.Key != hit.Key || marks.Count(m => m.Role == role && m.Stage == "result"
                && m.Action == "damage" && m.Key == hit.Key) != 1)
            {
                throw new InvalidDataException($"Ambiguous or different damage for {role}.");
            }
            Record(role, "damage", attack, Find("BenchA", "sent", "ability", ability.Key),
                received, first,
                Find(role, "delivered", "damage", hit.Key), Find(role, "frame", "damage", hit.Key));
        }
        var gaps = marks.Where(m => m.Stage == "resumed" && m.Action == "snapshots")
            .Select(m => new SnapshotGap(m.Role, long.Parse(m.Key, CultureInfo.InvariantCulture), m.Ticks)).ToList();
        return new(new(earliest, latest), times, gaps) { Responses = Repeated(marks) };
    }

    // An action that the end of the run cut off has no frame and does not count.
    private static Response[] Repeated(Mark[] marks)
    {
        var repeated = marks.Where(m => m.Action is "turn" or "swap" or "mend" && m.Stage is "input" or "frame").ToArray();
        var frames = repeated.Where(m => m.Stage == "frame").ToDictionary(m => (m.Role, m.Action, m.Key), m => m.Ticks);
        List<Response> responses = [];
        foreach (var input in repeated.Where(m => m.Stage == "input"))
        {
            if (frames.Remove((input.Role, input.Action, input.Key), out long shown))
            {
                responses.Add(shown >= input.Ticks ? new(input.Role, input.Action, input.Ticks, shown)
                    : throw new InvalidDataException($"Impossible order for {input.Role} {input.Action} {input.Key}."));
            }
        }
        return frames.Count == 0 ? [.. responses] : throw new InvalidDataException("A repeated action has no input.");
    }
}
