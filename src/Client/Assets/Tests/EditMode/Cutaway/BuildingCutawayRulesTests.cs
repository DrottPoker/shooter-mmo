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
        // The feet height below the upper floor at 3 m from which the upper storey shows on the
        // way up, and the lowest height down to which it keeps showing.
        private const float SeeOver = 3f - BuildingCutawayRules.StoreySeeOverHeight;
        private const float KeepSeeingOver = SeeOver - BuildingCutawayRules.StoreySeeOverLeaveMargin;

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

        private static readonly float[] TallFloors = { 0f, 3f, 6f, 9f };

        // Three storeys and a roof: the ground and first storeys cover 10 by 8 m, the second
        // storey and the roof only the west half.
        private static readonly BuildingCutawayStorey[] TallStoreys =
        {
            new BuildingCutawayStorey(null, 0f, Rectangle(-5f, -4f, 5f, 4f), null),
            new BuildingCutawayStorey(null, 3f, Rectangle(-5f, -4f, 5f, 4f), null),
            new BuildingCutawayStorey(null, 6f, Rectangle(-5f, -4f, 0f, 4f), null),
            new BuildingCutawayStorey(null, 9f, Rectangle(-5f, -4f, 0f, 4f), null)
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
        public void AFootprintIsAsFarAsItsNearestEdgeOrCornerAndZeroWhereItCovers()
        {
            var square = Rectangle(0f, 0f, 2f, 2f);
            Assert.That(BuildingCutawayRules.FootprintDistance(square, new Vector2(1f, 1f)), Is.EqualTo(0f), "inside");
            Assert.That(BuildingCutawayRules.FootprintDistance(square, new Vector2(2f, 1f)), Is.EqualTo(0f), "on an edge");
            Assert.That(BuildingCutawayRules.FootprintDistance(square, new Vector2(5f, 1f)), Is.EqualTo(3f).Within(0.00001f), "beside an edge");
            Assert.That(BuildingCutawayRules.FootprintDistance(square, new Vector2(5f, 6f)), Is.EqualTo(5f).Within(0.00001f), "beyond a corner");
            Assert.That(BuildingCutawayRules.FootprintDistance(new Vector2[0], Vector2.zero), Is.EqualTo(float.PositiveInfinity), "no triangle");

            // An L of a 4 by 2 m bar and a 2 by 2 m bar on its west half: the distance is to the
            // nearest triangle.
            var l = new[]
            {
                new Vector2(0f, 0f), new Vector2(4f, 0f), new Vector2(0f, 2f),
                new Vector2(4f, 0f), new Vector2(4f, 2f), new Vector2(0f, 2f),
                new Vector2(0f, 2f), new Vector2(2f, 2f), new Vector2(0f, 4f),
                new Vector2(2f, 2f), new Vector2(2f, 4f), new Vector2(0f, 4f)
            };
            Assert.That(BuildingCutawayRules.FootprintDistance(l, new Vector2(3f, 2.5f)), Is.EqualTo(0.5f).Within(0.00001f), "in the notch");
            Assert.That(BuildingCutawayRules.FootprintDistance(l, new Vector2(5f, 3f)), Is.EqualTo(Mathf.Sqrt(2f)).Within(0.00001f), "beyond the long bar's corner");
            Assert.That(BuildingCutawayRules.FootprintDistance(l, new Vector2(1f, 5f)), Is.EqualTo(1f).Within(0.00001f), "beyond the short bar");
        }

        [Test]
        public void ABuildingIsNearFromTheApproachDistanceAndStaysNearToTheLeaveDistance()
        {
            // The upper storey's footprint ends at x 5.
            Assert.That(Near(new Vector3(8f, 0f, 0f), false), Is.True, "at the approach distance");
            Assert.That(Near(new Vector3(8.01f, 0f, 0f), false), Is.False, "just beyond it");
            Assert.That(Near(new Vector3(9f, 0f, 0f), true), Is.True, "an open building at the leave distance");
            Assert.That(Near(new Vector3(9.01f, 0f, 0f), true), Is.False, "an open building just beyond it");
            Assert.That(Near(new Vector3(2f, 0f, 0f), false), Is.True, "inside");
        }

        [Test]
        public void OnlyTheStoreysAboveTheCharactersLevelMakeABuildingNear()
        {
            Assert.That(Near(new Vector3(2f, -0.3f, 0f), false), Is.True, "a step below the ground floor");
            Assert.That(Near(new Vector3(2f, -0.4f, 0f), false), Is.False, "below the lowest floor");
            Assert.That(Near(new Vector3(-2f, 6f, 0f), false), Is.False, "on the roof");
            Assert.That(Near(new Vector3(-6f, 7f, 0f), false), Is.False, "beside the roof, level with it");

            // On the roof terrace the upper storey's own footprint does not count; the roof beside
            // it, whose footprint ends at x 0, does.
            Assert.That(Near(new Vector3(2f, 3f, 0f), false), Is.True, "2 m from the roof");
            Assert.That(Near(new Vector3(4.5f, 3f, 0f), false), Is.False, "4.5 m from the roof");
            Assert.That(Near(new Vector3(4.5f, 3f, 0f), true), Is.False, "4.5 m from the roof, open before");
        }

        [Test]
        public void OnTheWayUpTheStoreyAboveShowsFromTheSeeOverHeightUntilTheCharacterStandsOnIt()
        {
            var level = Level(0f, BuildingCutawayLevel.None);
            AssertLevel(level, 0, 0, false, "on the ground floor");
            level = Level(SeeOver - 0.01f, level);
            AssertLevel(level, 0, 0, false, "just below the see-over height");
            level = Level(SeeOver, level);
            AssertLevel(level, 0, 1, false, "at the see-over height");
            level = Level(2.5f, level);
            AssertLevel(level, 0, 1, false, "higher on the stairs");
            level = Level(3f - BuildingCutawayRules.StoreyEnterMargin, level);
            AssertLevel(level, 1, 1, false, "arrived on the upper floor");
        }

        [Test]
        public void AStoreyThatShowsEarlyKeepsShowingDownToTheLeaveMargin()
        {
            var level = Level(SeeOver, new BuildingCutawayLevel(0, 0, false));
            AssertLevel(level, 0, 1, false, "at the see-over height");
            level = Level(KeepSeeingOver, level);
            AssertLevel(level, 0, 1, false, "down to the leave margin");
            level = Level(KeepSeeingOver - 0.01f, level);
            AssertLevel(level, 0, 0, false, "below it");
            level = Level(KeepSeeingOver, level);
            AssertLevel(level, 0, 0, false, "back at the leave margin from below");
        }

        [Test]
        public void OnTheWayDownTheStoreyAboveHidesOneStepBelowItsFloorAndStaysHidden()
        {
            var level = Level(3f, new BuildingCutawayLevel(1, 1, false));
            AssertLevel(level, 1, 1, false, "on the upper floor");
            level = Level(3f - BuildingCutawayRules.StoreyLeaveMargin, level);
            AssertLevel(level, 1, 1, false, "on the top step");
            level = Level(2.6f, level);
            AssertLevel(level, 0, 0, true, "one step below the floor");
            foreach (var height in new[] { 2f, SeeOver, KeepSeeingOver })
            {
                level = Level(height, level);
                AssertLevel(level, 0, 0, true, "further down at " + height);
            }

            level = Level(KeepSeeingOver - 0.01f, level);
            AssertLevel(level, 0, 0, false, "below the range");
            level = Level(SeeOver, level);
            AssertLevel(level, 0, 1, false, "climbing again from below the range");
        }

        [Test]
        public void ACharacterThatTurnsAroundOnTheWayDownGetsTheStoreyBackOnlyOnItsFloor()
        {
            var level = Level(3f, new BuildingCutawayLevel(1, 1, false));
            level = Level(2f, level);
            AssertLevel(level, 0, 0, true, "came down");
            foreach (var height in new[] { 2.5f, 2.9f })
            {
                level = Level(height, level);
                AssertLevel(level, 0, 0, true, "climbing again at " + height);
            }

            level = Level(3f - BuildingCutawayRules.StoreyEnterMargin, level);
            AssertLevel(level, 1, 1, false, "back on the upper floor");
        }

        [Test]
        public void WithoutAPreviousLevelACharacterInTheRangeGetsTheStoreyAboveEarly()
        {
            AssertLevel(Level(SeeOver + 0.1f, BuildingCutawayLevel.None), 0, 1, false, "within the see-over height");
            AssertLevel(Level(KeepSeeingOver + 0.05f, BuildingCutawayLevel.None), 0, 0, false, "only in the leave margin");
        }

        [Test]
        public void NothingShowsEarlyOutsideTheStoreyAboveOrForTheRoof()
        {
            var ground = new BuildingCutawayLevel(0, 0, false);
            AssertLevel(Level(2f, ground, 5.5f), 0, 0, false, "beside the upper storey's footprint");
            AssertLevel(Level(2f, ground, 5f), 0, 1, false, "on its edge");

            var upper = new BuildingCutawayLevel(1, 1, false);
            AssertLevel(Level(4.5f, upper, -2f), 1, 1, false, "the roof's see-over height");
            AssertLevel(Level(5.9f, upper, -2f), 1, 1, false, "the roof's top step");
        }

        [Test]
        public void InABuildingOfThreeStoreysOnlyTheNextStoreyShowsEarly()
        {
            var ground = new BuildingCutawayLevel(0, 0, false);
            AssertLevel(TallLevel(new Vector3(-2f, SeeOver, 0f), ground), 0, 1, false, "the first storey from the ground");

            var first = new BuildingCutawayLevel(1, 1, false);
            AssertLevel(TallLevel(new Vector3(-2f, 4.5f, 0f), first), 1, 2, false, "the second storey from the first");
            AssertLevel(TallLevel(new Vector3(2f, 5f, 0f), first), 1, 1, false, "outside the second storey's footprint");

            var second = new BuildingCutawayLevel(2, 2, false);
            AssertLevel(TallLevel(new Vector3(-2f, 7.5f, 0f), second), 2, 2, false, "never the roof");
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

        private static bool Near(Vector3 position, bool wasOpen)
        {
            var level = BuildingCutawayRules.StoreyAt(Floors, position.y, -1);
            return BuildingCutawayRules.IsNear(Storeys, level, position, wasOpen);
        }

        // The level at the height, at x on the line z 0, after the previous level.
        private static BuildingCutawayLevel Level(float height, BuildingCutawayLevel previous, float x = 2f)
        {
            return BuildingCutawayRules.LevelAt(Floors, Storeys, new Vector3(x, height, 0f), previous);
        }

        private static BuildingCutawayLevel TallLevel(Vector3 position, BuildingCutawayLevel previous)
        {
            return BuildingCutawayRules.LevelAt(TallFloors, TallStoreys, position, previous);
        }

        private static void AssertLevel(BuildingCutawayLevel level, int standing, int shown, bool cameDown, string message)
        {
            Assert.That(level.Standing, Is.EqualTo(standing), message + ": standing");
            Assert.That(level.Shown, Is.EqualTo(shown), message + ": shown");
            Assert.That(level.CameDown, Is.EqualTo(cameDown), message + ": came down");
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
