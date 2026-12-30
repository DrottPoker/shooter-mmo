using System;
using System.Collections.Generic;
using Mmorpg.WorldData.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Worlds
{
    public enum UndergroundAtmosphere
    {
        Default = 0,
        Mineral = 1
    }

    // The places and transitions of the World manifest in the World scene, which the world builder
    // writes on every rebuild, and the look of every transition end's opening. The copy carries
    // which ends are arrival only. The client asks it which place a point lies in and which
    // transition end that can be entered holds a point, with the lookups of the worker. It has no collider: a transition happens because the worker finds the character in
    // the volume of an end, never through Unity physics. A scene without it counts as one surface.
    [DisallowMultipleComponent]
    public sealed class WorldPlacesAuthoring : MonoBehaviour
    {
        [SerializeField] private WorldPlaceDocument[] places = Array.Empty<WorldPlaceDocument>();
        [SerializeField] private UndergroundAtmosphere[] atmospheres = Array.Empty<UndergroundAtmosphere>();
        [SerializeField] private string[] roomAddresses = Array.Empty<string>();
        [SerializeField] private WorldTransitionDocument[] transitions = Array.Empty<WorldTransitionDocument>();

        // The look of the opening of every end, at OpeningIndex(transition, end).
        [SerializeField] private TransitionOpeningKind[] openings = Array.Empty<TransitionOpeningKind>();

        // The click area of the opening of every end, at OpeningIndex(transition, end): a world
        // space box around everything the player sees as the opening. It is presentation only;
        // the worker knows the end's volume and never this box.
        [SerializeField] private Bounds[] openingAreas = Array.Empty<Bounds>();

        private WorldBoxIndex placeIndex;
        private WorldBoxIndex transitionIndex;
        private WorldBoxIndex openingIndex;
        private RoomOpening[] roomOpenings;

        public int PlaceCount
        {
            get { return places.Length; }
        }

        public int TransitionCount
        {
            get { return transitions.Length; }
        }

        // The world builder and tests write the component.
        public void Configure(
            WorldPlaceDocument[] worldPlaces,
            WorldTransitionDocument[] worldTransitions,
            TransitionOpeningKind[] openingKinds,
            Bounds[] openingClickAreas,
            UndergroundAtmosphere[] placeAtmospheres = null,
            string[] undergroundRooms = null)
        {
            places = worldPlaces ?? throw new ArgumentNullException(nameof(worldPlaces));
            transitions = worldTransitions ?? throw new ArgumentNullException(nameof(worldTransitions));
            openings = openingKinds ?? throw new ArgumentNullException(nameof(openingKinds));
            openingAreas = openingClickAreas ?? throw new ArgumentNullException(nameof(openingClickAreas));
            atmospheres = placeAtmospheres ?? Array.Empty<UndergroundAtmosphere>();
            roomAddresses = undergroundRooms ?? Array.Empty<string>();
            InvalidateIndices();
        }

        private void OnValidate()
        {
            InvalidateIndices();
        }

        private void InvalidateIndices()
        {
            placeIndex = null;
            transitionIndex = null;
            openingIndex = null;
            roomOpenings = null;
        }

        public UndergroundAtmosphere Atmosphere(int place)
        {
            return place >= 0 && place < atmospheres.Length ? atmospheres[place] : UndergroundAtmosphere.Default;
        }

        // Plain addresses keep the room bundles out of the parent scene's dependencies.
        public string RoomAddress(int place)
        {
            return place >= 0 && place < roomAddresses.Length ? roomAddresses[place] : null;
        }

        // The address of the room behind the nearest opening that the place leads through, or null
        // when none lies within the distance. The room that is held already counts as nearer by
        // the margin, so a character between two openings does not switch back and forth.
        public string RoomBehindOpening(int place, Vector3 point, float distance, string held, float margin)
        {
            roomOpenings ??= RoomOpenings();
            string nearest = null;
            foreach (var opening in roomOpenings)
            {
                if (opening.Place != place)
                {
                    continue;
                }

                var away = Mathf.Sqrt(opening.Volume.SqrDistance(point))
                    - (string.Equals(opening.Address, held, StringComparison.Ordinal) ? margin : 0f);
                if (away <= distance)
                {
                    distance = away;
                    nearest = opening.Address;
                }
            }

            return nearest;
        }

        private RoomOpening[] RoomOpenings()
        {
            var indices = new Dictionary<string, int>(places.Length, StringComparer.Ordinal);
            for (var index = 0; index < places.Length; index++)
            {
                indices[places[index].id] = index;
            }

            var found = new List<RoomOpening>();
            foreach (var transition in transitions)
            {
                for (var end = 0; end < transition.ends.Length; end++)
                {
                    var entered = transition.ends[end];
                    var address = RoomAddress(indices[transition.ends[WorldPlaces.OtherEnd(end)].placeId]);
                    if (WorldPlaces.CanBeEntered(entered) && !string.IsNullOrEmpty(address))
                    {
                        var volume = new Bounds();
                        volume.SetMinMax(
                            new Vector3(entered.volume.minimumX, entered.volume.minimumY, entered.volume.minimumZ),
                            new Vector3(entered.volume.maximumX, entered.volume.maximumY, entered.volume.maximumZ));
                        found.Add(new RoomOpening(indices[entered.placeId], volume, address));
                    }
                }
            }

            return found.ToArray();
        }

        // An opening that a character goes through to a room.
        private readonly struct RoomOpening
        {
            public RoomOpening(int place, Bounds volume, string address)
            {
                Place = place;
                Volume = volume;
                Address = address;
            }

            public int Place { get; }

            public Bounds Volume { get; }

            public string Address { get; }
        }

        // Whether every transition has its two ends, and every end that can be entered a named
        // opening and a click area of positive size that holds the horizontal middle of the end's
        // volume. An arrival-only end has no volume: it may have no opening, kind None with an
        // empty area, and an opening it has needs an area of positive size anywhere.
        public bool TryValidate(out string error)
        {
            if (roomAddresses.Length != 0)
            {
                if (roomAddresses.Length != places.Length)
                {
                    error = "The room addresses do not match the places.";
                    return false;
                }

                for (var index = 0; index < places.Length; index++)
                {
                    if (IsUnderground(index) != !string.IsNullOrWhiteSpace(roomAddresses[index]))
                    {
                        error = "Room address missing or assigned to a surface at " + places[index].id + ".";
                        return false;
                    }
                }
            }

            var endCount = transitions.Length * WorldPlaces.TransitionEndCount;
            if (openings.Length != endCount)
            {
                error = "The places of the scene name " + openings.Length + " openings for "
                    + transitions.Length + " transitions.";
                return false;
            }

            if (openingAreas.Length != endCount)
            {
                error = "The places of the scene have " + openingAreas.Length + " opening areas for "
                    + transitions.Length + " transitions.";
                return false;
            }

            for (var transition = 0; transition < transitions.Length; transition++)
            {
                if (transitions[transition].ends.Length != WorldPlaces.TransitionEndCount)
                {
                    error = "The transition " + transitions[transition].id + " does not have two ends.";
                    return false;
                }

                for (var end = 0; end < WorldPlaces.TransitionEndCount; end++)
                {
                    var index = OpeningIndex(transition, end);
                    var enterable = WorldPlaces.CanBeEntered(transitions[transition].ends[end]);
                    var area = openingAreas[index];
                    if (openings[index] == TransitionOpeningKind.None)
                    {
                        if (enterable)
                        {
                            error = "End " + end + " of the transition " + transitions[transition].id + " has no opening kind.";
                            return false;
                        }

                        if (area.size != Vector3.zero || area.center != Vector3.zero)
                        {
                            error = "End " + end + " of the transition " + transitions[transition].id
                                + " is arrival only without an opening, but has an opening area.";
                            return false;
                        }

                        continue;
                    }

                    if (area.size.x <= 0f || area.size.y <= 0f || area.size.z <= 0f)
                    {
                        error = "End " + end + " of the transition " + transitions[transition].id
                            + " has an opening area without size.";
                        return false;
                    }

                    if (!enterable)
                    {
                        continue;
                    }

                    var volume = transitions[transition].ends[end].volume;
                    var middleX = (volume.minimumX + volume.maximumX) * 0.5f;
                    var middleZ = (volume.minimumZ + volume.maximumZ) * 0.5f;
                    if (middleX < area.min.x || middleX > area.max.x || middleZ < area.min.z || middleZ > area.max.z)
                    {
                        error = "The opening area of end " + end + " of the transition " + transitions[transition].id
                            + " does not hold the middle of the end's volume.";
                        return false;
                    }
                }
            }

            error = string.Empty;
            return true;
        }

        public static int OpeningIndex(int transition, int end)
        {
            return (transition * WorldPlaces.TransitionEndCount) + end;
        }

        public WorldPlaceDocument Place(int place)
        {
            return places[place];
        }

        public WorldTransitionDocument Transition(int transition)
        {
            return transitions[transition];
        }

        // The index of the place whose rectangle holds the point, or -1 in no place.
        public int FindPlace(Vector3 point)
        {
            placeIndex ??= WorldBoxIndex.Places(places);
            return placeIndex.Find(point.x, 0f, point.z);
        }

        // The kind of the place, one of WorldPlaceKinds; a point in no place counts as surface.
        public string PlaceKind(int place)
        {
            return place >= 0 && place < places.Length ? places[place].kind : WorldPlaceKinds.Surface;
        }

        public bool IsUnderground(int place)
        {
            return string.Equals(PlaceKind(place), WorldPlaceKinds.Underground, StringComparison.Ordinal);
        }

        // The transition end whose volume holds the point, as the worker finds it: never an
        // arrival-only end.
        public bool TryFindTransitionEnd(Vector3 point, out int transition, out int end)
        {
            transitionIndex ??= WorldBoxIndex.Transitions(transitions);
            return transitionIndex.TryFindTransitionEnd(point.x, point.y, point.z, out transition, out end);
        }

        // A boarded opening is clickable even though it has no transition volume.
        public bool TryFindOpening(Vector3 point, float tolerance, out int transition, out int end)
        {
            if (openingIndex == null)
            {
                var boxes = new List<WorldBoxIndex.Box>(openings.Length);
                var count = Math.Min(transitions.Length * WorldPlaces.TransitionEndCount, Math.Min(openings.Length, openingAreas.Length));
                for (var index = 0; index < count; index++)
                {
                    if (openings[index] != TransitionOpeningKind.None)
                    {
                        var min = openingAreas[index].min;
                        var max = openingAreas[index].max;
                        boxes.Add(new WorldBoxIndex.Box(index, min.x, max.x, min.y, max.y, min.z, max.z));
                    }
                }

                openingIndex = new WorldBoxIndex(boxes);
            }

            var found = openingIndex.Find(point.x, point.y, point.z, tolerance);
            transition = found < 0 ? -1 : found / WorldPlaces.TransitionEndCount;
            end = found < 0 ? -1 : found % WorldPlaces.TransitionEndCount;
            return found >= 0;
        }

        // The index of the transition with the id, or -1.
        public int TransitionIndex(string transitionId)
        {
            for (var index = 0; index < transitions.Length; index++)
            {
                if (string.Equals(transitions[index].id, transitionId, StringComparison.Ordinal))
                {
                    return index;
                }
            }

            return -1;
        }

        // Whether a character goes through the transition by standing in the end's volume; an
        // arrival-only end is only arrived at.
        public bool CanBeEntered(int transition, int end)
        {
            return WorldPlaces.CanBeEntered(transitions[transition].ends[end]);
        }

        // The end's volume; an arrival-only end has none, and its volume is all zero.
        public WorldVolumeDocument Volume(int transition, int end)
        {
            return transitions[transition].ends[end].volume;
        }

        // Where a character stands and faces after it came out of the end.
        public WorldArrivalDocument Arrival(int transition, int end)
        {
            return transitions[transition].ends[end].arrival;
        }

        public TransitionOpeningKind OpeningKind(int transition, int end)
        {
            var index = OpeningIndex(transition, end);
            return index >= 0 && index < openings.Length ? openings[index] : TransitionOpeningKind.None;
        }

        // The click area of the end's opening; an end without one has an empty box.
        public Bounds OpeningArea(int transition, int end)
        {
            var index = OpeningIndex(transition, end);
            return index >= 0 && index < openingAreas.Length ? openingAreas[index] : default(Bounds);
        }
    }
}
