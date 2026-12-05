using System.Collections.Generic;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // What the building cutaway hides right now in one World scene: the building the local
    // player stands in, the storeys above its storey, and the walls cut down between the camera
    // and the character. The composition root makes one per World scene and passes it to every
    // reader; BuildingCutawayController alone writes it.
    public sealed class WorldCutaway
    {
        // A hit this close to a hidden part's box lies in it.
        public const float HiddenPartTolerance = 0.05f;

        // A ray that passes a hidden part goes on this far behind it.
        public const float ResumeBeyondPart = 0.01f;

        private readonly List<CutawayBox> hiddenBoxes = new List<CutawayBox>();
        private Matrix4x4 worldToBuilding = Matrix4x4.identity;
        private Bounds interior;
        private float lowestHiddenFloorHeight;
        private bool hidesStoreys;

        // Whether any part of a building is hidden now.
        public bool HidesAnything { get; private set; }

        // Changes whenever the hidden set changes.
        public int Revision { get; private set; }

        // The building the local player stands in, or null.
        public BuildingCutaway OpenBuilding { get; private set; }

        // The storey of the open building the local player stands on, or -1.
        public int PlayerStorey { get; private set; } = -1;

        // The boxes of the colliders of the hidden parts.
        public int HiddenBoxCount
        {
            get { return hiddenBoxes.Count; }
        }

        public CutawayBox HiddenBox(int index)
        {
            return hiddenBoxes[index];
        }

        // Whether a character standing at the position stands on a hidden storey.
        public bool Conceals(Vector3 worldPosition)
        {
            return hidesStoreys
                && BuildingCutawayRules.Conceals(
                    interior,
                    lowestHiddenFloorHeight,
                    worldToBuilding.MultiplyPoint3x4(worldPosition));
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

        // Called by the controller whenever the hidden set changed: the open building or null,
        // the player's storey in it, whether anything is hidden, and the boxes of the hidden parts.
        internal void Set(
            BuildingCutaway openBuilding,
            int playerStorey,
            bool hidesAnything,
            IReadOnlyList<CutawayBox> boxes)
        {
            OpenBuilding = openBuilding;
            PlayerStorey = openBuilding != null ? playerStorey : -1;
            HidesAnything = hidesAnything;
            hiddenBoxes.Clear();
            for (var index = 0; boxes != null && index < boxes.Count; index++)
            {
                hiddenBoxes.Add(boxes[index]);
            }

            hidesStoreys = false;
            if (openBuilding != null && hidesAnything)
            {
                var storeys = openBuilding.Storeys;
                var lowestHidden = PlayerStorey + 1;
                if (lowestHidden > 0 && lowestHidden < storeys.Length)
                {
                    hidesStoreys = true;
                    lowestHiddenFloorHeight = storeys[lowestHidden].FloorHeight;
                    interior = openBuilding.Interior;
                    worldToBuilding = openBuilding.transform.worldToLocalMatrix;
                }
            }

            unchecked
            {
                Revision++;
            }
        }
    }
}
