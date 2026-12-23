using System.Diagnostics;
using Mmorpg.Server.Common.Timing;

namespace Mmorpg.Tools.StackStressGenerator;

// The clock of an open-loop run: one thread that starts every entry when it is due, in order of
// due time, whatever happened to the ones before it. The entries only start work and never wait.
public sealed class ShardsSchedule : IDisposable
{
    // An entry added while the thread waits is started at most this late.
    private static readonly TimeSpan LongestWait = TimeSpan.FromMilliseconds(1);

    private readonly object gate = new();
    private readonly PriorityQueue<Action<long>, long> entries = new();
    private readonly CancellationTokenSource stop;
    private readonly TaskCompletionSource completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread thread;
    private long endsAt = long.MaxValue;

    public ShardsSchedule(CancellationToken cancellationToken)
    {
        stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        thread = new Thread(Run) { IsBackground = true, Name = "shards-schedule" };
        thread.Start();
    }

    // Ends once every entry due before EndAt has started, and fails when one of them threw.
    public Task Completion => completed.Task;

    public void At(long due, Action<long> start)
    {
        lock (gate)
        {
            entries.Enqueue(start, due);
        }
    }

    // Starts at firstDue and again after each interval, counted from the due time and not from
    // when it started, so a late start never thins the load. The interval runs on this thread.
    public void Every(long firstDue, Func<TimeSpan> interval, Action<long> start)
    {
        At(firstDue, Fire);

        void Fire(long due)
        {
            At(Add(due, interval()), Fire);
            start(due);
        }
    }

    // Leaves out what is due from this time on; everything due before it still starts.
    public void EndAt(long timestamp) => Volatile.Write(ref endsAt, timestamp);

    // Stops the thread and returns how many entries it should have started and did not.
    public int Stop()
    {
        stop.Cancel();
        thread.Join();
        lock (gate)
        {
            return entries.UnorderedItems.Count(entry => entry.Priority < Volatile.Read(ref endsAt));
        }
    }

    public static long Add(long timestamp, TimeSpan duration)
    {
        return timestamp + (long)(duration.TotalSeconds * Stopwatch.Frequency);
    }

    public void Dispose()
    {
        Stop();
        stop.Dispose();
    }

    private void Run()
    {
        try
        {
            using var timer = new PreciseLoopTimer();
            while (!stop.IsCancellationRequested)
            {
                var now = Stopwatch.GetTimestamp();
                Action<long>? start = null;
                long due;
                lock (gate)
                {
                    due = entries.TryPeek(out _, out var next) ? next : long.MaxValue;
                    if (due <= now && due < Volatile.Read(ref endsAt))
                    {
                        start = entries.Dequeue();
                    }
                }

                if (start is not null)
                {
                    start(due);
                    continue;
                }

                if (now >= Volatile.Read(ref endsAt))
                {
                    completed.TrySetResult();
                    return;
                }

                var untilDue = due == long.MaxValue ? LongestWait : Stopwatch.GetElapsedTime(now, due);
                timer.Wait(untilDue < LongestWait ? untilDue : LongestWait, stop.Token);
            }

            completed.TrySetCanceled();
        }
        catch (Exception exception)
        {
            completed.TrySetException(exception);
        }
    }
}
