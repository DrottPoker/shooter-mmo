using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.SimulationWorker.Config;

// Where a character may be in the configured World: its places and the transitions between
// them, copied from the validated manifest into flat value arrays, so the lookups that run for
// every player on every tick scan structs and never allocate. The lookups answer as the shared
// WorldPlaces lookups do, edges included; each is linear in the places or the transition ends.
// A config built without a manifest, as most tests build one, has no places, which puts every
// position in one place, and no transition. Immutable.
public sealed class WorldPlaceLayout
{
    private readonly WorldManifestDocument? manifest;
    private readonly PlaceRectangle[] places;
    private readonly TransitionVolume[] volumes;
    private readonly string[] transitionIds;
    private readonly WorldPlaceArrival[] arrivals;

    private WorldPlaceLayout(WorldManifestDocument? manifest)
    {
        this.manifest = manifest;
        if (manifest is null)
        {
            places = [];
            volumes = [];
            transitionIds = [];
            arrivals = [];
            return;
        }

        places = [.. manifest.places.Select(place => new PlaceRectangle(
            place.bounds.minimumX,
            place.bounds.maximumX,
            place.bounds.minimumZ,
            place.bounds.maximumZ))];
        HasUndergroundPlace = manifest.places.Any(place =>
            string.Equals(place.kind, WorldPlaceKinds.Underground, StringComparison.Ordinal));
        transitionIds = [.. manifest.transitions.Select(transition => transition.id)];
        // One volume per end, at index transition * 2 + end, so the index gives back the end. An
        // end that cannot be entered gets the empty volume, which holds no point.
        var ends = manifest.transitions.SelectMany(transition => transition.ends).ToArray();
        volumes = [.. ends.Select(end => WorldPlaces.CanBeEntered(end)
            ? new TransitionVolume(
                end.volume.minimumX,
                end.volume.maximumX,
                end.volume.minimumY,
                end.volume.maximumY,
                end.volume.minimumZ,
                end.volume.maximumZ)
            : TransitionVolume.Empty)];
        arrivals = [.. ends.Select(end => new WorldPlaceArrival(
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
        if (manifest is null)
        {
            return 0;
        }

        for (var index = 0; index < places.Length; index++)
        {
            if (places[index].Contains(x, z))
            {
                return index;
            }
        }

        return -1;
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

        return placeIndex >= 0 && placeIndex < places.Length && places[placeIndex].Contains(x, z);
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
        for (var index = 0; index < volumes.Length; index++)
        {
            if (volumes[index].Contains(x, y, z))
            {
                transitionIndex = index / WorldPlaces.TransitionEndCount;
                endIndex = index % WorldPlaces.TransitionEndCount;
                return true;
            }
        }

        transitionIndex = -1;
        endIndex = -1;
        return false;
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

    private readonly record struct PlaceRectangle(float MinimumX, float MaximumX, float MinimumZ, float MaximumZ)
    {
        public bool Contains(float x, float z)
        {
            return x >= MinimumX && x <= MaximumX && z >= MinimumZ && z <= MaximumZ;
        }
    }

    private readonly record struct TransitionVolume(
        float MinimumX,
        float MaximumX,
        float MinimumY,
        float MaximumY,
        float MinimumZ,
        float MaximumZ)
    {
        // The volume of an end that is arrival only: every minimum is positive infinity and every
        // maximum negative infinity, so no point, infinite or NaN, lies between them.
        public static TransitionVolume Empty { get; } = new(
            float.PositiveInfinity,
            float.NegativeInfinity,
            float.PositiveInfinity,
            float.NegativeInfinity,
            float.PositiveInfinity,
            float.NegativeInfinity);

        public bool Contains(float x, float y, float z)
        {
            return x >= MinimumX
                && x <= MaximumX
                && y >= MinimumY
                && y <= MaximumY
                && z >= MinimumZ
                && z <= MaximumZ;
        }
    }
}

public readonly record struct WorldPlaceArrival(float X, float Y, float Z, float YawDegrees);
