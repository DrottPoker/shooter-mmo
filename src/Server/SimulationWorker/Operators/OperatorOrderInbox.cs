using Mmorpg.SimulationWorker.GameServiceApi;

namespace Mmorpg.SimulationWorker.Operators;

// Hands the operator orders of the newest heartbeat answer to the realtime loop. Only the newest
// list counts, because every answer lists the orders that are still open.
public sealed class OperatorOrderInbox
{
    private IReadOnlyList<SimulationCharacterOrder>? newest;

    public void Put(IReadOnlyList<SimulationCharacterOrder> orders)
    {
        ArgumentNullException.ThrowIfNull(orders);
        Volatile.Write(ref newest, orders);
    }

    // The list that no one took yet, or null.
    public IReadOnlyList<SimulationCharacterOrder>? Take()
    {
        return Volatile.Read(ref newest) is null ? null : Interlocked.Exchange(ref newest, null);
    }
}
