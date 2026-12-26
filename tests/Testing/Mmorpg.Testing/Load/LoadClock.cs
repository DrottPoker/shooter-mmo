using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Mmorpg.Testing.Load;

// Starts work at its time, whether the work before it has finished or not. That is what makes a load
// open: a service that is slow gets as many calls as one that is fast. Times are those of Stopwatch.
public sealed class LoadClock : IDisposable
{
    private readonly PriorityQueue<Action, long> waiting = new();
    private readonly AutoResetEvent wake = new(false);
    private readonly Thread thread;
    private bool stopped;

    public LoadClock()
    {
        // Windows wakes a thread every 15.6 milliseconds, unless a program asks for more.
        if (OperatingSystem.IsWindows())
        {
            _ = TimeBeginPeriod(1);
        }

        thread = new Thread(Run) { IsBackground = true, Name = "Load clock", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    public static long Now => Stopwatch.GetTimestamp();

    public static long After(long time, double seconds) => time + (long)(seconds * Stopwatch.Frequency);

    public static double Milliseconds(long from, long to) => (to - from) * 1000d / Stopwatch.Frequency;

    // When each of the calls of a rate is due: evenly, with half a step before the first one. A rate
    // that is too low for one call still makes one, so a short trial run has every kind.
    public static IReadOnlyList<double> Schedule(double perSecond, double seconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(perSecond);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seconds);
        var count = Math.Max(1, (int)Math.Round(perSecond * seconds));
        return [.. Enumerable.Range(0, count).Select(index => (index + 0.5) * seconds / count)];
    }

    // Runs the work on the thread pool when it is due, or at once when that has passed.
    public void At(long due, Action work)
    {
        lock (waiting)
        {
            waiting.Enqueue(work, due);
        }

        wake.Set();
    }

    public Task UntilAsync(long due)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        At(due, reached.SetResult);
        return reached.Task;
    }

    public void Dispose()
    {
        lock (waiting)
        {
            stopped = true;
            waiting.Clear();
        }

        wake.Set();
        thread.Join();
        if (OperatingSystem.IsWindows())
        {
            _ = TimeEndPeriod(1);
        }
    }

    private void Run()
    {
        while (true)
        {
            var wait = Timeout.Infinite;
            lock (waiting)
            {
                if (stopped)
                {
                    return;
                }

                var now = Now;
                while (waiting.TryPeek(out var work, out var due))
                {
                    if (due > now)
                    {
                        wait = Math.Max(1, (int)Milliseconds(now, due));
                        break;
                    }

                    waiting.Dequeue();
                    ThreadPool.UnsafeQueueUserWorkItem(static ready => ready(), work, preferLocal: false);
                }
            }

            wake.WaitOne(wait);
        }
    }

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint TimeBeginPeriod(uint milliseconds);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint TimeEndPeriod(uint milliseconds);
}
