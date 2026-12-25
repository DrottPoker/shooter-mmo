using System.Collections.Concurrent;

namespace Mmorpg.GameService.Accounts;

// What a process of the directory does for every group again and again. Each group is a part of its
// own: a round leaves out the parts that an earlier round still works on, so a group that is slow
// never delays the next round of the others.
internal sealed class GroupRounds
{
    private readonly ConcurrentDictionary<object, byte> running = new();

    // Zero when an earlier round still works on the part.
    public async Task<int> RunPartAsync(object part, Func<Task<int>> runAsync)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(runAsync);
        if (!running.TryAdd(part, 0))
        {
            return 0;
        }

        try
        {
            return await runAsync();
        }
        finally
        {
            running.TryRemove(part, out _);
        }
    }

    // Starts a round at every tick and waits for all of them at the end. The round handles its own
    // failures.
    public static async Task RepeatAsync(TimeSpan interval, Func<Task> roundAsync, CancellationToken stoppingToken)
    {
        ArgumentNullException.ThrowIfNull(roundAsync);
        var rounds = new List<Task>();
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                rounds.RemoveAll(round => round.IsCompleted);
                rounds.Add(roundAsync());
            }
        }
        finally
        {
            await Task.WhenAll(rounds);
        }
    }
}
