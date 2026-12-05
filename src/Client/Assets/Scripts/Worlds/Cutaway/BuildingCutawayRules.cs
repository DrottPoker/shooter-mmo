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

        // The camera must be this far beyond an outer wall's outer face before the wall is cut.
        public const float CameraSideMargin = 0.1f;

        // A part of a building this close to the line from the camera's focus to where the
        // camera wants to be stands in the camera's way. It is larger than the camera's
        // collision radius, 0.25 m, so the building opens before the camera touches it, and
        // smaller than a character's radius, 0.35 m, so a camera that looks along a wall the
        // character walks beside does not open the building or cut the wall.
        public const float CameraPathMargin = 0.3f;

        // How long a part takes to fade away or back.
        public const float FadeSeconds = 0.2f;

        // A point this close to a footprint triangle's edge lies on it.
        private const float EdgeEpsilon = 0.00001f;

        // Whether a character at the position is inside the building: its feet are not lower
        // than StoreyLeaveMargin below the lowest floor, and the footprint of a storey above the
        // one it is level with covers it, so something of the building is over its head. On a
        // roof terrace, in a courtyard, or below an overhang it is outside.
        public static bool IsInside(IReadOnlyList<BuildingCutawayStorey> storeys, int levelStorey, Vector3 localPosition)
        {
            if (storeys.Count == 0 || localPosition.y < storeys[0].FloorHeight - StoreyLeaveMargin)
            {
                return false;
            }

            var point = new Vector2(localPosition.x, localPosition.z);
            for (var index = Mathf.Max(0, levelStorey + 1); index < storeys.Count; index++)
            {
                if (FootprintContains(storeys[index].Footprint, point))
                {
                    return true;
                }
            }

            return false;
        }

        // Whether a footprint, as triangles of three points each, covers the point. A point on
        // an edge counts as covered.
        public static bool FootprintContains(IReadOnlyList<Vector2> triangles, Vector2 point)
        {
            for (var index = 0; index + 2 < triangles.Count; index += 3)
            {
                var a = triangles[index];
                var b = triangles[index + 1];
                var c = triangles[index + 2];
                var ab = Cross(b - a, point - a);
                var bc = Cross(c - b, point - b);
                var ca = Cross(a - c, point - c);
                var negative = ab < -EdgeEpsilon || bc < -EdgeEpsilon || ca < -EdgeEpsilon;
                var positive = ab > EdgeEpsilon || bc > EdgeEpsilon || ca > EdgeEpsilon;
                if (!(negative && positive))
                {
                    return true;
                }
            }

            return false;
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

        // The first of the two reasons a wall of the storey the character is level with is cut
        // in an open building: it is an outer wall and the camera is on its outer side, wherever
        // the character is. The camera must be CameraSideMargin beyond the outer face to cut a
        // standing wall, and a cut wall stays cut up to the face, so the wall does not flicker.
        // The camera position is the one the camera wants, before geometry pulls it in. The
        // decision holds the second reason: the wall lies on the line between the character and
        // the camera seen from above.
        public static bool IsOuterWallFacingCamera(Vector3 outsidePoint, Vector3 outwardNormal, Vector3 localCamera, bool wasCut)
        {
            var margin = wasCut ? 0f : CameraSideMargin;
            return Vector3.Dot(outwardNormal, localCamera - outsidePoint) > margin;
        }

        // Whether another character at the position stands on a hidden storey of an open
        // building: its feet are not lower than ConcealMargin below the lowest hidden floor, and
        // the footprint of a hidden storey covers it.
        public static bool Conceals(IReadOnlyList<BuildingCutawayStorey> storeys, int lowestHiddenStorey, Vector3 localPosition)
        {
            if (lowestHiddenStorey < 0
                || lowestHiddenStorey >= storeys.Count
                || localPosition.y < storeys[lowestHiddenStorey].FloorHeight - ConcealMargin)
            {
                return false;
            }

            var point = new Vector2(localPosition.x, localPosition.z);
            for (var index = lowestHiddenStorey; index < storeys.Count; index++)
            {
                if (FootprintContains(storeys[index].Footprint, point))
                {
                    return true;
                }
            }

            return false;
        }

        private static float Cross(Vector2 left, Vector2 right)
        {
            return (left.x * right.y) - (left.y * right.x);
        }
    }
}
