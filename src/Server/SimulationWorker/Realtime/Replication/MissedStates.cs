using Mmorpg.GameProtocol;

namespace Mmorpg.SimulationWorker.Realtime;

// The states that a viewer can miss of an entity it sees out of detail. It gets the newest of
// each when the entity comes into detail for it, and otherwise on the entity's slot once a
// second.
[Flags]
internal enum MissedStates : byte
{
    None = 0,
    Combatant = 1,
    Look = 2,
    WorldActor = 4,

    // Only the tool in use, which a look carries too.
    Tool = 8
}

internal static class MissedStateKinds
{
    // Every kind on its own, in the order a viewer gets them.
    public static readonly MissedStates[] All =
        [MissedStates.Combatant, MissedStates.Look, MissedStates.WorldActor, MissedStates.Tool];

    // What the peer gets for the states it missed: the whole look in place of the tool when it
    // missed that too, or when its protocol version has no message for the tool alone.
    public static MissedStates ToSend(MissedStates missed, IRealtimePeerConnection peer)
    {
        return (missed & MissedStates.Tool) != 0
            && ((missed & MissedStates.Look) != 0 || !KnowsTool(peer))
                ? (missed & ~MissedStates.Tool) | MissedStates.Look
                : missed;
    }

    public static bool KnowsTool(IRealtimePeerConnection peer)
    {
        return peer.WireVersion != RealtimeCompatibility.Previous;
    }
}
