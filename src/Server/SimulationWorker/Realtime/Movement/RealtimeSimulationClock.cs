namespace Mmorpg.SimulationWorker.Realtime;

// The fixed-tick server clock. Only the simulation tick loop advances it, and it wraps. A worker
// starts at tick 0; a test may start it elsewhere, such as just before the wrap.
internal sealed class RealtimeSimulationClock(uint serverTick = 0)
{
    public uint ServerTick { get; private set; } = serverTick;

    public void Advance()
    {
        unchecked
        {
            ServerTick++;
        }
    }
}
