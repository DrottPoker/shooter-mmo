using System;
using System.Collections.Generic;
using System.Globalization;

namespace Mmorpg.WorldData.Worlds
{
    public static class WorldManifestFormat
    {
        // Version 2 removed radius service points; world actor capabilities grant item services.
        // Version 3 added the underground area, the places, and the transitions between them.
        // Version 4 added transition ends that are arrival only.
        public const int Version = 4;
        public const string FileName = "world.json";

        // How far from the origin a World may reach on x and z, and up or down on y, in meters:
        // the realtime snapshot record carries a position only this far.
        public const float MaximumHorizontalCoordinate = 65535f;
        public const float MaximumVerticalCoordinate = 511f;

        public const int MaximumPlaces = 1024;
        public const int MaximumTransitions = 1024;
    }

    // The distances that keep the places of a World out of each other's sight, as Buildings And
    // Underground in docs/GAME_DESIGN.md decides.
    public static class WorldPlaceRules
    {
        // From every surface place north to the border of the underground area, in meters:
        // further than the client's camera sees.
        public const float MinimumSurfaceDistance = 600f;

        // Between two underground places, in meters: further than the fog lets a player see and
        // than the worker's interest reaches.
        public const float MinimumUndergroundSpacing = 200f;

        // From an arrival point or the World spawn to the nearest transition volume, in meters,
        // so a character that arrives or starts stands outside every volume.
        public const float MinimumArrivalClearance = 1f;
    }

    public static class WorldPlaceKinds
    {
        public const string Surface = "surface";
        public const string Underground = "underground";
    }

    [Serializable]
    public sealed class WorldManifestDocument
    {
        public int formatVersion;
        public string worldId = string.Empty;
        public string displayName = string.Empty;
        public string clientSceneName = string.Empty;
        public float groundHeight;

        // The rectangle that holds every place of the World. Movement and routes are limited to
        // it; what keeps a character inside its place is the collision of the place.
        public WorldBoundsDocument bounds = new WorldBoundsDocument();

        // The z coordinate where the underground area begins. Surface places lie south of it
        // and underground places north of it.
        public float undergroundStartZ;
        public WorldPlaceDocument[] places = Array.Empty<WorldPlaceDocument>();
        public WorldTransitionDocument[] transitions = Array.Empty<WorldTransitionDocument>();
        public WorldSpawnDocument spawn = new WorldSpawnDocument();
    }

    [Serializable]
    public sealed class WorldBoundsDocument
    {
        public float minimumX;
        public float maximumX;
        public float minimumZ;
        public float maximumZ;
    }

    // A part of the World's map that a character can be in: the surface, or one cave, cellar, or
    // deeper level in the underground area.
    [Serializable]
    public sealed class WorldPlaceDocument
    {
        public string id = string.Empty;

        // One of WorldPlaceKinds.
        public string kind = string.Empty;
        public WorldBoundsDocument bounds = new WorldBoundsDocument();
    }

    // The only connection between places. A character whose position is inside the volume of one
    // end is moved to the arrival point of the other end. An end that is arrival only has no
    // volume, so the transition leads to it and never away from it.
    [Serializable]
    public sealed class WorldTransitionDocument
    {
        public string id = string.Empty;

        // Exactly WorldPlaces.TransitionEndCount ends.
        public WorldTransitionEndDocument[] ends = Array.Empty<WorldTransitionEndDocument>();
    }

    [Serializable]
    public sealed class WorldTransitionEndDocument
    {
        public string placeId = string.Empty;

        // True for an end that a character arrives at and cannot enter: it has no volume, which
        // is left out of the file and stays all zero here. WorldPlaces.CanBeEntered answers it.
        public bool arrivalOnly;
        public WorldVolumeDocument volume = new WorldVolumeDocument();
        public WorldArrivalDocument arrival = new WorldArrivalDocument();
    }

    // An axis-aligned box. It has a height so that a volume on one storey leaves the characters
    // on the storeys above and below it alone.
    [Serializable]
    public sealed class WorldVolumeDocument
    {
        public float minimumX;
        public float maximumX;
        public float minimumY;
        public float maximumY;
        public float minimumZ;
        public float maximumZ;
    }

    // Where a character stands and faces after it went through a transition to this end.
    [Serializable]
    public sealed class WorldArrivalDocument
    {
        public float x;
        public float y;
        public float z;
        public float yawDegrees;
    }

    [Serializable]
    public sealed class WorldSpawnDocument
    {
        public float x;
        public float y;
        public float z;
        public float yawDegrees;
    }

