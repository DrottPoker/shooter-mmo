using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.SimulationWorker.Config;

// Immutable snapshot of the validated manifest. Without a manifest all positions
// belong to a single place and there are no transitions.
public sealed class WorldPlaceLayout
{
    private readonly WorldManifestDocument? manifest;
    private readonly WorldBoxIndex places;
    private readonly WorldBoxIndex volumes;
    private readonly string[] transitionIds;
    private readonly WorldPlaceArrival[] arrivals;

    private WorldPlaceLayout(WorldManifestDocument? manifest)
    {
        this.manifest = manifest;
        if (manifest is null)
        {
            places = WorldBoxIndex.Places([]);
            volumes = WorldBoxIndex.Transitions([]);
            transitionIds = [];
            arrivals = [];
            return;
        }

        places = WorldBoxIndex.Places(manifest.places);
        HasUndergroundPlace = manifest.places.Any(place =>
            string.Equals(place.kind, WorldPlaceKinds.Underground, StringComparison.Ordinal));
        transitionIds = [.. manifest.transitions.Select(transition => transition.id)];
        volumes = WorldBoxIndex.Transitions(manifest.transitions);
        arrivals = [.. manifest.transitions.SelectMany(transition => transition.ends).Select(end => new WorldPlaceArrival(
            end.arrival.x,
            end.arrival.y,
            end.arrival.z,
            end.arrival.yawDegrees))];
    }

    public static WorldPlaceLayout Unrestricted { get; } = new(null);

    public int TransitionCount => transitionIds.Length;

    // Whether a place of the World lies in the underground area.
    public bool HasUndergroundPlace { get; }

    // The manifest must hold a valid World. The layout keeps a copy of its id, places, and
    // transitions, so a later change to the manifest object changes nothing here.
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
                bounds = new WorldBoundsDocument
                {
                    minimumX = place.bounds.minimumX,
                    maximumX = place.bounds.maximumX,
                    minimumZ = place.bounds.minimumZ,
                    maximumZ = place.bounds.maximumZ
                }
            })],
            transitions = [.. manifest.transitions.Select(transition => new WorldTransitionDocument
            {
                id = transition.id,
                ends = [.. transition.ends.Select(end => new WorldTransitionEndDocument
                {
                    placeId = end.placeId,
                    arrivalOnly = end.arrivalOnly,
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

    // The index of the place that holds the point, -1 when it lies in no place, and 0 for every
    // point of a layout without places.
    public int PlaceOf(float x, float z)
    {
        return manifest is null ? 0 : places.Find(x, 0f, z);
    }

    // Whether the point lies in a place of the World, edges included.
    public bool IsInPlace(float x, float z)
    {
        return PlaceOf(x, z) >= 0;
    }

    // Whether the point lies in the place of that index; a place index below 0 holds no point.
    public bool IsInPlace(int placeIndex, float x, float z)
    {
        if (manifest is null)
        {
            return placeIndex >= 0;
        }

        return placeIndex >= 0 && placeIndex < manifest.places.Length
            && WorldPlaces.Contains(manifest.places[placeIndex].bounds, x, z);
    }

    // Whether both points lie in one place; always true without places.
    public bool AreInSamePlace(float firstX, float firstZ, float secondX, float secondZ)
    {
        return IsInPlace(PlaceOf(firstX, firstZ), secondX, secondZ);
    }

    // Throws WorldActorValidationException when a placed actor of the World stands or patrols
    // outside its place, as WorldActorPlaces checks. A layout without places accepts every actor.
    public void ValidateActors(WorldActorSpawnRuntimeDocument spawns)
    {
        ArgumentNullException.ThrowIfNull(spawns);
        if (manifest is not null)
        {
            WorldActorPlaces.Validate(spawns, manifest);
        }
    }

    // The transition end whose volume holds the point, among the ends that can be entered; volumes
    // never overlap.
    public bool TryFindTransitionEnd(float x, float y, float z, out int transitionIndex, out int endIndex)
    {
        return volumes.TryFindTransitionEnd(x, y, z, out transitionIndex, out endIndex);
    }

    // Source end indices for collision prefetch, packed as transition * 2 + end.
    internal void CollectNearEnds(float x, float z, float distance, List<int> results)
    {
        volumes.CollectNear(x, z, distance, results);
    }

    public string TransitionId(int transitionIndex)
    {
        RequireTransition(transitionIndex);
        return transitionIds[transitionIndex];
    }

    // Where a character stands and faces after it arrived at the end.
    public WorldPlaceArrival Arrival(int transitionIndex, int endIndex)
    {
        RequireTransition(transitionIndex);
        ArgumentOutOfRangeException.ThrowIfNegative(endIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(endIndex, WorldPlaces.TransitionEndCount);
        return arrivals[(transitionIndex * WorldPlaces.TransitionEndCount) + endIndex];
    }

    private void RequireTransition(int transitionIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(transitionIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(transitionIndex, TransitionCount);
    }
}

public readonly record struct WorldPlaceArrival(float X, float Y, float Z, float YawDegrees);
