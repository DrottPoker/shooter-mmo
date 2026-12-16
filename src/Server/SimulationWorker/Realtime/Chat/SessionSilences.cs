using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Realtime;

// A reconnect can rotate the token while keeping the simulation session.
internal sealed class SessionSilences(ActiveSimulationSessionStore store)
{
    private sealed record Filter(Guid CharacterId)
    {
        public HashSet<Guid> Accounts { get; } = [];
        public Dictionary<Guid, (long Revision, long Until)> Pending { get; } = [];
    }

    private readonly Dictionary<Guid, Filter> filters = [];

    public bool Contains(ActiveSimulationSession recipient, Guid senderAccount)
    {
        // Peer contexts keep the join snapshot. A heartbeat may have replaced its filter.
        if (store.TryGet(recipient.CharacterId, out var current)
            && current?.SimulationSessionId == recipient.SimulationSessionId
            && current.BlockedAccounts?.Contains(senderAccount) == true)
        {
            return true;
        }

        return filters.TryGetValue(recipient.SimulationSessionId, out var filter)
            && (filter.Accounts.Contains(senderAccount)
                || (filter.Pending.TryGetValue(senderAccount, out var pending)
                    && current?.BlockRevision == pending.Revision && Environment.TickCount64 < pending.Until));
    }

    public bool Add(ActiveSimulationSession recipient, Guid senderAccount, bool pending = false)
    {
        if (!filters.TryGetValue(recipient.SimulationSessionId, out var filter))
        {
            filter = new Filter(recipient.CharacterId);
            filters.Add(recipient.SimulationSessionId, filter);
        }

        if (pending)
        {
            if (filter.Pending.Count >= 200 || !store.TryGet(recipient.CharacterId, out var current)
                || current?.SimulationSessionId != recipient.SimulationSessionId)
            {
                return false;
            }

            // Cover the next copy, including a fast unblock that skips the blocked revision.
            filter.Pending[senderAccount] = (current.BlockRevision, Environment.TickCount64 + 45_000);
            return true;
        }

        if (filter.Accounts.Count >= 200)
        {
            return filter.Accounts.Contains(senderAccount);
        }

        filter.Accounts.Add(senderAccount);
        return true;
    }

    public void Clear(Guid sessionId) => filters.Remove(sessionId);

    public void Prune()
    {
        foreach (var (id, filter) in filters)
        {
            if (!store.TryGet(filter.CharacterId, out var session) || session?.SimulationSessionId != id)
            {
                filters.Remove(id);
            }
            else
            {
                foreach (var (account, pending) in filter.Pending)
                {
                    if (session.BlockRevision != pending.Revision || Environment.TickCount64 >= pending.Until)
                    {
                        filter.Pending.Remove(account);
                    }
                }
            }
        }
    }
}
