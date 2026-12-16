namespace Mmorpg.SimulationWorker.Realtime;

// The places of the World and the transitions between them: the tick phase that moves a player
// that stepped into a transition volume to the arrival of the other end. The collision streaming
// of the movement feature prefetches arrivals as players approach.
internal static class PlacesFeature
{
    public static void Add(RealtimeCoreServices core, CombatFeature combat)
    {
        new PlaceTransitionTickPhase(
            core.Config,
            core.CollisionWorld,
            core.CollisionChunks,
            core.Bodies,
            combat.Combat,
            core.Relocation,
            core.ConnectionBindings,
            core.Peers,
            core.Sender,
            core.PerformanceMetrics,
            core.FailureIsolation,
            core.Logger).AddTickPhase(core.Registries.TickPhases);
    }
}
