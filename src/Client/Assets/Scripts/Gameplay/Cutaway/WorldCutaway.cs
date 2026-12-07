using System.Collections.Generic;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // What the building cutaway hides right now in one World scene: the open buildings, each
    // with the storey the local player's character is level with, the storeys above it that
    // are hidden, and the walls cut down between the camera and the character, and the pieces
    // of the underground rooms that are cut. A building is open while the character stands in
    // it or while it stands in the camera's way. A room's cut pieces show only among the hidden
    // boxes and in HidesAnything; Conceals is about the buildings' storeys alone. The
    // composition root makes one per World scene and passes it to every reader;
    // BuildingCutawayController alone writes it.
    public sealed class WorldCutaway
    {
        // A hit this close to a hidden part's box lies in it.
        public const float HiddenPartTolerance = 0.05f;

        // A ray that passes a hidden part goes on this far behind it.
        public const float ResumeBeyondPart = 0.01f;

        private readonly List<CutawayBox> hiddenBoxes = new List<CutawayBox>();
        private readonly List<OpenBuildingState> openBuildings = new List<OpenBuildingState>();

        // Whether any part of a building or a room is hidden now.
        public bool HidesAnything { get; private set; }

        // Changes whenever the hidden set changes.
        public int Revision { get; private set; }

        // The buildings that are open now, in the order of the decision.
        public int OpenBuildingCount
        {
            get { return openBuildings.Count; }
        }

        // The boxes of the colliders of the hidden parts.
        public int HiddenBoxCount
        {
            get { return hiddenBoxes.Count; }
        }

        public BuildingCutaway OpenBuilding(int index)
        {
            return openBuildings[index].Building;
        }

        // The storey of the open building that the local player's character is level with.
        public int OpenStorey(int index)
        {
            return openBuildings[index].Storey;
        }

        public CutawayBox HiddenBox(int index)
        {
            return hiddenBoxes[index];
        }

        // Whether a character standing at the position stands on a hidden storey of an open
        // building: within the footprint of a hidden storey, from just below its lowest floor.
        public bool Conceals(Vector3 worldPosition)
        {
            for (var index = 0; index < openBuildings.Count; index++)
            {
                var open = openBuildings[index];
                if (open.HidesStoreys
                    && BuildingCutawayRules.Conceals(
                        open.Storeys,
                        open.Storey + 1,
                        open.WorldToBuilding.MultiplyPoint3x4(worldPosition)))
                {
                    return true;
                }
            }

            return false;
        }

        // When the point at the hit distance along the ray lies in a hidden part, the distance at
        // which the ray leaves that part, a little beyond it, so a query can go on from there. The
        // ray's own colliders and the baked collision still hold the hidden parts.
        public bool TryPassHiddenPart(
            Vector3 origin,
            Vector3 direction,
            float hitDistance,
            out float resumeDistance)
        {
            resumeDistance = 0f;
            if (hiddenBoxes.Count == 0)
            {
                return false;
            }

            var unit = direction.normalized;
            if (unit.sqrMagnitude <= 0f)
            {
                return false;
            }

            var point = origin + (unit * hitDistance);
            var found = false;
            for (var index = 0; index < hiddenBoxes.Count; index++)
            {
                var box = hiddenBoxes[index];
                if (!box.Contains(point, HiddenPartTolerance)
                    || !box.TryGetExit(origin, unit, out var exit))
                {
                    continue;
                }

                var resume = exit + ResumeBeyondPart;
                if (resume > hitDistance && (!found || resume > resumeDistance))
                {
                    resumeDistance = resume;
                    found = true;
                }
            }

            return found;
        }

        // Called by the controller whenever the hidden set changed: the decision, which names the
        // open buildings and their storeys, or null for none, whether anything is hidden, and the
        // boxes of the hidden parts.
        internal void Set(BuildingCutawayDecision decision, bool hidesAnything, IReadOnlyList<CutawayBox> boxes)
        {
            HidesAnything = hidesAnything;
            hiddenBoxes.Clear();
            for (var index = 0; boxes != null && index < boxes.Count; index++)
            {
                hiddenBoxes.Add(boxes[index]);
            }

            openBuildings.Clear();
            for (var index = 0; decision != null && index < decision.BuildingCount; index++)
            {
                if (decision.IsOpen(index))
                {
                    openBuildings.Add(new OpenBuildingState(decision.BuildingAt(index), decision.StoreyOf(index)));
                }
            }

            unchecked
            {
                Revision++;
            }
        }

        private readonly struct OpenBuildingState
        {
            public OpenBuildingState(BuildingCutaway building, int storey)
            {
                Building = building;
                Storey = storey;
                Storeys = building.Storeys;
                WorldToBuilding = building.transform.worldToLocalMatrix;

                // The storeys above the character's are hidden; the last has none above it.
                HidesStoreys = storey >= 0 && storey + 1 < Storeys.Length;
            }

            public BuildingCutaway Building { get; }

            public int Storey { get; }

            public BuildingCutawayStorey[] Storeys { get; }

            public Matrix4x4 WorldToBuilding { get; }

            public bool HidesStoreys { get; }
        }
    }
}
