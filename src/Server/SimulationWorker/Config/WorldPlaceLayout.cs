using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.SimulationWorker.Config;

// Where a character may be in the configured World: its id, its places, and the transitions
// between them, copied from the validated manifest. A config built without a manifest, as most tests build one,
// has no places, which puts every position in a place, and no transition. Immutable; every lookup
// scans the arrays copied once, through the shared WorldPlaces lookups, without allocating.
public sealed class WorldPlaceLayout
{
    private readonly WorldManifestDocument? places;

    private WorldPlaceLayout(WorldManifestDocument? places)
    {
        this.places = places;
    }

    public static WorldPlaceLayout Unrestricted { get; } = new(null);

    public int TransitionCount => places?.transitions.Length ?? 0;

    // The manifest must hold a valid World; only its places and transitions are kept.
    public static WorldPlaceLayout FromManifest(WorldManifestDocument manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        WorldManifestValidator.Validate(manifest);
        return new WorldPlaceLayout(new WorldManifestDocument
        {
            worldId = manifest.worldId,
            places = [.. manifest.places.Select(place => new WorldPlaceDocument
            {
                id = place.id,
                kind = place.kind,
                bounds = Copy(place.bounds)
            })],
            transitions = [.. manifest.transitions.Select(transition => new WorldTransitionDocument
            {
                id = transition.id,
                ends = [.. transition.ends.Select(end => new WorldTransitionEndDocument
                {
                    placeId = end.placeId,
                    volume = new WorldVolumeDocument
                    {
                        minimumX = end.volume.minimumX,
                        maximumX = end.volume.maximumX,
                        minimumY = end.volume.minimumY,
                        maximumY = end.volume.maximumY,
                        minimumZ = end.volume.minimumZ,
                        maximumZ = end.volume.maximumZ
                    },
                    arrival = new WorldArrivalDocument
                    {
                        x = end.arrival.x,
                        y = end.arrival.y,
                        z = end.arrival.z,
                        yawDegrees = end.arrival.yawDegrees
                    }
                })]
            })]
        });
    }

    // Whether the point lies in a place of the World, edges included.
    public bool IsInPlace(float x, float z)
    {
        return places is null || WorldPlaces.FindPlace(places, x, z) >= 0;
    }

    // Throws WorldActorValidationException when a placed actor of the World stands or patrols
    // outside its place, as WorldActorPlaces checks. A layout without places accepts every actor.
    public void ValidateActors(WorldActorSpawnRuntimeDocument spawns)
    {
        ArgumentNullException.ThrowIfNull(spawns);
        if (places is not null)
        {
            WorldActorPlaces.Validate(spawns, places);
        }
    }

    // The transition end whose volume holds the point; volumes never overlap.
    public bool TryFindTransitionEnd(float x, float y, float z, out int transitionIndex, out int endIndex)
    {
        if (places is null)
        {
            transitionIndex = -1;
            endIndex = -1;
            return false;
        }

        return WorldPlaces.TryFindTransitionEnd(places, x, y, z, out transitionIndex, out endIndex);
    }

    public string TransitionId(int transitionIndex)
    {
        return Transition(transitionIndex).id;
    }

    // Where a character stands and faces after it arrived at the end.
    public WorldPlaceArrival Arrival(int transitionIndex, int endIndex)
    {
        var arrival = Transition(transitionIndex).ends[endIndex].arrival;
        return new WorldPlaceArrival(arrival.x, arrival.y, arrival.z, arrival.yawDegrees);
    }

    private WorldTransitionDocument Transition(int transitionIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(transitionIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(transitionIndex, TransitionCount);
        return places!.transitions[transitionIndex];
    }

    private static WorldBoundsDocument Copy(WorldBoundsDocument bounds)
    {
        return new WorldBoundsDocument
        {
            minimumX = bounds.minimumX,
            maximumX = bounds.maximumX,
            minimumZ = bounds.minimumZ,
            maximumZ = bounds.maximumZ
        };
    }
}

public readonly record struct WorldPlaceArrival(float X, float Y, float Z, float YawDegrees);
