using System.Collections.Generic;
using UnityEngine;

namespace Mmorpg.Client.Worlds
{
    // The decisions of the building cutaway, on plain values in the building's local space.
    // Presentation only: SimulationWorker knows nothing about what a client hides.
    public static class BuildingCutawayRules
    {
        // A character whose feet are this far below a floor already stands on its storey.
        public const float StoreyEnterMargin = 0.05f;

        // A character that stood on a storey keeps it down to one step below its floor.
        public const float StoreyLeaveMargin = 0.35f;

        // Another character is hidden from this far below the lowest hidden floor.
        public const float ConcealMargin = 0.2f;

        // The camera must be this far beyond a wall's plane before the wall is cut.
        public const float CameraSideMargin = 0.1f;

        // A character this close to the plane of a partition stands in its doorway.
        public const float DoorwayMargin = 0.3f;

        // How long a part takes to fade away or back.
        public const float FadeSeconds = 0.2f;

        // Whether a character at the position is inside the building.
        public static bool Contains(Bounds interior, Vector3 localPosition)
        {
            var min = interior.min;
            var max = interior.max;
            return localPosition.x >= min.x
                && localPosition.x <= max.x
                && localPosition.z >= min.z
                && localPosition.z <= max.z
                && localPosition.y >= min.y - StoreyLeaveMargin
                && localPosition.y <= max.y;
        }

        // The storey a character at the height stands on: the highest whose floor its feet
        // reached. The storey it stood on before keeps it one step longer on the way down, so a
        // character on the top step does not flip between two storeys. Pass -1 for none before.
        public static int StoreyAt(IReadOnlyList<float> floorHeights, float localHeight, int previousStorey)
        {
            var storey = 0;
            for (var index = 1; index < floorHeights.Count; index++)
            {
                var margin = index <= previousStorey ? StoreyLeaveMargin : StoreyEnterMargin;
                if (localHeight < floorHeights[index] - margin)
                {
                    break;
                }

                storey = index;
            }

            return storey;
        }

        // Whether a wall of the character's storey is cut. An exterior wall is cut while the
        // camera is outside it. A partition is cut while the camera and the character are on
        // different sides of it, and while the character stands in its doorway. The camera
        // position is the one the camera wants, before geometry pulls it in: a wall that is
        // not cut would otherwise hold the camera inside and never be cut.
        public static bool IsWallCut(
            Vector3 planePoint,
            Vector3 planeNormal,
            bool exterior,
            Vector3 localCharacter,
            Vector3 localCamera,
            bool wasCut)
        {
            var margin = wasCut ? 0f : CameraSideMargin;
            var cameraSide = Vector3.Dot(planeNormal, localCamera - planePoint);
            if (exterior)
            {
                return cameraSide > margin;
            }

            var characterSide = Vector3.Dot(planeNormal, localCharacter - planePoint);
            if (Mathf.Abs(characterSide) < DoorwayMargin)
            {
                return Mathf.Abs(cameraSide) > margin;
            }

            return characterSide > 0f ? cameraSide < -margin : cameraSide > margin;
        }

        // Whether another character at the position stands on a hidden storey of the building
        // the player's character is in.
        public static bool Conceals(Bounds interior, float lowestHiddenFloorHeight, Vector3 localPosition)
        {
            var min = interior.min;
            var max = interior.max;
            return localPosition.x >= min.x
                && localPosition.x <= max.x
                && localPosition.z >= min.z
                && localPosition.z <= max.z
                && localPosition.y >= lowestHiddenFloorHeight - ConcealMargin
                && localPosition.y <= max.y;
        }
    }
}
