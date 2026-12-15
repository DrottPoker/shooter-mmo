using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Realtime;

// A reconnect can rotate the token while keeping the simulation session.
internal sealed class SessionSilences
{
    private sealed record Filter(Guid CharacterId, HashSet<Guid> Accounts);

    private readonly Dictionary<Guid, Filter> filters = [];

    public bool Contains(ActiveSimulationSession recipient, Guid senderAccount)
    {
        return filters.TryGetValue(recipient.SimulationSessionId, out var filter)
            && filter.Accounts.Contains(senderAccount);
    }

    public bool Add(ActiveSimulationSession recipient, Guid senderAccount)
    {
        if (!filters.TryGetValue(recipient.SimulationSessionId, out var filter))
        {
            filter = new Filter(recipient.CharacterId, []);
            filters.Add(recipient.SimulationSessionId, filter);
        }

        if (filter.Accounts.Count >= 200)
        {
            return filter.Accounts.Contains(senderAccount);
        }

        filter.Accounts.Add(senderAccount);
        return true;
    }

    public void Clear(Guid sessionId) => filters.Remove(sessionId);

    public void Prune(ActiveSimulationSessionStore store)
    {
        foreach (var (id, filter) in filters)
        {
            if (!store.TryGet(filter.CharacterId, out var session) || session?.SimulationSessionId != id)
            {
                filters.Remove(id);
            }
        }
    }
}
