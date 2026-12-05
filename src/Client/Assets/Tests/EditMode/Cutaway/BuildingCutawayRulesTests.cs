using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The decisions of the building cutaway on plain values in a building's local space: who is
    // inside, which storey a character stands on, whether an outer wall faces the camera, and who
    // is concealed.
    public sealed class BuildingCutawayRulesTests
    {
        private static readonly float[] Floors = { 0f, 3f, 6f };

        // A ground storey and an upper storey of 10 by 8 m whose floor covers the whole ground
        // storey, and a roof over the west half only: the east half of the upper storey is a
        // roof terrace.
        private static readonly BuildingCutawayStorey[] Storeys =
        {
            new BuildingCutawayStorey(null, 0f, Rectangle(-5f, -4f, 5f, 4f), null),
            new BuildingCutawayStorey(null, 3f, Rectangle(-5f, -4f, 5f, 4f), null),
            new BuildingCutawayStorey(null, 6f, Rectangle(-5f, -4f, 0f, 4f), null)
        };

        private static readonly Vector3 NorthFace = new Vector3(0f, 0f, 4f);

        [Test]
        public void AFootprintCoversThePointsOfItsTrianglesInAnyWindingWithTheirEdges()
        {
            var clockwise = new[] { new Vector2(0f, 0f), new Vector2(0f, 2f), new Vector2(2f, 0f) };
            var counterClockwise = new[] { new Vector2(0f, 0f), new Vector2(2f, 0f), new Vector2(0f, 2f) };
            foreach (var triangle in new[] { clockwise, counterClockwise })
            {
                Assert.That(BuildingCutawayRules.FootprintContains(triangle, new Vector2(0.5f, 0.5f)), Is.True);
                Assert.That(BuildingCutawayRules.FootprintContains(triangle, new Vector2(1f, 1f)), Is.True, "on the long edge");
                Assert.That(BuildingCutawayRules.FootprintContains(triangle, new Vector2(1f, 0f)), Is.True, "on a short edge");
                Assert.That(BuildingCutawayRules.FootprintContains(triangle, new Vector2(2f, 0f)), Is.True, "a corner");
                Assert.That(BuildingCutawayRules.FootprintContains(triangle, new Vector2(1.01f, 1.01f)), Is.False);
                Assert.That(BuildingCutawayRules.FootprintContains(triangle, new Vector2(-0.01f, 0.5f)), Is.False);
            }

            // Two triangles of an L: the notch between them is not covered.
            var l = new[]
            {
                new Vector2(0f, 0f), new Vector2(4f, 0f), new Vector2(0f, 2f),
                new Vector2(4f, 0f), new Vector2(4f, 2f), new Vector2(0f, 2f),
                new Vector2(0f, 2f), new Vector2(2f, 2f), new Vector2(0f, 4f),
                new Vector2(2f, 2f), new Vector2(2f, 4f), new Vector2(0f, 4f)
            };
            Assert.That(BuildingCutawayRules.FootprintContains(l, new Vector2(3f, 1f)), Is.True);
            Assert.That(BuildingCutawayRules.FootprintContains(l, new Vector2(1f, 3f)), Is.True);
            Assert.That(BuildingCutawayRules.FootprintContains(l, new Vector2(3f, 3f)), Is.False, "the notch");

            Assert.That(BuildingCutawayRules.FootprintContains(new Vector2[0], Vector2.zero), Is.False, "no triangle");
            Assert.That(BuildingCutawayRules.FootprintContains(new[] { Vector2.zero, Vector2.one }, Vector2.zero), Is.False, "no whole triangle");
        }

        [Test]
        public void ACharacterIsInsideWhereAStoreyAboveItsOwnCoversIt()
        {
            Assert.That(Inside(new Vector3(2f, 0f, 0f)), Is.True, "below the upper storey");
            Assert.That(Inside(new Vector3(5f, 0f, -4f)), Is.True, "on the outline's corner");
            Assert.That(Inside(new Vector3(5.01f, 0f, 0f)), Is.False, "outside the outline");
            Assert.That(Inside(new Vector3(-2f, 3f, 0f)), Is.True, "in the upper room below the roof");
            Assert.That(Inside(new Vector3(2f, 3f, 0f)), Is.False, "on the roof terrace");
            Assert.That(Inside(new Vector3(-2f, 6.2f, 0f)), Is.False, "on the roof");
            Assert.That(Inside(new Vector3(2f, -0.3f, 0f)), Is.True, "a step below the ground floor");
            Assert.That(Inside(new Vector3(2f, -0.4f, 0f)), Is.False);

            Assert.That(BuildingCutawayRules.IsInside(new BuildingCutawayStorey[0], 0, Vector3.zero), Is.False);
        }

        [Test]
        public void OnTheWayUpACharacterReachesAStoreyOnlyAtItsFloor()
        {
            Assert.That(BuildingCutawayRules.StoreyAt(Floors, 0f, -1), Is.EqualTo(0));
            Assert.That(BuildingCutawayRules.StoreyAt(Floors, 2.9f, 0), Is.EqualTo(0), "still on the stairs");
            Assert.That(BuildingCutawayRules.StoreyAt(Floors, 3f - BuildingCutawayRules.StoreyEnterMargin, 0), Is.EqualTo(1));
            Assert.That(BuildingCutawayRules.StoreyAt(Floors, 3f, 0), Is.EqualTo(1));
            Assert.That(BuildingCutawayRules.StoreyAt(Floors, 2.96f, -1), Is.EqualTo(1), "entering at the floor");
            Assert.That(BuildingCutawayRules.StoreyAt(Floors, 2.94f, -1), Is.EqualTo(0));
            Assert.That(BuildingCutawayRules.StoreyAt(Floors, 6f, 1), Is.EqualTo(2), "on the roof");
        }

        [Test]
        public void OnTheWayDownACharacterKeepsItsStoreyOneStepBelowTheFloor()
        {
            Assert.That(BuildingCutawayRules.StoreyAt(Floors, 2.7f, 1), Is.EqualTo(1), "on the top step");
            Assert.That(BuildingCutawayRules.StoreyAt(Floors, 3f - BuildingCutawayRules.StoreyLeaveMargin, 1), Is.EqualTo(1));
            Assert.That(BuildingCutawayRules.StoreyAt(Floors, 2.6f, 1), Is.EqualTo(0));
            Assert.That(BuildingCutawayRules.StoreyAt(Floors, 2.7f, 0), Is.EqualTo(0), "the same height on the way up");
            Assert.That(BuildingCutawayRules.StoreyAt(Floors, 5.7f, 2), Is.EqualTo(2));
            Assert.That(BuildingCutawayRules.StoreyAt(Floors, 5.7f, 1), Is.EqualTo(1));
        }

        [Test]
        public void AnOuterWallFacesTheCameraWhileTheCameraIsOutsideItsFaceBeyondTheMargin()
        {
            Assert.That(North(new Vector3(0f, 8f, 12f), false), Is.True, "the camera outside");
            Assert.That(North(new Vector3(0f, 8f, 0f), false), Is.False, "the camera inside");
            Assert.That(North(new Vector3(30f, 8f, 4.5f), false), Is.True, "far along the face, outside it");

            var withinMargin = new Vector3(0f, 8f, NorthFace.z + (BuildingCutawayRules.CameraSideMargin * 0.5f));
            Assert.That(North(withinMargin, false), Is.False, "within the margin of a standing wall");
            Assert.That(North(withinMargin, true), Is.True, "a cut wall stays cut up to its face");
            var beyondMargin = new Vector3(0f, 8f, NorthFace.z + (BuildingCutawayRules.CameraSideMargin * 1.5f));
            Assert.That(North(beyondMargin, false), Is.True);
            Assert.That(North(new Vector3(0f, 8f, NorthFace.z - 0.01f), true), Is.False, "back behind the face");
        }

        [Test]
        public void ACharacterIsConcealedOverTheFootprintOfAHiddenStoreyFromJustBelowItsFloor()
        {
            Assert.That(BuildingCutawayRules.Conceals(Storeys, 1, new Vector3(2f, 3f, 0f)), Is.True, "on the terrace");
            Assert.That(BuildingCutawayRules.Conceals(Storeys, 1, new Vector3(2f, 3f - BuildingCutawayRules.ConcealMargin + 0.001f, 0f)), Is.True);
            Assert.That(BuildingCutawayRules.Conceals(Storeys, 1, new Vector3(2f, 3f - BuildingCutawayRules.ConcealMargin - 0.01f, 0f)), Is.False);
            Assert.That(BuildingCutawayRules.Conceals(Storeys, 1, new Vector3(5.1f, 4f, 0f)), Is.False, "outside the footprint");
            Assert.That(BuildingCutawayRules.Conceals(Storeys, 1, new Vector3(-2f, 6.5f, 0f)), Is.True, "on the hidden roof");

            // Only the roof is hidden: the terrace beside it is not covered by it.
            Assert.That(BuildingCutawayRules.Conceals(Storeys, 2, new Vector3(-2f, 6.2f, 0f)), Is.True);
            Assert.That(BuildingCutawayRules.Conceals(Storeys, 2, new Vector3(2f, 6.2f, 0f)), Is.False, "beside the roof");
            Assert.That(BuildingCutawayRules.Conceals(Storeys, 3, new Vector3(-2f, 6.2f, 0f)), Is.False, "nothing hidden");
            Assert.That(BuildingCutawayRules.Conceals(Storeys, -1, new Vector3(-2f, 6.2f, 0f)), Is.False);
        }

        private static bool Inside(Vector3 position)
        {
            var level = BuildingCutawayRules.StoreyAt(Floors, position.y, -1);
            return BuildingCutawayRules.IsInside(Storeys, level, position);
        }

        // The north outer wall, whose outer face lies at z 4.
        private static bool North(Vector3 camera, bool wasCut)
        {
            return BuildingCutawayRules.IsOuterWallFacingCamera(NorthFace, Vector3.forward, camera, wasCut);
        }

        // Two triangles over the rectangle between the corners, in the local XZ plane.
        private static Vector2[] Rectangle(float minX, float minZ, float maxX, float maxZ)
        {
            return new[]
            {
                new Vector2(minX, minZ), new Vector2(maxX, minZ), new Vector2(maxX, maxZ),
                new Vector2(minX, minZ), new Vector2(maxX, maxZ), new Vector2(minX, maxZ)
            };
        }
    }
}