    // Answers where a point of a validated World lies. Every lookup is linear in the places or
    // the transitions.
    public static class WorldPlaces
    {
        public const int TransitionEndCount = 2;

        // The index of the place whose rectangle holds the point, or -1 when the point lies in
        // no place.
        public static int FindPlace(WorldManifestDocument document, float x, float z)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            return FindPlace(document.places, x, z);
        }

        // The index of the place whose rectangle holds the point, or -1 when the point lies in
        // no place.
        public static int FindPlace(WorldPlaceDocument[] places, float x, float z)
        {
            if (places == null)
            {
                throw new ArgumentNullException(nameof(places));
            }

            for (var index = 0; index < places.Length; index++)
            {
                if (Contains(places[index].bounds, x, z))
                {
                    return index;
                }
            }

            return -1;
        }

        // The transition end whose volume holds the point, among the ends that can be entered.
        // Volumes never overlap, so there is at most one.
        public static bool TryFindTransitionEnd(
            WorldManifestDocument document,
            float x,
            float y,
            float z,
            out int transitionIndex,
            out int endIndex)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            return TryFindTransitionEnd(document.transitions, x, y, z, out transitionIndex, out endIndex);
        }

        // The transition end whose volume holds the point, among the ends that can be entered.
        // Volumes never overlap, so there is at most one.
        public static bool TryFindTransitionEnd(
            WorldTransitionDocument[] transitions,
            float x,
            float y,
            float z,
            out int transitionIndex,
            out int endIndex)
        {
            if (transitions == null)
            {
                throw new ArgumentNullException(nameof(transitions));
            }

            for (var transition = 0; transition < transitions.Length; transition++)
            {
                var ends = transitions[transition].ends;
                for (var end = 0; end < ends.Length; end++)
                {
                    if (CanBeEntered(ends[end]) && Contains(ends[end].volume, x, y, z))
                    {
                        transitionIndex = transition;
                        endIndex = end;
                        return true;
                    }
                }
            }

            transitionIndex = -1;
            endIndex = -1;
            return false;
        }

        // Whether a character goes through the transition by standing in the end's volume. An
        // end that is arrival only has no volume and is never entered.
        public static bool CanBeEntered(WorldTransitionEndDocument end)
        {
            if (end == null)
            {
                throw new ArgumentNullException(nameof(end));
            }

            return !end.arrivalOnly;
        }

        // The end a character arrives at when it enters the given end.
        public static int OtherEnd(int endIndex)
        {
            return TransitionEndCount - 1 - endIndex;
        }

        public static bool Contains(WorldBoundsDocument bounds, float x, float z)
        {
            return x >= bounds.minimumX
                && x <= bounds.maximumX
                && z >= bounds.minimumZ
                && z <= bounds.maximumZ;
        }

        public static bool Contains(WorldVolumeDocument volume, float x, float y, float z)
        {
            return x >= volume.minimumX
                && x <= volume.maximumX
                && y >= volume.minimumY
                && y <= volume.maximumY
                && z >= volume.minimumZ
                && z <= volume.maximumZ;
        }
    }

    public sealed class WorldManifestValidationException : Exception
    {
        public WorldManifestValidationException(string message)
            : base(message)
        {
        }
    }

    public static class WorldManifestValidator
    {
        public static void Validate(WorldManifestDocument document)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (document.formatVersion != WorldManifestFormat.Version)
            {
                throw new WorldManifestValidationException(
                    "World manifest format version is unsupported.");
            }

            ValidateIdentifier(document.worldId, "WorldId");
            ValidateDisplayName(document.displayName, "DisplayName");
            ValidateDisplayName(document.clientSceneName, "ClientSceneName");
            ValidateFinite(document.groundHeight, "GroundHeight");
            ValidateBounds(document.bounds, "Bounds");
            if (Math.Abs(document.bounds.minimumX) > WorldManifestFormat.MaximumHorizontalCoordinate
                || Math.Abs(document.bounds.maximumX) > WorldManifestFormat.MaximumHorizontalCoordinate
                || Math.Abs(document.bounds.minimumZ) > WorldManifestFormat.MaximumHorizontalCoordinate
                || Math.Abs(document.bounds.maximumZ) > WorldManifestFormat.MaximumHorizontalCoordinate)
            {
                throw new WorldManifestValidationException(
                    "World bounds must stay within "
                    + Meters(WorldManifestFormat.MaximumHorizontalCoordinate)
                    + " of the origin on x and z, which the realtime snapshot record carries.");
            }

            ValidateHeight(document.groundHeight, "GroundHeight");
            ValidatePlaces(document);
            if (document.spawn == null)
            {
                throw new WorldManifestValidationException("Spawn is required.");
            }

            ValidatePosition(
                document.spawn.x,
                document.spawn.y,
                document.spawn.z,
                "Spawn");
            ValidateFinite(document.spawn.yawDegrees, "Spawn.YawDegrees");
            ValidateHeight(document.spawn.y, "Spawn.Y");
            var spawnPlace = WorldPlaces.FindPlace(document, document.spawn.x, document.spawn.z);
            if (spawnPlace < 0
                || !string.Equals(
                    document.places[spawnPlace].kind,
                    WorldPlaceKinds.Surface,
                    StringComparison.Ordinal))
            {
                throw new WorldManifestValidationException("Spawn must be inside a surface place.");
            }

            ValidateTransitions(document, spawnPlace);
            foreach (var transition in document.transitions)
            {
                foreach (var end in transition.ends)
                {
                    // A character that starts or respawns must not go through a transition.
                    if (WorldPlaces.CanBeEntered(end)
                        && Distance(end.volume, document.spawn.x, document.spawn.y, document.spawn.z)
                            < WorldPlaceRules.MinimumArrivalClearance)
                    {
                        throw new WorldManifestValidationException(
                            "Spawn must lie at least "
                            + Meters(WorldPlaceRules.MinimumArrivalClearance)
                            + " outside the volume of transition '" + transition.id + "'.");
                    }
                }
            }
        }

        private static void ValidatePlaces(WorldManifestDocument document)
        {
            ValidateFinite(document.undergroundStartZ, "UndergroundStartZ");
            var places = document.places;
            if (places == null || places.Length == 0)
            {
                throw new WorldManifestValidationException("At least one place is required.");
            }

            if (places.Length > WorldManifestFormat.MaximumPlaces)
            {
                throw new WorldManifestValidationException(
                    "A World has at most "
                    + WorldManifestFormat.MaximumPlaces.ToString(CultureInfo.InvariantCulture)
                    + " places.");
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            var hasSurface = false;
            for (var index = 0; index < places.Length; index++)
            {
                var place = places[index];
                var name = "Places[" + index.ToString(CultureInfo.InvariantCulture) + "]";
                if (place == null)
                {
                    throw new WorldManifestValidationException(name + " is required.");
                }

                ValidateIdentifier(place.id, name + ".Id");
                if (!ids.Add(place.id))
                {
                    throw new WorldManifestValidationException(
                        "Place id '" + place.id + "' is used more than once.");
                }

                ValidateBounds(place.bounds, name + ".Bounds");
                if (place.bounds.minimumX < document.bounds.minimumX
                    || place.bounds.maximumX > document.bounds.maximumX
                    || place.bounds.minimumZ < document.bounds.minimumZ
                    || place.bounds.maximumZ > document.bounds.maximumZ)
                {
                    throw new WorldManifestValidationException(
                        "Place '" + place.id + "' must be inside the World bounds.");
                }

                if (string.Equals(place.kind, WorldPlaceKinds.Surface, StringComparison.Ordinal))
                {
                    hasSurface = true;
                    if (place.bounds.maximumZ + WorldPlaceRules.MinimumSurfaceDistance
                        > document.undergroundStartZ)
                    {
                        throw new WorldManifestValidationException(
                            "Surface place '" + place.id + "' must end at least "
                            + Meters(WorldPlaceRules.MinimumSurfaceDistance)
                            + " south of UndergroundStartZ.");
                    }
                }
                else if (string.Equals(place.kind, WorldPlaceKinds.Underground, StringComparison.Ordinal))
                {
                    if (place.bounds.minimumZ < document.undergroundStartZ)
                    {
                        throw new WorldManifestValidationException(
                            "Underground place '" + place.id
                            + "' must lie north of UndergroundStartZ.");
                    }
                }
                else
                {
                    throw new WorldManifestValidationException(
                        name + ".Kind must be '" + WorldPlaceKinds.Surface + "' or '"
                        + WorldPlaceKinds.Underground + "'.");
                }
            }

            if (!hasSurface)
            {
                throw new WorldManifestValidationException("At least one surface place is required.");
            }

            for (var first = 0; first < places.Length; first++)
            {
                for (var second = first + 1; second < places.Length; second++)
                {
                    var distance = Distance(places[first].bounds, places[second].bounds);
                    if (distance <= 0f)
                    {
                        throw new WorldManifestValidationException(
                            "Places '" + places[first].id + "' and '" + places[second].id
                            + "' overlap or touch.");
                    }

                    if (distance < WorldPlaceRules.MinimumUndergroundSpacing
                        && string.Equals(places[first].kind, WorldPlaceKinds.Underground, StringComparison.Ordinal)
                        && string.Equals(places[second].kind, WorldPlaceKinds.Underground, StringComparison.Ordinal))
                    {
                        throw new WorldManifestValidationException(
                            "Underground places '" + places[first].id + "' and '" + places[second].id
                            + "' must lie at least "
                            + Meters(WorldPlaceRules.MinimumUndergroundSpacing)
                            + " apart.");
                    }
                }
            }
        }

        private static void ValidateTransitions(WorldManifestDocument document, int spawnPlace)
        {
            var transitions = document.transitions;
            if (transitions == null)
            {
                throw new WorldManifestValidationException("Transitions are required; the list may be empty.");
            }

            if (transitions.Length > WorldManifestFormat.MaximumTransitions)
            {
                throw new WorldManifestValidationException(
                    "A World has at most "
                    + WorldManifestFormat.MaximumTransitions.ToString(CultureInfo.InvariantCulture)
                    + " transitions.");
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < transitions.Length; index++)
            {
                var transition = transitions[index];
                var name = "Transitions[" + index.ToString(CultureInfo.InvariantCulture) + "]";
                if (transition == null)
                {
                    throw new WorldManifestValidationException(name + " is required.");
                }

                ValidateIdentifier(transition.id, name + ".Id");
                if (!ids.Add(transition.id))
                {
                    throw new WorldManifestValidationException(
                        "Transition id '" + transition.id + "' is used more than once.");
                }

                if (transition.ends == null || transition.ends.Length != WorldPlaces.TransitionEndCount)
                {
                    throw new WorldManifestValidationException(
                        "Transition '" + transition.id + "' must have exactly "
                        + WorldPlaces.TransitionEndCount.ToString(CultureInfo.InvariantCulture)
                        + " ends.");
                }

                var entered = 0;
                for (var end = 0; end < transition.ends.Length; end++)
                {
                    ValidateTransitionEnd(document, transition, end);
                    if (WorldPlaces.CanBeEntered(transition.ends[end]))
                    {
                        entered++;
                    }
                }

                if (entered == 0)
                {
                    throw new WorldManifestValidationException(
                        "Transition '" + transition.id + "' needs an end that can be entered: "
                        + "at most one of its ends is arrival only.");
                }
            }

            for (var first = 0; first < transitions.Length; first++)
            {
                for (var firstEnd = 0; firstEnd < WorldPlaces.TransitionEndCount; firstEnd++)
                {
                    if (WorldPlaces.CanBeEntered(transitions[first].ends[firstEnd]))
                    {
                        ValidateAgainstOtherVolumes(document, first, firstEnd);
                    }
                }
            }

            ValidatePlacesCanBeLeft(document, spawnPlace);
        }

        // Nobody is trapped: from every place that has a transition end, a chain of transitions,
        // each entered at an end that can be entered, leads to the place that holds the spawn.
        private static void ValidatePlacesCanBeLeft(WorldManifestDocument document, int spawnPlace)
        {
            var places = document.places;
            var indexOf = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var index = 0; index < places.Length; index++)
            {
                indexOf[places[index].id] = index;
            }

            // A place leads back when it holds the spawn, or when one of its ends that can be
            // entered arrives in a place that leads back. Repeat until nothing changes.
            var leadsBack = new bool[places.Length];
            var hasEnd = new bool[places.Length];
            leadsBack[spawnPlace] = true;

            var changed = true;
            while (changed)
            {
                changed = false;
                foreach (var transition in document.transitions)
                {
                    for (var end = 0; end < WorldPlaces.TransitionEndCount; end++)
                    {
                        var from = indexOf[transition.ends[end].placeId];
                        var to = indexOf[transition.ends[WorldPlaces.OtherEnd(end)].placeId];
                        hasEnd[from] = true;
                        if (WorldPlaces.CanBeEntered(transition.ends[end]) && leadsBack[to] && !leadsBack[from])
                        {
                            leadsBack[from] = true;
                            changed = true;
                        }
                    }
                }
            }

            for (var index = 0; index < places.Length; index++)
            {
                if (hasEnd[index] && !leadsBack[index])
                {
                    throw new WorldManifestValidationException(
                        "Place '" + places[index].id + "' cannot be left: no chain of transition ends "
                        + "that can be entered leads from it to place '" + places[spawnPlace].id
                        + "', which holds the spawn.");
                }
            }
        }

        private static void ValidateTransitionEnd(
            WorldManifestDocument document,
            WorldTransitionDocument transition,
            int endIndex)
        {
            var end = transition.ends[endIndex];
            var name = "Transition '" + transition.id + "' end "
                + endIndex.ToString(CultureInfo.InvariantCulture);
            if (end == null || end.volume == null || end.arrival == null)
            {
                throw new WorldManifestValidationException(
                    name + " needs a place, a volume, and an arrival.");
            }

            WorldPlaceDocument place = null;
            foreach (var candidate in document.places)
            {
                if (string.Equals(candidate.id, end.placeId, StringComparison.Ordinal))
                {
                    place = candidate;
                    break;
                }
            }

            if (place == null)
            {
                throw new WorldManifestValidationException(name + " names a place that does not exist.");
            }

            var arrival = end.arrival;
            ValidatePosition(arrival.x, arrival.y, arrival.z, name + ".Arrival");
            ValidateFinite(arrival.yawDegrees, name + ".Arrival.YawDegrees");
            ValidateHeight(arrival.y, name + ".Arrival.Y");
            if (!WorldPlaces.Contains(place.bounds, arrival.x, arrival.z))
            {
                throw new WorldManifestValidationException(
                    name + " arrival must be inside place '" + place.id + "'.");
            }

            var volume = end.volume;
            if (!WorldPlaces.CanBeEntered(end))
            {
                if (volume.minimumX != 0f || volume.maximumX != 0f
                    || volume.minimumY != 0f || volume.maximumY != 0f
                    || volume.minimumZ != 0f || volume.maximumZ != 0f)
                {
                    throw new WorldManifestValidationException(
                        name + " is arrival only, so it must not have a volume.");
                }

                return;
            }

            ValidateFinite(volume.minimumX, name + ".Volume.MinimumX");
            ValidateFinite(volume.maximumX, name + ".Volume.MaximumX");
            ValidateFinite(volume.minimumY, name + ".Volume.MinimumY");
            ValidateFinite(volume.maximumY, name + ".Volume.MaximumY");
            ValidateFinite(volume.minimumZ, name + ".Volume.MinimumZ");
            ValidateFinite(volume.maximumZ, name + ".Volume.MaximumZ");
            if (volume.minimumX >= volume.maximumX
                || volume.minimumY >= volume.maximumY
                || volume.minimumZ >= volume.maximumZ)
            {
                throw new WorldManifestValidationException(
                    name + " volume minimums must be lower than maximums.");
            }

            ValidateHeight(volume.minimumY, name + ".Volume.MinimumY");
            ValidateHeight(volume.maximumY, name + ".Volume.MaximumY");
            if (volume.minimumX < place.bounds.minimumX
                || volume.maximumX > place.bounds.maximumX
                || volume.minimumZ < place.bounds.minimumZ
                || volume.maximumZ > place.bounds.maximumZ)
            {
                throw new WorldManifestValidationException(
                    name + " volume must be inside place '" + place.id + "'.");
            }
        }

        // Checks the volume of one end that can be entered against every later volume, and every
        // arrival against it.
        private static void ValidateAgainstOtherVolumes(
            WorldManifestDocument document,
            int transitionIndex,
            int endIndex)
        {
            var transitions = document.transitions;
            var volume = transitions[transitionIndex].ends[endIndex].volume;
            for (var other = 0; other < transitions.Length; other++)
            {
                for (var otherEnd = 0; otherEnd < WorldPlaces.TransitionEndCount; otherEnd++)
                {
                    var otherVolume = transitions[other].ends[otherEnd].volume;
                    var isLater = other > transitionIndex
                        || other == transitionIndex && otherEnd > endIndex;
                    if (isLater
                        && WorldPlaces.CanBeEntered(transitions[other].ends[otherEnd])
                        && Overlap(volume, otherVolume))
                    {
                        throw new WorldManifestValidationException(
                            "The volumes of transitions '" + transitions[transitionIndex].id
                            + "' and '" + transitions[other].id + "' overlap.");
                    }

                    var arrival = transitions[other].ends[otherEnd].arrival;
                    if (Distance(volume, arrival.x, arrival.y, arrival.z)
                        < WorldPlaceRules.MinimumArrivalClearance)
                    {
                        throw new WorldManifestValidationException(
                            "The arrival of transition '" + transitions[other].id + "' end "
                            + otherEnd.ToString(CultureInfo.InvariantCulture)
                            + " must lie at least "
                            + Meters(WorldPlaceRules.MinimumArrivalClearance)
                            + " outside the volume of transition '"
                            + transitions[transitionIndex].id + "'.");
                    }
                }
            }
        }

        private static void ValidateBounds(WorldBoundsDocument bounds, string name)
        {
            if (bounds == null)
            {
                throw new WorldManifestValidationException(name + " are required.");
            }

            ValidateFinite(bounds.minimumX, name + ".MinimumX");
            ValidateFinite(bounds.maximumX, name + ".MaximumX");
            ValidateFinite(bounds.minimumZ, name + ".MinimumZ");
            ValidateFinite(bounds.maximumZ, name + ".MaximumZ");
            if (bounds.minimumX >= bounds.maximumX || bounds.minimumZ >= bounds.maximumZ)
            {
                throw new WorldManifestValidationException(
                    name + " minimums must be lower than maximums.");
            }
        }

        private static void ValidateHeight(float value, string name)
        {
            if (Math.Abs(value) > WorldManifestFormat.MaximumVerticalCoordinate)
            {
                throw new WorldManifestValidationException(
                    name + " must stay within "
                    + Meters(WorldManifestFormat.MaximumVerticalCoordinate)
                    + " of 0, which the realtime snapshot record carries.");
            }
        }

        // The distance between two rectangles, 0 when they overlap or touch.
        private static float Distance(WorldBoundsDocument first, WorldBoundsDocument second)
        {
            var x = Gap(first.minimumX, first.maximumX, second.minimumX, second.maximumX);
            var z = Gap(first.minimumZ, first.maximumZ, second.minimumZ, second.maximumZ);
            return (float)Math.Sqrt(x * x + z * z);
        }

        // The distance from a point to a box, 0 when the point is inside or on it.
        private static float Distance(WorldVolumeDocument volume, float x, float y, float z)
        {
            var gapX = Gap(volume.minimumX, volume.maximumX, x, x);
            var gapY = Gap(volume.minimumY, volume.maximumY, y, y);
            var gapZ = Gap(volume.minimumZ, volume.maximumZ, z, z);
            return (float)Math.Sqrt(gapX * gapX + gapY * gapY + gapZ * gapZ);
        }

        private static bool Overlap(WorldVolumeDocument first, WorldVolumeDocument second)
        {
            return Gap(first.minimumX, first.maximumX, second.minimumX, second.maximumX) <= 0d
                && Gap(first.minimumY, first.maximumY, second.minimumY, second.maximumY) <= 0d
                && Gap(first.minimumZ, first.maximumZ, second.minimumZ, second.maximumZ) <= 0d;
        }

        // The gap between two intervals on one axis, 0 when they overlap or touch.
        private static double Gap(float firstMinimum, float firstMaximum, float secondMinimum, float secondMaximum)
        {
            return Math.Max(
                0d,
                Math.Max((double)firstMinimum - secondMaximum, (double)secondMinimum - firstMaximum));
        }

        private static string Meters(float value)
        {
            return value.ToString(CultureInfo.InvariantCulture) + " m";
        }

        private static void ValidatePosition(float x, float y, float z, string name)
        {
            ValidateFinite(x, name + ".X");
            ValidateFinite(y, name + ".Y");
            ValidateFinite(z, name + ".Z");
        }

        private static void ValidateIdentifier(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value)
                || value.Length > 128)
            {
                throw new WorldManifestValidationException(
                    name + " must be a valid identifier.");
            }

            foreach (var character in value)
            {
                if (!IsAsciiLetterOrDigit(character)
                    && character != '-'
                    && character != '_')
                {
                    throw new WorldManifestValidationException(
                        name + " must be a valid identifier.");
                }
            }
        }

        private static void ValidateDisplayName(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 128)
            {
                throw new WorldManifestValidationException(
                    name + " is required and must not exceed 128 characters.");
            }
        }

        private static void ValidateFinite(float value, string name)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                throw new WorldManifestValidationException(name + " must be finite.");
            }
        }

        private static bool IsAsciiLetterOrDigit(char value)
        {
            return value >= 'a' && value <= 'z'
                || value >= 'A' && value <= 'Z'
                || value >= '0' && value <= '9';
        }
    }
}
