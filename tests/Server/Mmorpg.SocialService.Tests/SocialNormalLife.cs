using System.Collections.Concurrent;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing.Load;

namespace Mmorpg.SocialService.Tests;

// Everything that connected players do at the same time, on a schedule that does not wait for the
// services. One player in ten comes and goes, one in ten changes between Worlds, and the others
// change their presence and write. So nobody waits for a friend who is offline.
internal sealed class SocialNormalLife(
    DirectoryStandIn directory, SocialAccount[] accounts, LoadPlayer[] crowd, IReadOnlyDictionary<string, int> indexes,
    double strangerShare, int multiple, double seconds, Func<int, Task<LoadPlayer>> connect) : IDisposable
{
    // A visit of an hour with 1.5 times in the World, each of which it enters and leaves, a presence
    // change every two minutes and a private message every minute.
    private const double VisitSeconds = 3_600;
    private const double WorldsPerVisit = 1.5;
    private const double PresenceSeconds = 120;
    private const double MailSeconds = 60;

    // How long a player is out of the World or away from the game before it is back.
    private const double OutSeconds = 3;
    private const int Roles = 10;
    private const int Visitor = 0;
    private const int Traveler = 1;

    private readonly LoadClock clock = new();
    private readonly ConcurrentBag<Task> underWay = [];
    private readonly ConcurrentQueue<int> inWorld = Of(crowd.Length, Traveler);
    private readonly ConcurrentQueue<int> outOfWorld = new();
    private readonly ConcurrentQueue<int> online = Of(crowd.Length, Visitor);
    private readonly ConcurrentQueue<int> offline = new();
    private readonly int[] steady = [.. Enumerable.Range(0, crowd.Length).Where(i => i % Roles is not Visitor and not Traveler)];
    private readonly IReadOnlyList<double> worlds = LoadClock.Schedule(multiple * crowd.Length * WorldsPerVisit / VisitSeconds, seconds);
    private readonly IReadOnlyList<double> visits = LoadClock.Schedule(multiple * crowd.Length / VisitSeconds, seconds);
    private readonly IReadOnlyList<double> presences = LoadClock.Schedule(multiple * crowd.Length / PresenceSeconds, seconds);
    private readonly IReadOnlyList<double> letters = Share(multiple * crowd.Length / MailSeconds * (1 - strangerShare), seconds);
    private readonly IReadOnlyList<double> strangerLetters = Share(multiple * crowd.Length / MailSeconds * strangerShare, seconds);

    // Some players are out already when the phase begins, those who travel are not away, and whoever
    // gets a message from a stranger allows it.
    public async Task PrepareAsync(CancellationToken ct)
    {
        if (crowd[steady[0]].Friends.ContainsKey(StrangerOf(0).Name))
        {
            throw new InvalidOperationException("Too few Players for so many Friends: some would have no stranger to write to.");
        }

        var together = new ParallelOptions { MaxDegreeOfParallelism = 64, CancellationToken = ct };
        await Parallel.ForEachAsync(inWorld.Where(i => crowd[i].IsAway).ToArray(), together,
            async (i, token) => await crowd[i].ChangeAsync(FriendsOf(i), token));
        await Parallel.ForEachAsync(Ahead(worlds), together, async (_, token) => await LeaveWorldAsync(token));
        await Parallel.ForEachAsync(Ahead(visits), together, async (_, token) => await LogOutAsync(token));
        await Parallel.ForEachAsync(Enumerable.Range(0, Math.Min(strangerLetters.Count, steady.Length)), together,
            async (index, token) => await StrangerOf(index).OpenToEveryoneAsync(token));

        // They stay out as long as the others: SocialService follows a player's place once in two seconds.
        await Task.Delay(TimeSpan.FromSeconds(OutSeconds), ct);
    }

    // Returns when the time is up. FinishAsync waits for the rest.
    public async Task RunAsync(LoadRecorder recorder, CancellationToken ct)
    {
        var start = LoadClock.Now;
        void Send(string kind, IReadOnlyList<double> schedule, Func<int, long, Task> once)
        {
            foreach (var (index, at) in schedule.Index())
            {
                recorder.Plan(kind);
                var due = LoadClock.After(start, at);
                underWay.Add(Task.Run(async () =>
                {
                    await clock.UntilAsync(due);
                    recorder.Late(LoadClock.Milliseconds(due, LoadClock.Now));
                    recorder.Sent(kind);
                    try
                    {
                        await once(index, due);
                    }
                    // The phase did not hold, and what it used says why.
                    catch (Exception failure) when (!ct.IsCancellationRequested)
                    {
                        recorder.Failed(kind, $"{failure.GetType().Name}: {failure.Message}");
                    }
                }, ct));
            }
        }

        // Most of them are done when the last friend saw it, or when the receipt came.
        void SendAll(string kind, IReadOnlyList<double> schedule, Func<int, Task> once) => Send(kind, schedule, async (index, due) =>
        {
            await once(index);
            recorder.Answered(kind, LoadClock.Milliseconds(due, LoadClock.Now));
        });

        SendAll("presence", presences, index => Steady(index).ChangeAsync(FriendsOf(steady[index % steady.Length]), ct));
        SendAll("mail", letters, index => Steady(index).WriteAsync(FriendsOf(steady[index % steady.Length])[0], ct));
        SendAll("stranger-mail", strangerLetters, index => Steady(index).WriteAsync(StrangerOf(index), ct));
        SendAll("leave-world", worlds, _ => LeaveWorldAsync(ct));
        SendAll("enter-world", worlds, _ => EnterWorldAsync(ct));
        SendAll("disconnect", visits, _ => LogOutAsync(ct));
        Send("connect", visits, (_, due) => LogInAsync(recorder, due, ct));
        await clock.UntilAsync(LoadClock.After(start, seconds));
    }

    public Task FinishAsync() => Task.WhenAll(underWay);

    public void Dispose() => clock.Dispose();

    private static ConcurrentQueue<int> Of(int players, int role) => new(Enumerable.Range(0, players).Where(i => i % Roles == role));

    private static IReadOnlyList<double> Share(double perSecond, double seconds) =>
        perSecond > 0 ? LoadClock.Schedule(perSecond, seconds) : [];

    // As many as leave while one is out, and one more, so that somebody can always come back.
    private IEnumerable<int> Ahead(IReadOnlyList<double> schedule) =>
        Enumerable.Range(0, 1 + (int)Math.Ceiling(schedule.Count / seconds * OutSeconds));

    private static int Take(ConcurrentQueue<int> from) => from.TryDequeue(out var i)
        ? i : throw new InvalidOperationException("Too few Players for the phase normal: nobody is left to come or go.");

    private LoadPlayer Steady(int index) => crowd[steady[index % steady.Length]];

    // Half of all players away from the one who writes, so never a friend.
    private LoadPlayer StrangerOf(int index) => crowd[steady[(index + (steady.Length / 2)) % steady.Length]];

    private LoadPlayer[] FriendsOf(int i) =>
        [.. crowd[i].Friends.Keys.Select(name => indexes[name]).Where(friend => friend % Roles != Visitor).Select(friend => crowd[friend])];

    private async Task LeaveWorldAsync(CancellationToken ct)
    {
        var i = Take(inWorld);
        accounts[i] = accounts[i] with { Character = null, Shard = null, ShardId = null };
        await crowd[i].MoveAsync(FriendsOf(i), "select", () => directory.Change(accounts[i]), ct);
        outOfWorld.Enqueue(i);
    }

    private async Task EnterWorldAsync(CancellationToken ct)
    {
        var i = Take(outOfWorld);
        var shard = Random.Shared.Next(directory.OnlineShards.Length);
        accounts[i] = accounts[i] with { Character = accounts[i].Names[0], Shard = $"Shard{shard}", ShardId = directory.OnlineShards[shard] };
        await crowd[i].MoveAsync(FriendsOf(i), "world", () => directory.Change(accounts[i]), ct);
        inWorld.Enqueue(i);
    }

    private async Task LogOutAsync(CancellationToken ct)
    {
        var i = Take(online);
        await crowd[i].LeaveAsync(FriendsOf(i), ct);
        directory.End(accounts[i].SessionId);
        offline.Enqueue(i);
    }

    // Another login of the account. The friends see the player some time after its client is ready,
    // which is a latency of its own.
    private async Task LogInAsync(LoadRecorder recorder, long due, CancellationToken ct)
    {
        var i = Take(offline);
        var before = crowd[i];
        accounts[i] = accounts[i] with { SessionId = Guid.NewGuid() };
        var seen = LoadPlayer.SeenByAsync(FriendsOf(i), before.Name, "world", ct);
        crowd[i] = await connect(i);
        recorder.Answered("connect", LoadClock.Milliseconds(due, LoadClock.Now));
        Assert.Equal(before.Friends.Count, crowd[i].Friends.Count);
        recorder.Plan("online");
        recorder.Sent("online");
        await seen;
        recorder.Answered("online", LoadClock.Milliseconds(due, LoadClock.Now));
        online.Enqueue(i);
    }
}
