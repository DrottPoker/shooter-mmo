using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The frame's decision of the building cutaway on the rectangular test building: which
    // buildings open, for the character in them or near them or in the camera's way, the highest
    // storey that shows, early only while it would not cover the character, the storeys above it
    // that are hidden, and the walls that are cut, outer walls that face the camera and walls
    // between the character and the camera.
    // CutawayKeepTests covers a building that is not rectangular.
    public sealed class BuildingCutawayDecisionTests
    {
        // East of the partition and clear of its doorway.
        private static readonly Vector3 GroundEast = new Vector3(2f, 0f, 0f);
        private static readonly Vector3 UpperEast = new Vector3(2f, CutawayTestBuilding.UpperFloor, 0f);

        // A metre below the upper floor, where the upper storey shows early: the camera's focus
        // is 0.45 m above the floor slab.
        private static readonly Vector3 OnTheStair = new Vector3(2f, CutawayTestBuilding.UpperFloor - 1f, 0f);

        // At the see-over height, under the stair opening that UseFloorWithAnOpening makes.
        private static readonly Vector3 UnderTheOpening =
            new Vector3(2f, CutawayTestBuilding.UpperFloor - BuildingCutawayRules.StoreySeeOverHeight, 0f);
        private static readonly Vector3 Overhead = new Vector3(2f, 12f, 0f);
        private static readonly Vector3 South = new Vector3(2f, 8f, -12f);
        private static readonly Vector3 West = new Vector3(-12f, 8f, 0f);

        // Low to the north, so that from OnTheStair the line to the camera crosses z 2 at about
        // y 3.96, through the railing that AddRailing adds.
        private static readonly Vector3 North = new Vector3(2f, 6f, 10f);

        // Outside, 5 m west of the west wall and so beyond the approach distances, with the
        // camera 15 m away at a pitch of 40 degrees, either over the building or away from it.
        private static readonly Vector3 OutsideWest = new Vector3(-10f, 0f, 0f);
        private static readonly Vector3 OverTheBuilding = new Vector3(1.5f, 11.1f, 0f);
        private static readonly Vector3 AwayFromTheBuilding = new Vector3(-21.5f, 11.1f, 0f);

        // The camera 12 m behind a character that walks east toward the building, at a pitch of
        // 40 degrees.
        private static readonly Vector3 BehindTheCharacter = new Vector3(-9.2f, 9.2f, 0f);

        private static readonly string[] GroundWalls =
            { "GroundNorth", "GroundSouth", "GroundEast", "GroundWest", "GroundPartition" };

        private static readonly string[] UpperWalls = { "UpperNorth", "UpperSouth", "UpperEast", "UpperWest" };

        private CutawayTestBuilding building;
        private BuildingCutawayDecision decision;
        private Mesh floorMesh;

        [SetUp]
        public void SetUp()
        {
            building = new CutawayTestBuilding();
            decision = new BuildingCutawayDecision(new[] { building.Building });
        }

        [TearDown]
        public void TearDown()
        {
            building.Dispose();
            if (floorMesh != null)
            {
                Object.DestroyImmediate(floorMesh);
            }
        }

        [Test]
        public void ThePartsAreEveryStoreyFollowedByItsWalls()
        {
            Assert.That(decision.BuildingCount, Is.EqualTo(1));
            Assert.That(decision.BuildingAt(0), Is.SameAs(building.Building));
            Assert.That(decision.PartCount, Is.EqualTo(3 + GroundWalls.Length + UpperWalls.Length));
            Assert.That(decision.PartRoot(0), Is.SameAs(building.Ground));
            Assert.That(decision.ParentOf(0), Is.EqualTo(-1));
            Assert.That(decision.PartRoot(1), Is.SameAs(building.CutRoot("GroundNorth")));
            Assert.That(decision.ParentOf(1), Is.EqualTo(0));
            var upper = decision.IndexOf(building.Upper);
            Assert.That(upper, Is.EqualTo(1 + GroundWalls.Length));
            Assert.That(decision.ParentOf(decision.IndexOf(building.CutRoot("UpperWest"))), Is.EqualTo(upper));
            Assert.That(decision.IndexOf(building.Roof), Is.EqualTo(decision.PartCount - 1));
            Assert.That(decision.IndexOf(building.Root.transform), Is.EqualTo(-1));
        }

        [Test]
        public void OutsideTheBuildingWithTheCameraAwayFromItNothingIsHidden()
        {
            Assert.That(Decide(new Vector3(0f, 0f, -10f), new Vector3(0f, 10f, -20f)), Is.False);
            Assert.That(decision.IsOpen(0), Is.False);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(-1));
            Assert.That(decision.HidesAnything, Is.False);
            AssertHidden();
        }

        [Test]
        public void OnTheGroundStoreyWithTheCameraOverheadTheStoreysAboveAreHidden()
        {
            Assert.That(Decide(GroundEast, Overhead), Is.True);
            Assert.That(decision.IsOpen(0), Is.True);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0));
            Assert.That(decision.HidesAnything, Is.True);

            // The walls of the hidden storey go with it without being cut themselves.
            AssertHidden(building.Upper, building.Roof);
        }

        [Test]
        public void TheOuterWallOnTheCamerasSideIsCut()
        {
            Decide(GroundEast, South);
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundSouth"));
        }

        [Test]
        public void APartitionIsCutWhileTheCameraIsOnTheOtherSideOfIt()
        {
            Decide(GroundEast, West);
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundWest"), building.CutRoot("GroundPartition"));

            Assert.That(Decide(new Vector3(-2f, 0f, 0f), West), Is.True, "the character crossed the partition");
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundWest"));
        }

        [Test]
        public void OnTheUpperStoreyOnlyTheRoofIsHiddenAndOnlyItsWallsAreCut()
        {
            Decide(UpperEast, new Vector3(2f, 15f, -12f));
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1));
            AssertHidden(building.Roof, building.CutRoot("UpperSouth"));
        }

        [Test]
        public void OnTheWayDownTheCharacterKeepsItsStoreyOneStepBelowTheFloor()
        {
            Decide(UpperEast, Overhead);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1));

            Decide(UpperEast + (Vector3.down * 0.3f), Overhead);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1), "on the top step");
            AssertHidden(building.Roof);

            Assert.That(Decide(UpperEast + (Vector3.down * 0.4f), Overhead), Is.True);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0));
            AssertHidden(building.Upper, building.Roof);

            Decide(UpperEast + (Vector3.down * 0.3f), Overhead);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0), "the same step on the way up");
        }

        // On the top step a character that enters again stands on the ground storey, not on the
        // upper storey it left, and sees over the upper floor: both storeys show and the walls of
        // both that face the camera are cut.
        [Test]
        public void ACharacterThatEntersAgainStartsFromNoStorey()
        {
            Decide(UpperEast, Overhead);
            Decide(new Vector3(0f, 0f, -10f), Overhead);
            Assert.That(decision.IsOpen(0), Is.False);

            Decide(UpperEast + (Vector3.down * 0.3f), South);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1));
            AssertHidden(building.Roof, building.CutRoot("GroundSouth"), building.CutRoot("UpperSouth"));
        }

        // The camera follows 12 m behind a character that walks east toward the west wall and
        // then back west.
        [Test]
        public void ACharacterThatComesCloseOpensTheBuildingUntilItIsFartherThanTheLeaveDistance()
        {
            Assert.That(Approach(-5f - BuildingCutawayRules.ApproachDistance - 0.01f), Is.False, "just beyond the approach distance");
            Assert.That(decision.IsOpen(0), Is.False);

            Assert.That(Approach(-5f - BuildingCutawayRules.ApproachDistance), Is.True, "at the approach distance");
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0));
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundWest"));

            Assert.That(Approach(-8.5f), Is.False, "3.5 m away on the way out");
            Assert.That(decision.IsOpen(0), Is.True);
            Assert.That(Approach(-5f - BuildingCutawayRules.ApproachLeaveDistance), Is.False, "at the leave distance");
            Assert.That(decision.IsOpen(0), Is.True);

            Assert.That(Approach(-5f - BuildingCutawayRules.ApproachLeaveDistance - 0.01f), Is.True, "just beyond the leave distance");
            Assert.That(decision.IsOpen(0), Is.False);
            AssertHidden();
            Approach(-8.5f);
            Assert.That(decision.IsOpen(0), Is.False, "3.5 m away on the way back in");
        }

        // Under the upper storey with the camera to the south. At StoreySeeOverHeight below the
        // upper floor the camera's focus is still in the floor slab, so the floor would cover the
        // character and the upper storey stays hidden. A metre below the floor the focus is
        // 0.45 m above the slab and the line to the camera rises away from it: the upper storey
        // shows, and the south walls of both storeys are cut while it shows.
        [Test]
        public void OnTheStairsTheUpperStoreyShowsOnceTheCharacterSeesOverItsFloor()
        {
            Decide(GroundEast, South);
            Decide(new Vector3(2f, CutawayTestBuilding.UpperFloor - BuildingCutawayRules.StoreySeeOverHeight - 0.01f, 0f), South);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0), "just below the see-over height");
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundSouth"));

            Assert.That(Decide(new Vector3(2f, CutawayTestBuilding.UpperFloor - BuildingCutawayRules.StoreySeeOverHeight, 0f), South), Is.False);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0), "at the see-over height with the focus in the floor slab");

            Assert.That(Decide(OnTheStair, South), Is.True);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1), "a metre below the upper floor");
            AssertHidden(building.Roof, building.CutRoot("GroundSouth"), building.CutRoot("UpperSouth"));

            Decide(UpperEast, South);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1), "on the upper floor");
            AssertHidden(building.Roof, building.CutRoot("UpperSouth"));
        }

        [Test]
        public void OnTheStairsDownTheUpperStoreyHidesOneStepBelowItsFloorAndStaysHidden()
        {
            Decide(UpperEast, South);
            Decide(UpperEast + (Vector3.down * BuildingCutawayRules.StoreyLeaveMargin), South);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1), "on the top step");
            AssertHidden(building.Roof, building.CutRoot("UpperSouth"));

            foreach (var below in new[] { 0.4f, 1f, BuildingCutawayRules.StoreySeeOverHeight })
            {
                Decide(UpperEast + (Vector3.down * below), South);
                Assert.That(decision.StoreyOf(0), Is.EqualTo(0), below + " m below the upper floor");
                AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundSouth"));
            }
        }

        // A storey that shows early is over the head of a character still on the stair, so the
        // camera and the pointer pass it until the character stands on it. With the camera
        // straight overhead no wall is cut, so arriving on the floor changes only what passes.
        [Test]
        public void AStoreyThatShowsEarlyIsPassableUntilTheCharacterStandsOnIt()
        {
            Decide(GroundEast, Overhead);
            Decide(OnTheStair, Overhead);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1), "on the stair");
            AssertHidden(building.Roof);
            AssertPassable(building.Upper, building.Roof);

            // The decision reports a standing wall of the early storey as not passable itself;
            // the controller lets it pass with its storey.
            Assert.That(decision.IsPassable(decision.IndexOf(building.CutRoot("UpperNorth"))), Is.False);

            Assert.That(Decide(UpperEast, Overhead), Is.True, "arriving on the upper floor");
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1), "on the upper floor");
            AssertHidden(building.Roof);
            AssertPassable(building.Roof);
            Assert.That(Decide(UpperEast, Overhead), Is.False, "nothing changed");

            Decide(UpperEast, South);
            AssertHidden(building.Roof, building.CutRoot("UpperSouth"));
            AssertPassable(building.Roof, building.CutRoot("UpperSouth"));

            Assert.That(decision.Clear(), Is.True);
            AssertPassable();
        }

        // A railing of the upper storey lies 2 m north of a character on the stair. With the
        // camera low to the north the railing is on the line from the focus to the camera, so the
        // upper storey would cover the character: it stays hidden and the character keeps the
        // ground storey. With the camera to the south the line is clear and it shows early.
        // Turning back to the north hides it again in one frame and keeps it hidden.
        [Test]
        public void AStoreyThatWouldCoverTheCharacterDoesNotShowEarly()
        {
            AddRailing();
            Decide(GroundEast, North);
            Assert.That(Decide(OnTheStair, North), Is.False, "covered from the north");
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0));
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundNorth"));

            Assert.That(Decide(OnTheStair, South), Is.True, "clear from the south");
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1));
            AssertHidden(building.Roof, building.CutRoot("GroundSouth"), building.CutRoot("UpperSouth"));

            Assert.That(Decide(OnTheStair, North), Is.True, "turned to the north");
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0));
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundNorth"));
            Assert.That(Decide(OnTheStair, North), Is.False, "still to the north");
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0));
        }

        // The character on the stair walks east past the railing's east end at x 4, with the camera
        // low to the north, so the line from the focus to the camera passes the end's face at the
        // character's distance from it. Within StoreyCoverMargin the upper storey does not start
        // to show; once it shows, it stays shown down to StoreyCoverLeaveMargin.
        [Test]
        public void AStoreyThatShowsEarlyKeepsShowingWithinTheLeaveMarginOfItsCover()
        {
            AddRailing();
            Decide(GroundEast, North);
            Assert.That(DecideBesideTheRailing(0.25f), Is.False);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0), "0.25 m from the railing on the way out");

            Assert.That(DecideBesideTheRailing(0.4f), Is.True);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1), "0.4 m from the railing");

            Assert.That(DecideBesideTheRailing(0.25f), Is.False);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1), "0.25 m from the railing on the way back");

            Assert.That(DecideBesideTheRailing(0.1f), Is.True);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0), "0.1 m from the railing");
        }

        // A wall's cut part does not count as cover: with the camera low to the east, the line
        // from the focus to the camera runs through the upper east wall's cut part and above its
        // base, so the upper storey shows early and the wall is cut instead.
        [Test]
        public void AWallsCutPartOnTheLineDoesNotKeepAStoreyFromShowingEarly()
        {
            var east = new Vector3(14f, 9f, 0f);
            var wall = CutawayBox.FromCollider(building.ColliderOf("UpperEastWall"));
            Assert.That(wall.Touches(CutawayTestBuilding.Focus(OnTheStair), east, 0f), Is.True, "the line runs through the cut part");

            Decide(GroundEast, east);
            Assert.That(Decide(OnTheStair, east), Is.True);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1));
            AssertHidden(building.Roof, building.CutRoot("GroundEast"), building.CutRoot("UpperEast"));
        }

        // The upper floor is a mesh collider with a stair opening from (1, -1) to (3, 1), given
        // to the upper storey as collider triangles. From the see-over height under the opening
        // the line from the focus straight up passes through the opening, so the upper storey
        // shows early; 1.5 m north of the opening the line passes through the floor and it hides.
        [Test]
        public void AFloorsColliderTrianglesLetTheLineThroughItsStairOpening()
        {
            UseFloorWithAnOpening(true);
            Decide(GroundEast, Overhead);
            Assert.That(Decide(UnderTheOpening, UnderTheOpening + (Vector3.up * 12f)), Is.True);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1), "under the opening");
            AssertHidden(building.Roof);

            var underTheFloor = UnderTheOpening + new Vector3(0f, 0f, 2.5f);
            Assert.That(Decide(underTheFloor, underTheFloor + (Vector3.up * 12f)), Is.True);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0), "under the floor");
            AssertHidden(building.Upper, building.Roof);
        }

        // Without collider triangles a storey's mesh collider covers by the box of its mesh's
        // bounds, which fills the stair opening: the upper storey stays hidden under it.
        [Test]
        public void AMeshColliderWithoutTrianglesCoversByItsBounds()
        {
            UseFloorWithAnOpening(false);
            Decide(GroundEast, Overhead);
            Decide(UnderTheOpening, UnderTheOpening + (Vector3.up * 12f));
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0));
            AssertHidden(building.Upper, building.Roof);
        }

        // Half the camera side margin outside the south wall's outer face at z -4, beyond the
        // east end of the wall, so the line from the character to the camera passes the east wall
        // and not the south wall.
        [Test]
        public void ACutOuterWallStaysCutUntilTheCameraIsBackBehindItsFace()
        {
            var justOutside = new Vector3(7f, 8f, -4.05f);
            Decide(GroundEast, South);
            Decide(GroundEast, justOutside);
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundSouth"), building.CutRoot("GroundEast"));

            Decide(GroundEast, Overhead);
            Decide(GroundEast, justOutside);
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundEast"));
        }

        // The camera looks across the building from outside: the building opens above the
        // character's storey, the wall and the partition between them are cut, and the far wall,
        // beyond the camera, stands.
        [Test]
        public void ABuildingInTheCamerasWayOpensWithTheCharacterOutside()
        {
            Assert.That(Decide(OutsideWest, OverTheBuilding), Is.True);
            Assert.That(decision.IsOpen(0), Is.True);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0));
            Assert.That(decision.HidesAnything, Is.True);
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundWest"), building.CutRoot("GroundPartition"));
        }

        [Test]
        public void ABuildingOutOfTheCamerasWayStaysClosed()
        {
            Assert.That(Decide(OutsideWest, AwayFromTheBuilding), Is.False);
            Assert.That(decision.IsOpen(0), Is.False);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(-1));
            AssertHidden();
        }

        // The line passes 0.2 m beside the east edge of the roof slab, which overhangs the walls
        // by 0.2 m, and 0.4 m beside the walls.
        [Test]
        public void ALineWithinTheMarginOfTheRoofsOverhangOpensTheBuilding()
        {
            Assert.That(Decide(new Vector3(5.4f, 0f, -8f), new Vector3(5.4f, 9f, 6f)), Is.True);
            Assert.That(decision.IsOpen(0), Is.True);
            Assert.That(decision.IsHidden(decision.IndexOf(building.Roof)), Is.True);

            Assert.That(Decide(new Vector3(5.6f, 0f, -8f), new Vector3(5.6f, 9f, 6f)), Is.True, "0.4 m beside the roof");
            Assert.That(decision.IsOpen(0), Is.False);
            AssertHidden();
        }

        // A character stands against the east wall's outer face, its radius of 0.35 m from it,
        // and the camera looks along the wall from either end. The character is near, so the
        // building opens like a doll's house toward the camera: the east wall is cut because the
        // camera is beyond its outer face, with the end wall on the camera's side.
        [Test]
        public void ACharacterOutsideBesideAWallOpensTheBuildingAndTheWallIsCutForFacingTheCamera()
        {
            var besideTheWall = new Vector3(5.35f, 0f, 0f);
            Assert.That(Decide(besideTheWall, new Vector3(5.35f, 9.16f, -9.19f)), Is.True);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0));
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundEast"), building.CutRoot("GroundSouth"));
            Assert.That(Decide(besideTheWall, new Vector3(5.35f, 9.16f, 9.19f)), Is.True);
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundEast"), building.CutRoot("GroundNorth"));
        }

        // A character inside stands against the partition, its radius of 0.35 m from the
        // partition's face, and the camera looks along the partition from either end: the line
        // between them passes the partition by more than CameraPathMargin, so it stands.
        [Test]
        public void ACameraAlongAWallTheCharacterStandsBesideDoesNotCutIt()
        {
            var besideThePartition = new Vector3(0.45f, 0f, 0f);
            Decide(besideThePartition, new Vector3(0.45f, 9.16f, -9.19f));
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0));
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundSouth"));
            Decide(besideThePartition, new Vector3(0.45f, 9.16f, 9.19f));
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundNorth"));
        }

        [Test]
        public void TwoBuildingsInTheCamerasWayBothOpen()
        {
            using (var other = new CutawayTestBuilding(new Vector3(14f, 0f, 0f), Quaternion.identity))
            {
                decision = new BuildingCutawayDecision(new[] { building.Building, other.Building });

                Assert.That(Decide(OutsideWest, new Vector3(24f, 5f, 0f)), Is.True);
                for (var index = 0; index < 2; index++)
                {
                    Assert.That(decision.IsOpen(index), Is.True, decision.BuildingAt(index).name);
                    Assert.That(decision.StoreyOf(index), Is.EqualTo(0));
                }

                Assert.That(decision.IsHidden(decision.IndexOf(building.Roof)), Is.True);
                Assert.That(decision.IsHidden(decision.IndexOf(other.Roof)), Is.True);
            }
        }

        // The character stands on the upper floor of one building, and another, 3 m higher up,
        // stands in the camera's way: each opens above the storey the character is level with.
        [Test]
        public void TheBuildingTheCharacterStandsInAndOneInTheCamerasWayOpenEachWithItsStorey()
        {
            using (var other = new CutawayTestBuilding(new Vector3(0f, 3f, -14f), Quaternion.identity))
            {
                decision = new BuildingCutawayDecision(new[] { building.Building, other.Building });

                Assert.That(Decide(UpperEast, new Vector3(2f, 10f, -24f)), Is.True);
                Assert.That(decision.IsOpen(0) && decision.IsOpen(1), Is.True);
                Assert.That(decision.StoreyOf(0), Is.EqualTo(1));
                Assert.That(decision.StoreyOf(1), Is.EqualTo(0));
                AssertHidden(
                    building.Roof,
                    building.CutRoot("UpperSouth"),
                    other.Upper,
                    other.Roof,
                    other.CutRoot("GroundNorth"),
                    other.CutRoot("GroundSouth"));
            }
        }

        [Test]
        public void ABuildingThatClosesAndOpensAgainStartsFromNoStorey()
        {
            // Outside on a ledge at the upper floor's height, 5 m west of the building so only the
            // camera's way opens it, and then a step below it.
            var ledge = new Vector3(-10f, CutawayTestBuilding.UpperFloor, 0f);
            var over = new Vector3(1.2f, 7f, 0f);
            Decide(ledge, over);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1));
            Decide(ledge + (Vector3.down * 0.1f), over);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1), "kept on the way down");

            Decide(ledge + (Vector3.down * 0.1f), new Vector3(-21.2f, 7f, 0f));
            Assert.That(decision.IsOpen(0), Is.False);

            Decide(ledge + (Vector3.down * 0.1f), over);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0));
        }

        [Test]
        public void DecidingIsTrueExactlyWhenSomethingChanged()
        {
            Assert.That(Decide(OutsideWest, AwayFromTheBuilding), Is.False, "closed and closed");
            Assert.That(Decide(OutsideWest, OverTheBuilding), Is.True, "opened");
            Assert.That(Decide(OutsideWest, OverTheBuilding), Is.False, "the same frame");
            Assert.That(Decide(OutsideWest + new Vector3(0f, 0f, 0.5f), OverTheBuilding + new Vector3(0f, 0f, 0.5f)), Is.False, "moved a little");
            Assert.That(Decide(OutsideWest, AwayFromTheBuilding), Is.True, "closed");
            Assert.That(Decide(OutsideWest, AwayFromTheBuilding), Is.False);

            Assert.That(Decide(GroundEast, South), Is.True);
            Assert.That(Decide(GroundEast, South), Is.False);
            Assert.That(Decide(GroundEast + new Vector3(0.5f, 0f, 0.5f), South), Is.False);
        }

        [Test]
        public void ClearingClosesEveryBuildingAndShowsEverything()
        {
            Decide(GroundEast, South);
            Assert.That(decision.Clear(), Is.True);
            Assert.That(decision.IsOpen(0), Is.False);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(-1));
            Assert.That(decision.HidesAnything, Is.False);
            AssertHidden();
            Assert.That(decision.Clear(), Is.False);
        }

        [Test]
        public void AMovedAndTurnedBuildingDecidesInItsOwnSpace()
        {
            building.Dispose();
            building = new CutawayTestBuilding(new Vector3(100f, 5f, -40f), Quaternion.Euler(0f, 90f, 0f));
            decision = new BuildingCutawayDecision(new[] { building.Building });

            Assert.That(Decide(GroundEast, South), Is.False, "the local position in the world is outside");
            Decide(building.World(GroundEast), building.World(South));
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0));
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundSouth"));
        }

        [Test]
        public void ABuildingThatIsNeitherAroundTheCharacterNorInTheCamerasWayStaysClosed()
        {
            using (var other = new CutawayTestBuilding(new Vector3(40f, 0f, 0f), Quaternion.identity))
            {
                decision = new BuildingCutawayDecision(new[] { other.Building, building.Building });

                Decide(GroundEast, South);
                Assert.That(decision.IsOpen(0), Is.False);
                Assert.That(decision.IsOpen(1), Is.True);
                AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundSouth"));

                Decide(other.World(GroundEast), other.World(South));
                Assert.That(decision.IsOpen(0), Is.True);
                Assert.That(decision.IsOpen(1), Is.False);
                AssertHidden(other.Upper, other.Roof, other.CutRoot("GroundSouth"));
            }
        }

        // Decides a frame with the camera orbiting the character's pivot.
        private bool Decide(Vector3 character, Vector3 camera)
        {
            return decision.Decide(character, CutawayTestBuilding.Focus(character), camera);
        }

        // Decides a frame for a character on the ground west of the building, on the line z 0,
        // with the camera behind it.
        private bool Approach(float x)
        {
            var character = new Vector3(x, 0f, 0f);
            return Decide(character, character + BehindTheCharacter);
        }

        // Decides a frame for a character on the stair east of the railing's east end at x 4,
        // the distance from it, with the camera low to the north in the same plane.
        private bool DecideBesideTheRailing(float distance)
        {
            var character = new Vector3(4f + distance, OnTheStair.y, 0f);
            return Decide(character, new Vector3(character.x, North.y, North.z));
        }

        // Adds a railing of 1 m to the upper storey, along x from 0 to 4 at z 2, and decides from
        // the building with it.
        private void AddRailing()
        {
            var railing = GameObject.CreatePrimitive(PrimitiveType.Cube);
            railing.name = "UpperRailing";
            railing.transform.SetParent(building.Upper, false);
            railing.transform.localPosition = new Vector3(2f, CutawayTestBuilding.UpperFloor + 0.5f, 2f);
            railing.transform.localScale = new Vector3(4f, 1f, 0.1f);
            decision = new BuildingCutawayDecision(new[] { building.Building });
        }

        // Replaces the upper floor's box collider by a mesh collider at the floor's height over
        // the same rectangle without a stair opening from (1, -1) to (3, 1), gives the upper
        // storey the mesh's triangles as its collider triangles when asked, and decides from the
        // building with it.
        private void UseFloorWithAnOpening(bool withTriangles)
        {
            var points = new System.Collections.Generic.List<Vector3>();
            void Quad(float minX, float minZ, float maxX, float maxZ)
            {
                var y = CutawayTestBuilding.UpperFloor;
                points.Add(new Vector3(minX, y, minZ));
                points.Add(new Vector3(minX, y, maxZ));
                points.Add(new Vector3(maxX, y, maxZ));
                points.Add(new Vector3(minX, y, minZ));
                points.Add(new Vector3(maxX, y, maxZ));
                points.Add(new Vector3(maxX, y, minZ));
            }

            Quad(-5f, -4f, 5f, -1f);
            Quad(-5f, 1f, 5f, 4f);
            Quad(-5f, -1f, 1f, 1f);
            Quad(3f, -1f, 5f, 1f);
            var triangles = points.ToArray();
            var indices = new int[triangles.Length];
            for (var index = 0; index < indices.Length; index++)
            {
                indices[index] = index;
            }

            floorMesh = new Mesh { name = "UpperFloorWithAnOpening", vertices = triangles, triangles = indices };
            var floor = new GameObject("UpperFloorMesh");
            floor.transform.SetParent(building.Upper, false);
            floor.AddComponent<MeshCollider>().sharedMesh = floorMesh;
            building.ColliderOf("UpperFloor").enabled = false;
            if (withTriangles)
            {
                var storeys = building.Building.Storeys;
                var upper = storeys[1];
                storeys[1] = new BuildingCutawayStorey(upper.Root, upper.FloorHeight, upper.Footprint, upper.Walls, triangles);
                building.Building.Configure(storeys);
            }

            decision = new BuildingCutawayDecision(new[] { building.Building });
        }

        // Exactly the parts with these roots are hidden by the decision itself.
        private void AssertHidden(params Transform[] roots)
        {
            for (var part = 0; part < decision.PartCount; part++)
            {
                var root = decision.PartRoot(part);
                Assert.That(decision.IsHidden(part), Is.EqualTo(System.Array.IndexOf(roots, root) >= 0), root.name);
            }
        }

        // Exactly the parts with these roots are passable by the decision itself.
        private void AssertPassable(params Transform[] roots)
        {
            for (var part = 0; part < decision.PartCount; part++)
            {
                var root = decision.PartRoot(part);
                Assert.That(decision.IsPassable(part), Is.EqualTo(System.Array.IndexOf(roots, root) >= 0), root.name);
            }
        }
    }
}
