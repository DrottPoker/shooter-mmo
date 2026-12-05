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

        // A character this close to a face of a wall stands in its doorway. It is larger than the
        // camera's collision radius, 0.25 m, so the camera's sphere clears the wall once the
        // character has left the doorway, and smaller than a character's radius, 0.35 m, so a
        // character standing beside the wall is never in it.
        public const float DoorwayMargin = 0.3f;

        // A part of a building this close to the line from the camera's focus to where the
        // camera wants to be stands in the camera's way. It is larger than the camera's
        // collision radius, 0.25 m, so the building opens before the camera touches it, and
        // smaller than a character's radius, 0.35 m, so a camera that looks along a wall the
        // character walks beside does not open the building.
        public const float CameraPathMargin = 0.3f;

        // How long a part takes to fade away or back.
        public const float FadeSeconds = 0.2f;

        // Whether a character at the position is inside the building. It is inside from
        // DoorwayMargin outside one outer face: that close to a face it can only stand in a
        // door, and the building opens before the door wall above it would hold the camera.
        // Beyond two faces at once it stands at a corner of the building, outside it.
        public static bool Contains(Bounds interior, Vector3 localPosition)
        {
            var min = interior.min;
            var max = interior.max;
            if (localPosition.y < min.y - StoreyLeaveMargin || localPosition.y > max.y)
            {
                return false;
            }

            var outsideX = Mathf.Max(min.x - localPosition.x, localPosition.x - max.x);
            var outsideZ = Mathf.Max(min.z - localPosition.z, localPosition.z - max.z);
            return outsideX <= 0f ? outsideZ <= DoorwayMargin : outsideZ <= 0f && outsideX <= DoorwayMargin;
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

        // Whether a wall of the storey the character is level with is cut in an open building,
        // by two rules:
        // - While the character stands in the wall's doorway, closer to a face of the wall than
        //   DoorwayMargin, the wall is cut wherever the camera is. The camera looks along the
        //   wall from many angles there, and the jambs and the lintel beside the character
        //   would otherwise hold it against the character.
        // - Otherwise the wall is cut while the camera and the character are on different
        //   sides of it, whether the character is in the building or outside it: only then
        //   can the wall stand between them.
        // A camera must be CameraSideMargin beyond the plane to cut a standing wall, and a cut
        // wall stays cut up to the plane, so the wall does not flicker. The camera position is
        // the one the camera wants, before geometry pulls it in: a wall that is not cut would
        // otherwise hold the camera on the character's side and never be cut. The decision adds
        // a third reason: a wall whose cut part stands in the camera's way is cut as well.
        public static bool IsWallCut(
            Vector3 planePoint,
            Vector3 planeNormal,
            float thickness,
            Vector3 localCharacter,
            Vector3 localCamera,
            bool wasCut)
        {
            var characterSide = Vector3.Dot(planeNormal, localCharacter - planePoint);
            if (Mathf.Abs(characterSide) < (thickness * 0.5f) + DoorwayMargin)
            {
                return true;
            }

            var margin = wasCut ? 0f : CameraSideMargin;
            var cameraSide = Vector3.Dot(planeNormal, localCamera - planePoint);
            return characterSide > 0f ? cameraSide < -margin : cameraSide > margin;
        }

        // Whether another character at the position stands on a hidden storey of an open
        // building.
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
