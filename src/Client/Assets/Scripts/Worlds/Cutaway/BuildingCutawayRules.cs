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

        // A character on the way up whose feet are this far below a floor sees over it: the
        // storey of that floor shows while the character still stands on the one below.
        public const float StoreySeeOverHeight = 1.5f;

        // A storey that shows early keeps showing this much further down, so a character at the
        // height where it appears does not flip it.
        public const float StoreySeeOverLeaveMargin = 0.25f;

        // A storey shows early only while the line from the camera's focus to where the camera
        // wants to be stays this far from its floor, railings, and props, so it never covers the
        // character it shows above. It is the camera path's margin.
        public const float StoreyCoverMargin = CameraPathMargin;

        // A storey that shows early keeps showing until that line comes this close to it, so a
        // camera that turns at the margin does not flip it.
        public const float StoreyCoverLeaveMargin = 0.15f;

        // A building opens when the character comes this close to it, seen from above.
        public const float ApproachDistance = 3f;

        // An open building stays open until the character is this far from it.
        public const float ApproachLeaveDistance = 4f;

        // Another character is hidden from this far below the lowest hidden floor.
        public const float ConcealMargin = 0.2f;

        // The camera must be this far beyond an outer wall's outer face before the wall is cut.
        public const float CameraSideMargin = 0.1f;

        // A part of a building this close to the line from the camera's focus to where the
        // camera wants to be stands in the camera's way. It is larger than the camera's
        // collision radius, 0.25 m, so the building opens before the camera touches it, and
        // smaller than a character's radius, 0.35 m, so a camera that looks along a wall the
        // character stands beside does not cut that wall for lying between them.
        public const float CameraPathMargin = 0.3f;

        // A room's piece stays cut this long after the last reason to cut it, so a pillar or a
        // wall that the camera's line sweeps past does not blink.
        public const float RoomCutHoldSeconds = 1f;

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
            return IsWithin(storeys, levelStorey, localPosition, 0f);
        }

        // Whether a character at the position is at the building: inside it, or outside within
        // ApproachDistance, seen from above, of the footprint of a storey above the one it is
        // level with, so the building opens before the character walks in. A building that was
        // open keeps it out to ApproachLeaveDistance, so a character at the distance does not
        // flip it.
        public static bool IsNear(IReadOnlyList<BuildingCutawayStorey> storeys, int levelStorey, Vector3 localPosition, bool wasOpen)
        {
            return IsWithin(storeys, levelStorey, localPosition, wasOpen ? ApproachLeaveDistance : ApproachDistance);
        }

        // How far the point is from a footprint, as triangles of three points each: zero when the
        // footprint covers it, infinity for a footprint without a triangle.
        public static float FootprintDistance(IReadOnlyList<Vector2> triangles, Vector2 point)
        {
            if (FootprintContains(triangles, point))
            {
                return 0f;
            }

            var nearest = float.PositiveInfinity;
            for (var index = 0; index + 2 < triangles.Count; index += 3)
            {
                var a = triangles[index];
                var b = triangles[index + 1];
                var c = triangles[index + 2];
                nearest = Mathf.Min(nearest, SegmentDistance(a, b, point));
                nearest = Mathf.Min(nearest, SegmentDistance(b, c, point));
                nearest = Mathf.Min(nearest, SegmentDistance(c, a, point));
            }

            return nearest;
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

        // The storeys of a building for a character at the position: the one it stands on, from
        // StoreyAt, and the highest one that shows. The storey above the one it stands on shows
        // early, while the character climbs toward it under its footprint and its feet are within
        // StoreySeeOverHeight below its floor, so the player sees the floor before the character
        // arrives on it. It keeps showing down to StoreySeeOverLeaveMargin below that height. A
        // character that came down from that storey does not get it back until it has gone
        // below that range or stands on it again, so the storey it walks down to shows after one
        // step. The roof, the last storey, never shows early: it would cover the character.
        // Pass BuildingCutawayLevel.None for none before. The decision adds the camera's part:
        // a storey shows early only while it does not come between the camera and the character.
        public static BuildingCutawayLevel LevelAt(
            IReadOnlyList<float> floorHeights,
            IReadOnlyList<BuildingCutawayStorey> storeys,
            Vector3 localPosition,
            BuildingCutawayLevel previous)
        {
            var standing = StoreyAt(floorHeights, localPosition.y, previous.Standing);
            var above = standing + 1;
            if (above >= floorHeights.Count - 1)
            {
                return new BuildingCutawayLevel(standing, standing, false);
            }

            var below = floorHeights[above] - localPosition.y;
            var inRange = below <= StoreySeeOverHeight + StoreySeeOverLeaveMargin;
            var cameDown = inRange
                && (previous.Standing > standing || (previous.CameDown && previous.Standing == standing));
            var showedEarly = previous.Standing == standing && previous.Shown == above;
            var early = !cameDown
                && (showedEarly ? inRange : below <= StoreySeeOverHeight)
                && FootprintContains(storeys[above].Footprint, new Vector2(localPosition.x, localPosition.z));
            return new BuildingCutawayLevel(standing, early ? above : standing, cameDown);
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

        private static bool IsWithin(IReadOnlyList<BuildingCutawayStorey> storeys, int levelStorey, Vector3 localPosition, float distance)
        {
            if (storeys.Count == 0 || localPosition.y < storeys[0].FloorHeight - StoreyLeaveMargin)
            {
                return false;
            }

            var point = new Vector2(localPosition.x, localPosition.z);
            for (var index = Mathf.Max(0, levelStorey + 1); index < storeys.Count; index++)
            {
                var footprint = storeys[index].Footprint;
                if (FootprintContains(footprint, point) || (distance > 0f && FootprintDistance(footprint, point) <= distance))
                {
                    return true;
                }
            }

            return false;
        }

        private static float SegmentDistance(Vector2 start, Vector2 end, Vector2 point)
        {
            var along = end - start;
            var length = along.sqrMagnitude;
            var t = length > 0f ? Mathf.Clamp01(Vector2.Dot(point - start, along) / length) : 0f;
            return Vector2.Distance(point, start + (along * t));
        }

        private static float Cross(Vector2 left, Vector2 right)
        {
            return (left.x * right.y) - (left.y * right.x);
        }
    }
}
