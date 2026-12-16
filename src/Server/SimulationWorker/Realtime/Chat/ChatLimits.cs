using Mmorpg.SimulationWorker.Sessions;
using Channel = Mmorpg.GameProtocol.RealtimeChatChannel;
using Outcome = Mmorpg.GameProtocol.RealtimeChatOutcome;

namespace Mmorpg.SimulationWorker.Realtime;

// Each accepted message reserves one interval. Check all applicable budgets
// before charging any of them, including the account across character changes.
internal sealed class ChatLimits(TimeProvider time)
{
    private readonly Dictionary<Guid, TimeSpan> filters = [];
    private readonly Dictionary<Guid, TimeSpan> local = [];
    private readonly Dictionary<Guid, TimeSpan> shard = [];
    private readonly Dictionary<Guid, TimeSpan> accounts = [];
    private readonly long start = time.GetTimestamp();
    private readonly Queue<TimeSpan> global = [];

    public bool CanChangeFilter(Guid account) => Reserve(filters, account, time.GetElapsedTime(start), 0.5, 6);

    public Outcome Admit(ActiveSimulationSession session, Channel channel)
    {
        var now = time.GetElapsedTime(start);
        var character = session.CharacterId;
        if (channel != Channel.Shard)
        {
            return Reserve(local, character, now, 0.5, 5) ? Outcome.Sent : Outcome.SlowDown;
        }

        var young = !session.IsSyntheticBot
            && (session.AccountCreatedAt is not { } created || created > time.GetUtcNow().UtcDateTime.AddDays(-1));
        if (young && accounts.GetValueOrDefault(session.AccountId) > now)
        {
            return Outcome.NewAccount;
        }

        while (global.TryPeek(out var oldest) && now - oldest >= TimeSpan.FromSeconds(1))
        {
            global.Dequeue();
        }

        if (global.Count >= 10)
        {
            return Outcome.ShardBusy;
        }

        if (!Reserve(shard, character, now, 3, 3))
        {
            return Outcome.SlowDown;
        }

        global.Enqueue(now);
        if (young)
        {
            accounts[session.AccountId] = now + TimeSpan.FromSeconds(15);
        }

        return Outcome.Sent;
    }

    private static TimeSpan Later(TimeSpan left, TimeSpan right) => left > right ? left : right;

    private static bool Reserve(Dictionary<Guid, TimeSpan> budget, Guid key, TimeSpan now, double seconds, int burst)
    {
        var next = Later(now, budget.GetValueOrDefault(key));
        if (next - now > TimeSpan.FromSeconds(seconds * (burst - 1)))
        {
            return false;
        }

        budget[key] = next + TimeSpan.FromSeconds(seconds);
        return true;
    }

    public void Prune()
    {
        var now = time.GetElapsedTime(start);
        RemoveElapsed(filters, now);
        RemoveElapsed(local, now);
        RemoveElapsed(shard, now);
        RemoveElapsed(accounts, now);
    }

    private static void RemoveElapsed(Dictionary<Guid, TimeSpan> budget, TimeSpan now)
    {
        foreach (var (id, deadline) in budget)
        {
            if (deadline <= now)
            {
                budget.Remove(id);
            }
        }
    }
}
