using Mmorpg.Client.Gameplay;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The exact test of whether a line passes within a margin of a storey's collider triangles:
    // through a face, beside a face, an edge, or a corner, or short of a face, through an opening
    // between triangles, against a degenerate triangle, and in a moved and turned building.
    public sealed class CutawayTrianglesTests
    {
        private const float Margin = 0.3f;

        // A floor of two triangles over the square from (0, 0) to (4, 4) at height 3.
        private static readonly Vector3[] Floor =
        {
            new Vector3(0f, 3f, 0f), new Vector3(4f, 3f, 0f), new Vector3(4f, 3f, 4f),
            new Vector3(0f, 3f, 0f), new Vector3(4f, 3f, 4f), new Vector3(0f, 3f, 4f)
        };

        [Test]
        public void ASegmentThroughTheFaceTouches()
        {
            var floor = new CutawayTriangles(Floor, null);
            Assert.That(floor.TriangleCount, Is.EqualTo(2));
            Assert.That(floor.Touches(new Vector3(2f, 1f, 2f), new Vector3(2.5f, 9f, 1.5f), 0f), Is.True);
        }

        [Test]
        public void ASegmentParallelAboveTheFaceTouchesOnlyWithinTheMargin()
        {
            var floor = new CutawayTriangles(Floor, null);
            Assert.That(floor.Touches(new Vector3(1f, 3.29f, 2f), new Vector3(3f, 3.29f, 2f), Margin), Is.True, "0.29 m above");
            Assert.That(floor.Touches(new Vector3(1f, 3.31f, 2f), new Vector3(3f, 3.31f, 2f), Margin), Is.False, "0.31 m above");
        }

        [Test]
        public void ASegmentBesideAnEdgeTouchesOnlyWithinTheMargin()
        {
            var floor = new CutawayTriangles(Floor, null);

            // Upright beside the edge at x 4.
            Assert.That(floor.Touches(new Vector3(4.29f, 1f, 2f), new Vector3(4.29f, 5f, 2f), Margin), Is.True, "0.29 m from the edge");
            Assert.That(floor.Touches(new Vector3(4.31f, 1f, 2f), new Vector3(4.31f, 5f, 2f), Margin), Is.False, "0.31 m from the edge");
        }

        [Test]
        public void ASegmentBesideACornerTouchesOnlyWithinTheMargin()
        {
            var floor = new CutawayTriangles(Floor, null);
            var diagonal = new Vector3(1f, 0f, 1f).normalized;

            // Upright beside the corner at (4, 4), along the diagonal out of it, where a box grown
            // by the margin would still reach.
            var inside = new Vector3(4f, 0f, 4f) + (diagonal * 0.29f);
            var outside = new Vector3(4f, 0f, 4f) + (diagonal * 0.31f);
            Assert.That(floor.Touches(inside + (Vector3.up * 1f), inside + (Vector3.up * 5f), Margin), Is.True, "0.29 m from the corner");
            Assert.That(floor.Touches(outside + (Vector3.up * 1f), outside + (Vector3.up * 5f), Margin), Is.False, "0.31 m from the corner");
        }

        [Test]
        public void ASegmentThatStopsShortOfTheFaceTouchesOnlyWithinTheMargin()
        {
            var floor = new CutawayTriangles(Floor, null);
            Assert.That(floor.Touches(new Vector3(2f, 2.71f, 2f), new Vector3(2f, -5f, 2f), Margin), Is.True, "0.29 m below");
            Assert.That(floor.Touches(new Vector3(2f, 2.69f, 2f), new Vector3(2f, -5f, 2f), Margin), Is.False, "0.31 m below");
        }

        // A ring of eight triangles around a square opening from (1, 1) to (3, 3): a line up
        // through the middle of the opening is clear, one through the ring is not.
        [Test]
        public void ASegmentThroughAnOpeningBetweenTrianglesStaysClear()
        {
            var ring = new CutawayTriangles(Ring(), null);
            Assert.That(ring.TriangleCount, Is.EqualTo(8));
            Assert.That(ring.Touches(new Vector3(2f, 1f, 2f), new Vector3(2f, 9f, 2f), Margin), Is.False, "through the opening");
            Assert.That(ring.Touches(new Vector3(2f, 1f, 2f), new Vector3(2.4f, 9f, 2f), Margin), Is.False, "slanted through the opening");
            Assert.That(ring.Touches(new Vector3(2f, 1f, 2f), new Vector3(4f, 4f, 2f), Margin), Is.True, "out through the ring");
            Assert.That(ring.Touches(new Vector3(2.75f, 1f, 2f), new Vector3(2.75f, 9f, 2f), Margin), Is.True, "0.25 m from the opening's edge");
        }

        // A triangle whose points lie on one line counts as its longest edge.
        [Test]
        public void ADegenerateTriangleCountsAsItsLongestEdge()
        {
            var line = new CutawayTriangles(
                new[] { new Vector3(0f, 3f, 0f), new Vector3(1f, 3f, 0f), new Vector3(4f, 3f, 0f) },
                null);
            Assert.That(line.Touches(new Vector3(3f, 0f, 0.29f), new Vector3(3f, 9f, 0.29f), Margin), Is.True, "beside the far end of the edge");
            Assert.That(line.Touches(new Vector3(3f, 0f, 0.31f), new Vector3(3f, 9f, 0.31f), Margin), Is.False, "beyond the margin");
            Assert.That(line.Touches(new Vector3(4.2f, 0f, 0f), new Vector3(4.2f, 9f, 0f), Margin), Is.True, "past the end");
            Assert.That(line.Touches(new Vector3(4.4f, 0f, 0f), new Vector3(4.4f, 9f, 0f), Margin), Is.False, "farther past the end");
            Assert.That(CutawayTriangles.SegmentTriangleDistanceSquared(
                new Vector3(2f, 3f, -1f), new Vector3(2f, 3f, 1f), Vector3.zero, Vector3.zero, Vector3.zero), Is.EqualTo(13f).Within(0.0001f), "a point");
        }

        // The triangles are in the building's space: moved and turned, the opening moves with it.
        [Test]
        public void TheTrianglesFollowTheBuildingsTransform()
        {
            var building = new GameObject("Building").transform;
            try
            {
                building.SetPositionAndRotation(new Vector3(10f, 2f, -5f), Quaternion.Euler(0f, 90f, 0f));
                var ring = new CutawayTriangles(Ring(), building);
                var opening = building.TransformPoint(new Vector3(2f, 0f, 2f));
                var onTheRing = building.TransformPoint(new Vector3(0.5f, 0f, 2f));
                Assert.That(ring.Touches(opening, opening + (Vector3.up * 9f), Margin), Is.False, "through the opening");
                Assert.That(ring.Touches(onTheRing, onTheRing + (Vector3.up * 9f), Margin), Is.True, "through the ring");
                var unmoved = new Vector3(2f, 0f, 2f);
                Assert.That(ring.Touches(unmoved + (Vector3.up * 2f), unmoved + (Vector3.up * 9f), Margin), Is.False, "where the ring would be unmoved");
            }
            finally
            {
                Object.DestroyImmediate(building.gameObject);
            }
        }

        [Test]
        public void TouchingAllocatesNothing()
        {
            var ring = new CutawayTriangles(Ring(), null);
            void Test()
            {
                for (var index = 0; index < 20; index++)
                {
                    ring.Touches(new Vector3(2f, 1f, 2f), new Vector3(index * 0.5f, 9f, 2f), Margin);
                }
            }

            Assert.That(ManagedAllocations.Of(Test), Is.Zero);
        }

        // Eight triangles at height 3 over the square from (0, 0) to (4, 4) without the square
        // from (1, 1) to (3, 3).
        private static Vector3[] Ring()
        {
            var points = new System.Collections.Generic.List<Vector3>();
            void Quad(float minX, float minZ, float maxX, float maxZ)
            {
                points.Add(new Vector3(minX, 3f, minZ));
                points.Add(new Vector3(maxX, 3f, minZ));
                points.Add(new Vector3(maxX, 3f, maxZ));
                points.Add(new Vector3(minX, 3f, minZ));
                points.Add(new Vector3(maxX, 3f, maxZ));
                points.Add(new Vector3(minX, 3f, maxZ));
            }

            Quad(0f, 0f, 4f, 1f);
            Quad(0f, 3f, 4f, 4f);
            Quad(0f, 1f, 1f, 3f);
            Quad(3f, 1f, 4f, 3f);
            return points.ToArray();
        }
    }
}
