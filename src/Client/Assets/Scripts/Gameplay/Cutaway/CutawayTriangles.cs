using System.Collections.Generic;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // Triangles in world space, made once from a storey's collider triangles and its building's
    // transform: the exact shape of its mesh colliders, whose boxes would fill a stair opening.
    // A box around them along the World's axes rejects a line far from them with one test.
    public sealed class CutawayTriangles
    {
        // A triangle whose doubled area is below this, in square metres, counts as its longest
        // edge.
        public const float DegenerateArea = 0.000001f;

        private const float ParallelEpsilon = 0.0000001f;

        private readonly Vector3[] points;
        private readonly CutawayBox around;

        // Three points per triangle in the space of the transform; a trailing point that makes
        // no whole triangle is left out. Without a transform the points are in world space.
        public CutawayTriangles(IReadOnlyList<Vector3> localTriangles, Transform space)
        {
            var count = localTriangles != null ? localTriangles.Count - (localTriangles.Count % 3) : 0;
            points = new Vector3[count];
            var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            for (var index = 0; index < count; index++)
            {
                var point = space != null ? space.TransformPoint(localTriangles[index]) : localTriangles[index];
                points[index] = point;
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }

            around = count > 0
                ? new CutawayBox((min + max) * 0.5f, Quaternion.identity, (max - min) * 0.5f)
                : new CutawayBox(Vector3.zero, Quaternion.identity, Vector3.zero);
        }

        public int TriangleCount
        {
            get { return points.Length / 3; }
        }

        // Whether the straight line between the two points passes within the margin of a
        // triangle: through its face, or no farther than the margin from it.
        public bool Touches(Vector3 from, Vector3 to, float margin)
        {
            if (points.Length == 0 || !around.Touches(from, to, margin))
            {
                return false;
            }

            var limit = margin * margin;
            for (var index = 0; index < points.Length; index += 3)
            {
                if (SegmentTriangleDistanceSquared(from, to, points[index], points[index + 1], points[index + 2]) <= limit)
                {
                    return true;
                }
            }

            return false;
        }

        // The squared distance between the segment and the triangle: zero when the segment
        // crosses the face, else the least of its endpoints' distances to the triangle and its
        // distances to the triangle's three edges. A degenerate triangle counts as its longest
        // edge.
        public static float SegmentTriangleDistanceSquared(Vector3 from, Vector3 to, Vector3 a, Vector3 b, Vector3 c)
        {
            var normal = Vector3.Cross(b - a, c - a);
            if (normal.sqrMagnitude < DegenerateArea * DegenerateArea)
            {
                var ab = (b - a).sqrMagnitude;
                var bc = (c - b).sqrMagnitude;
                var ca = (a - c).sqrMagnitude;
                return ab >= bc && ab >= ca
                    ? SegmentSegmentDistanceSquared(from, to, a, b)
                    : bc >= ca
                        ? SegmentSegmentDistanceSquared(from, to, b, c)
                        : SegmentSegmentDistanceSquared(from, to, c, a);
            }

            if (Crosses(from, to, a, b, c))
            {
                return 0f;
            }

            var least = Mathf.Min(
                (from - ClosestOnTriangle(from, a, b, c)).sqrMagnitude,
                (to - ClosestOnTriangle(to, a, b, c)).sqrMagnitude);
            least = Mathf.Min(least, SegmentSegmentDistanceSquared(from, to, a, b));
            least = Mathf.Min(least, SegmentSegmentDistanceSquared(from, to, b, c));
            return Mathf.Min(least, SegmentSegmentDistanceSquared(from, to, c, a));
        }

        // Whether the segment meets the face of a triangle that is not degenerate.
        private static bool Crosses(Vector3 from, Vector3 to, Vector3 a, Vector3 b, Vector3 c)
        {
            var direction = to - from;
            var edge1 = b - a;
            var edge2 = c - a;
            var p = Vector3.Cross(direction, edge2);
            var determinant = Vector3.Dot(edge1, p);
            if (Mathf.Abs(determinant) < ParallelEpsilon)
            {
                // Parallel to the face: the endpoints and edges give the distance.
                return false;
            }

            var inverse = 1f / determinant;
            var s = from - a;
            var u = Vector3.Dot(s, p) * inverse;
            if (u < 0f || u > 1f)
            {
                return false;
            }

            var q = Vector3.Cross(s, edge1);
            var v = Vector3.Dot(direction, q) * inverse;
            if (v < 0f || u + v > 1f)
            {
                return false;
            }

            var t = Vector3.Dot(edge2, q) * inverse;
            return t >= 0f && t <= 1f;
        }

        // The point of the triangle nearest to the point, by the regions of its vertices, edges,
        // and face.
        private static Vector3 ClosestOnTriangle(Vector3 point, Vector3 a, Vector3 b, Vector3 c)
        {
            var ab = b - a;
            var ac = c - a;
            var ap = point - a;
            var d1 = Vector3.Dot(ab, ap);
            var d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f)
            {
                return a;
            }

            var bp = point - b;
            var d3 = Vector3.Dot(ab, bp);
            var d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3)
            {
                return b;
            }

            var vc = (d1 * d4) - (d3 * d2);
            if (vc <= 0f && d1 >= 0f && d3 <= 0f)
            {
                return a + (ab * (d1 / (d1 - d3)));
            }

            var cp = point - c;
            var d5 = Vector3.Dot(ab, cp);
            var d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6)
            {
                return c;
            }

            var vb = (d5 * d2) - (d1 * d6);
            if (vb <= 0f && d2 >= 0f && d6 <= 0f)
            {
                return a + (ac * (d2 / (d2 - d6)));
            }

            var va = (d3 * d6) - (d5 * d4);
            if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f)
            {
                return b + ((c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6))));
            }

            var denominator = 1f / (va + vb + vc);
            return a + (ab * (vb * denominator)) + (ac * (vc * denominator));
        }

        // The squared distance between two segments, from their closest points.
        private static float SegmentSegmentDistanceSquared(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
        {
            var d1 = q1 - p1;
            var d2 = q2 - p2;
            var r = p1 - p2;
            var a = d1.sqrMagnitude;
            var e = d2.sqrMagnitude;
            var f = Vector3.Dot(d2, r);
            float s;
            float t;
            if (a <= ParallelEpsilon && e <= ParallelEpsilon)
            {
                return r.sqrMagnitude;
            }

            if (a <= ParallelEpsilon)
            {
                s = 0f;
                t = Mathf.Clamp01(f / e);
            }
            else
            {
                var c = Vector3.Dot(d1, r);
                if (e <= ParallelEpsilon)
                {
                    t = 0f;
                    s = Mathf.Clamp01(-c / a);
                }
                else
                {
                    var b = Vector3.Dot(d1, d2);
                    var denominator = (a * e) - (b * b);
                    s = denominator > ParallelEpsilon ? Mathf.Clamp01(((b * f) - (c * e)) / denominator) : 0f;
                    t = ((b * s) + f) / e;
                    if (t < 0f)
                    {
                        t = 0f;
                        s = Mathf.Clamp01(-c / a);
                    }
                    else if (t > 1f)
                    {
                        t = 1f;
                        s = Mathf.Clamp01((b - c) / a);
                    }
                }
            }

            return ((p1 + (d1 * s)) - (p2 + (d2 * t))).sqrMagnitude;
        }
    }
}
