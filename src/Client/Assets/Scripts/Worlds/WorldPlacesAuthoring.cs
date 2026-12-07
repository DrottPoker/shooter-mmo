using System;
using Mmorpg.WorldData.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Worlds
{
    // The places and transitions of the World manifest in the World scene, which the world builder
    // writes on every rebuild, and the look of every transition end's opening. The client asks it
    // which place a point lies in and which transition end holds a point, with the lookups of the
    // worker. It has no collider: a transition happens because the worker finds the character in
    // the volume of an end, never through Unity physics. A scene without it counts as one surface.
    [DisallowMultipleComponent]
    public sealed class WorldPlacesAuthoring : MonoBehaviour
    {
        [SerializeField] private WorldPlaceDocument[] places = Array.Empty<WorldPlaceDocument>();
        [SerializeField] private WorldTransitionDocument[] transitions = Array.Empty<WorldTransitionDocument>();

        // The look of the opening of every end, at OpeningIndex(transition, end).
        [SerializeField] private TransitionOpeningKind[] openings = Array.Empty<TransitionOpeningKind>();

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
            TransitionOpeningKind[] openingKinds)
        {
            places = worldPlaces ?? throw new ArgumentNullException(nameof(worldPlaces));
            transitions = worldTransitions ?? throw new ArgumentNullException(nameof(worldTransitions));
            openings = openingKinds ?? throw new ArgumentNullException(nameof(openingKinds));
        }

        // Whether every end has a named opening and every transition its two ends.
        public bool TryValidate(out string error)
        {
            if (openings.Length != transitions.Length * WorldPlaces.TransitionEndCount)
            {
                error = "The places of the scene name " + openings.Length + " openings for "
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
                    if (openings[OpeningIndex(transition, end)] == TransitionOpeningKind.None)
                    {
                        error = "End " + end + " of the transition " + transitions[transition].id + " has no opening kind.";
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
            return WorldPlaces.FindPlace(places, point.x, point.z);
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

        // The transition end whose volume holds the point, as the worker finds it.
        public bool TryFindTransitionEnd(Vector3 point, out int transition, out int end)
        {
            return WorldPlaces.TryFindTransitionEnd(transitions, point.x, point.y, point.z, out transition, out end);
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
    }
}
