using Mmorpg.GameService.Platform.Http;
using Mmorpg.Testing.Load;

namespace Mmorpg.DirectoryService.Tests;

// An answer that says no. The service said it, so it is a failed call and not a wrong answer.
internal sealed class LoadRefusal(string why) : Exception(why);

// A player of the load: an account with one character, and where its group has it.
internal sealed class DirectoryLoadPlayer(int number, int group)
{
    public int Number { get; } = number;
    public int Group { get; } = group;
    public Guid AccountId { get; } = DirectoryLoadData.IdOf("account", number);
    public Guid CharacterId { get; } = DirectoryLoadData.IdOf("character", number);
    public string Name { get; } = $"Hero{number}";

    // An address of its own, so the limits per address count as they do for real players.
    public string Address { get; } = $"10.{number >> 16 & 255}.{number >> 8 & 255}.{number & 255}";

    // The login, or none after a logout.
    public string? Token { get; set; }
    public Guid SessionId { get; set; }

    // What the group knows. Every use holds the player.
    public DirectoryLoadPlay? Offered { get; set; }
    public DirectoryLoadPlay? Playing { get; set; }
}

internal sealed record DirectoryLoadPlay(Guid Id, int Attempt, Guid SessionId, int Shard);

// Players that wait for something to do. Thread-safe.
internal sealed class DirectoryLoadPool
{
    private readonly List<DirectoryLoadPlayer> players = [];

    public int Count
    {
        get
        {
            lock (players)
            {
                return players.Count;
            }
        }
    }

    public void Add(DirectoryLoadPlayer player)
    {
        lock (players)
        {
            players.Add(player);
        }
    }

    public DirectoryLoadPlayer? Take()
    {
        lock (players)
        {
            if (players.Count == 0)
            {
                return null;
            }

            var index = Random.Shared.Next(players.Count);
            var player = players[index];
            players[index] = players[^1];
            players.RemoveAt(players.Count - 1);
            return player;
        }
    }

    // Some of them, which stay.
    public DirectoryLoadPlayer[] Peek(int count)
    {
        lock (players)
        {
            return players.Count == 0 ? [] : [.. Enumerable.Range(0, Math.Min(count, players.Count))
                .Select(_ => players[Random.Shared.Next(players.Count)]).Distinct()];
        }
    }

    public DirectoryLoadPlayer[] TakeAll()
    {
        lock (players)
        {
            var all = players.ToArray();
            players.Clear();
            return all;
        }
    }
}

// Sends the calls of a phase at their time and counts the ones that belong to it. A call that fails is
// a result. An answer that is wrong is not: it ends the measurement.
internal sealed class DirectoryLoadTraffic : IDisposable
{
    // How long a client waits for an answer.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private readonly LoadClock clock = new();
    private readonly CancellationTokenSource stopping = new();
    private volatile Phase phase = new(new LoadRecorder(), long.MaxValue, long.MaxValue);
    private volatile Exception? fault;
    private int running;

    // The time in which calls count, so that every kind of call is as frequent at its start as later.
    private sealed record Phase(LoadRecorder Recorder, long From, long To)
    {
        public bool Has(long time) => time >= From && time < To;
    }

    public LoadClock Clock => clock;
    public bool IsStopping => stopping.IsCancellationRequested;

    public void Begin(LoadRecorder recorder, long from, long to) => phase = new Phase(recorder, from, to);

    // For a phase that ends when its work is done.
    public void End() => phase = phase with { To = LoadClock.Now };

    public void Plan(string kind, long scheduled)
    {
        var now = phase;
        if (now.Has(scheduled))
        {
            now.Recorder.Plan(kind);
        }
    }

    // Calls after the last one are part of the work too, so all of it can be waited for.
    public void Start(long due, Func<Task> work)
    {
        Interlocked.Increment(ref running);
        clock.At(due, () => _ = RunAsync(work));
    }

    // Again and again until the answer is disposed. The next time does not wait for this one.
    public IDisposable Every(double seconds, double first, Func<long, Task> work)
    {
        var recurring = new Recurring();
        void Next(long due) => clock.At(due, () =>
        {
            if (!recurring.Stopped && !stopping.IsCancellationRequested)
            {
                Interlocked.Increment(ref running);
                _ = RunAsync(() => work(due));
                Next(LoadClock.After(due, seconds));
            }
        });
        Next(LoadClock.After(LoadClock.Now, first));
        return recurring;
    }

    // Counts as part of the phase when it was scheduled in it. Its latency begins when it was due, which
    // is later than scheduled when the player still waited for the answer before.
    public async Task<T?> CallAsync<T>(
        string kind, long scheduled, long due, Func<CancellationToken, Task<T>> call, bool isPlanned = false)
        where T : class
    {
        if (due > LoadClock.Now)
        {
            throw new InvalidOperationException($"The load sent {kind} before it was due.");
        }

        var now = phase;
        var recorder = now.Has(scheduled) ? now.Recorder : null;
        if (!isPlanned)
        {
            recorder?.Plan(kind);
        }

        recorder?.Late(LoadClock.Milliseconds(due, LoadClock.Now));
        recorder?.Sent(kind);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
        limit.CancelAfter(Patience);
        try
        {
            var answer = await call(limit.Token);
            recorder?.Answered(kind, LoadClock.Milliseconds(due, LoadClock.Now));
            return answer;
        }
        catch (Exception failure) when (failure is LoadRefusal or HttpRequestException or IOException
            or OperationCanceledException or ServiceUnavailableException)
        {
            if (!stopping.IsCancellationRequested)
            {
                // Also one of the seconds before and after the time that counts.
                now.Recorder.Failed(kind, failure is OperationCanceledException
                    ? $"no answer within {Patience.TotalSeconds} seconds" : failure.Message);
            }

            return null;
        }
    }

    public Task<T?> CallNowAsync<T>(string kind, Func<CancellationToken, Task<T>> call)
        where T : class
    {
        var now = LoadClock.Now;
        return CallAsync(kind, now, now, call);
    }

    // Until nothing that was started is under way, and throws what was wrong.
    public async Task DrainAsync(TimeSpan limit, CancellationToken ct)
    {
        for (var end = LoadClock.After(LoadClock.Now, limit.TotalSeconds); Volatile.Read(ref running) > 0; await Task.Delay(20, ct))
        {
            ThrowIfWrong();
            if (LoadClock.Now > end)
            {
                throw new InvalidOperationException($"{running} players still waited for an answer after {limit.TotalSeconds} seconds.");
            }
        }

        ThrowIfWrong();
    }

    public void ThrowIfWrong()
    {
        if (fault is { } wrong)
        {
            throw new InvalidOperationException("DirectoryService gave a wrong answer, or the load is wrong: " + wrong.Message, wrong);
        }
    }

    public void Wrong(Exception failure) => fault ??= failure;

    public void Dispose()
    {
        stopping.Cancel();
        clock.Dispose();
    }

    private async Task RunAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception failure)
        {
            if (!stopping.IsCancellationRequested)
            {
                Wrong(failure);
            }
        }
        finally
        {
            Interlocked.Decrement(ref running);
        }
    }

    private sealed class Recurring : IDisposable
    {
        public volatile bool Stopped;

        public void Dispose() => Stopped = true;
    }
}
