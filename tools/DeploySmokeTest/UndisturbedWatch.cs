using System.Diagnostics;
using Mmorpg.Tools.SimulationBotClient;

namespace Mmorpg.Tools.DeploySmokeTest;

// A player who walks in one group while the other one is away. It measures the longest time without
// news from the worker, and asks its own group for its items once a second.
public sealed class UndisturbedWatch(RealtimeBot bot, Func<CancellationToken, Task<bool>> askAsync)
{
    // The worker sends more than ten snapshots a second. A player sees a pause of this length.
    private static readonly TimeSpan LongestAccepted = TimeSpan.FromSeconds(1);

    private TimeSpan longest;
    private int asked;
    private int unanswered;

    // Runs until the token is cancelled, and then says whether the player noticed anything.
    public async Task<(bool Undisturbed, string Detail)> RunAsync(CancellationToken stop)
    {
        var started = Stopwatch.GetTimestamp();
        await Task.WhenAll(WalkAsync(stop), AskAsync(stop));
        return (
            bot.State == SimulationBotClientState.Joined && longest < LongestAccepted && asked > 0 && unanswered == 0,
            $"{bot.Name} is {bot.State} after {Stopwatch.GetElapsedTime(started).TotalSeconds:0} s, the longest time without a"
            + $" snapshot was {longest.TotalMilliseconds:0} ms, and {asked - unanswered} of {asked} questions to its group were answered");
    }

    private async Task WalkAsync(CancellationToken stop)
    {
        var received = bot.Capture().SnapshotsReceived;
        var receivedAt = Stopwatch.GetTimestamp();
        while (!stop.IsCancellationRequested && bot.State == SimulationBotClientState.Joined)
        {
            bot.Poll();
            var now = bot.Capture().SnapshotsReceived;
            var silence = Stopwatch.GetElapsedTime(receivedAt);
            longest = silence > longest ? silence : longest;
            if (now != received)
            {
                (received, receivedAt) = (now, Stopwatch.GetTimestamp());
            }

            await Task.Delay(5, CancellationToken.None);
        }
    }

    private async Task AskAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            asked++;
            unanswered += await askAsync(CancellationToken.None) ? 0 : 1;
            await Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None);
        }
    }
}
