using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.Entities;

namespace Mmorpg.SimulationWorker.Realtime;

// The one step that puts a player somewhere else without walking: a transition, a respawn, and
// an admin teleport all go through it. A move inside one place shows the player at its new
// position to everyone who sees it, with a despawn and a spawn. A move into another place, and
// every move through a transition, leaves the place: the player-changed-place hooks run, so the
// player leaves the fights of its old place, and every viewer but the owner loses it with one
// despawn while its interest entry moves to the new position; the viewers there get it through
// the next interest refresh. Loop-confined.
internal sealed class PlayerRelocation(
    WorldPlaceLayout places,
    EntityPresenceReplicator presence,
    RealtimeLifecycleHooks hooks)
{
    // Moves the player to the state and tells its viewers, with the reason of their despawn.
    // A move through a transition leaves the place even when both ends lie in one place.
    public void Move(PlayerSimulationEntity entity, PlayerMovementState state, string reason, bool throughTransition)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var from = entity.Movement.State.Position;
        entity.Movement.Teleport(state);
        entity.WaitingForTransitionGround = false;
        var to = state.Position;
        if (!throughTransition && places.AreInSamePlace(from.X, from.Z, to.X, to.Z))
        {
            presence.RespawnEntityForViewers(entity, reason);
            return;
        }

        hooks.RaisePlayerChangedPlace(entity);
        presence.DespawnForViewers(entity, reason);
    }
}
