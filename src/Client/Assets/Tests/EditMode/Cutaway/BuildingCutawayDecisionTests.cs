using Mmorpg.Client.Gameplay;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The frame's decision of the building cutaway on the test building: which buildings open,
    // for the character in them or in the camera's way, the storey the character is level with,
    // the storeys above it that are hidden, and the walls of its storey that are cut for the
    // camera's side.
    public sealed class BuildingCutawayDecisionTests
    {
        // East of the partition and clear of its doorway.
        private static readonly Vector3 GroundEast = new Vector3(2f, 0f, 0f);
        private static readonly Vector3 UpperEast = new Vector3(2f, CutawayTestBuilding.UpperFloor, 0f);
        private static readonly Vector3 Overhead = new Vector3(2f, 12f, 0f);
        private static readonly Vector3 South = new Vector3(2f, 8f, -12f);
        private static readonly Vector3 West = new Vector3(-12f, 8f, 0f);

        // Outside, 3 m west of the west wall, with the camera 12 m away at a pitch of 40 degrees,
        // either over the building or away from it.
        private static readonly Vector3 OutsideWest = new Vector3(-8f, 0f, 0f);
        private static readonly Vector3 OverTheBuilding = new Vector3(1.2f, 9.2f, 0f);
        private static readonly Vector3 AwayFromTheBuilding = new Vector3(-17.2f, 9.2f, 0f);

        private static readonly string[] GroundWalls =
            { "GroundNorth", "GroundSouth", "GroundEast", "GroundWest", "GroundPartition" };

        private static readonly string[] UpperWalls = { "UpperNorth", "UpperSouth", "UpperEast", "UpperWest" };

        private CutawayTestBuilding building;
        private BuildingCutawayDecision decision;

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

        [Test]
        public void ACharacterThatEntersAgainStartsFromNoStorey()
        {
            Decide(UpperEast, Overhead);
            Decide(new Vector3(0f, 0f, -10f), Overhead);
            Assert.That(decision.IsOpen(0), Is.False);

            Decide(UpperEast + (Vector3.down * 0.3f), Overhead);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(0));
        }

        [Test]
        public void ACutWallStaysCutUntilTheCameraIsBackInsideItsPlane()
        {
            Decide(GroundEast, South);
            // Half the camera side margin outside the south wall's plane at z -3.9.
            var justOutside = new Vector3(2f, 8f, -3.95f);
            Assert.That(Decide(GroundEast, justOutside), Is.False, "within the margin of the cut wall");
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundSouth"));

            Assert.That(Decide(GroundEast, Overhead), Is.True);
            Assert.That(Decide(GroundEast, justOutside), Is.False, "within the margin of an uncut wall");
            AssertHidden(building.Upper, building.Roof);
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
        // and the camera looks along the wall from either end.
        [Test]
        public void ACameraAlongAWallTheCharacterStandsBesideKeepsTheBuildingClosed()
        {
            var besideTheWall = new Vector3(5.35f, 0f, 0f);
            Assert.That(Decide(besideTheWall, new Vector3(5.35f, 9.16f, -9.19f)), Is.False);
            Assert.That(decision.IsOpen(0), Is.False);
            Assert.That(Decide(besideTheWall, new Vector3(5.35f, 9.16f, 9.19f)), Is.False);
            Assert.That(decision.IsOpen(0), Is.False);
            AssertHidden();
        }

        // The character stands outside on a ledge at the upper floor's height, south of the
        // building and 0.7 m west of the west wall's plane. The camera looks north along the
        // wall and wants to be inside the wall's thickness, on the character's side of its
        // plane, so only the line through the wall's cut part cuts it. The same line 0.4 m
        // farther west passes the cut part beyond the margin, and only the roof's overhang
        // keeps the building open.
        [Test]
        public void AWallWhoseCutPartStandsInTheCamerasWayIsCutWithTheCameraOnTheCharactersSide()
        {
            var nearCharacter = new Vector3(-5.6f, CutawayTestBuilding.UpperFloor, -8f);
            var nearCamera = new Vector3(-4.85f, 6.5f, 6f);
            var west = new Vector3(-0.4f, 0f, 0f);
            var upperWest = decision.IndexOf(building.CutRoot("UpperWest"));

            Decide(nearCharacter, nearCamera);
            Assert.That(decision.IsOpen(0), Is.True);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1));
            Assert.That(decision.IsHidden(upperWest), Is.True, "the line passes through the cut part");

            Assert.That(Decide(nearCharacter + west, nearCamera + west), Is.True);
            Assert.That(decision.IsOpen(0), Is.True, "the line passes within the margin of the roof's overhang");
            Assert.That(decision.IsHidden(upperWest), Is.False, "the line passes beyond the margin of the cut part");

            Assert.That(Decide(nearCharacter, nearCamera), Is.True);
            Assert.That(decision.IsHidden(upperWest), Is.True, "back in the way");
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
            // Outside on a ledge at the upper floor's height, and then a step below it.
            var ledge = new Vector3(-8f, CutawayTestBuilding.UpperFloor, 0f);
            var over = new Vector3(1.2f, 8f, 0f);
            Decide(ledge, over);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1));
            Decide(ledge + (Vector3.down * 0.1f), over);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1), "kept on the way down");

            Decide(ledge + (Vector3.down * 0.1f), new Vector3(-17.2f, 8f, 0f));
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

        // Exactly the parts with these roots are hidden by the decision itself.
        private void AssertHidden(params Transform[] roots)
        {
            for (var part = 0; part < decision.PartCount; part++)
            {
                var root = decision.PartRoot(part);
                Assert.That(decision.IsHidden(part), Is.EqualTo(System.Array.IndexOf(roots, root) >= 0), root.name);
            }
        }
    }
}
