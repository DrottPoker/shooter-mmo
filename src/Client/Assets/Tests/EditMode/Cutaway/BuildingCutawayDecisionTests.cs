using Mmorpg.Client.Gameplay;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The frame's decision of the building cutaway on the test building: which building opens,
    // the storey the character stands on, the storeys above it that are hidden, and the walls of
    // its storey that are cut for the camera's side.
    public sealed class BuildingCutawayDecisionTests
    {
        // East of the partition and clear of its doorway.
        private static readonly Vector3 GroundEast = new Vector3(2f, 0f, 0f);
        private static readonly Vector3 UpperEast = new Vector3(2f, CutawayTestBuilding.UpperFloor, 0f);
        private static readonly Vector3 Overhead = new Vector3(2f, 12f, 0f);
        private static readonly Vector3 South = new Vector3(2f, 8f, -12f);
        private static readonly Vector3 West = new Vector3(-12f, 8f, 0f);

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
        public void OutsideTheBuildingNothingIsHidden()
        {
            Assert.That(decision.Decide(new Vector3(0f, 0f, -10f), new Vector3(0f, 10f, -20f)), Is.False);
            Assert.That(decision.OpenBuilding, Is.Null);
            Assert.That(decision.PlayerStorey, Is.EqualTo(-1));
            Assert.That(decision.HidesAnything, Is.False);
            AssertHidden();
        }

        [Test]
        public void OnTheGroundStoreyWithTheCameraOverheadTheStoreysAboveAreHidden()
        {
            Assert.That(decision.Decide(GroundEast, Overhead), Is.True);
            Assert.That(decision.OpenBuilding, Is.SameAs(building.Building));
            Assert.That(decision.PlayerStorey, Is.EqualTo(0));
            Assert.That(decision.HidesAnything, Is.True);

            // The walls of the hidden storey go with it without being cut themselves.
            AssertHidden(building.Upper, building.Roof);
        }

        [Test]
        public void TheExteriorWallOnTheCamerasSideIsCut()
        {
            decision.Decide(GroundEast, South);
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundSouth"));
        }

        [Test]
        public void APartitionIsCutWhileTheCameraIsOnTheOtherSideOfIt()
        {
            decision.Decide(GroundEast, West);
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundWest"), building.CutRoot("GroundPartition"));

            Assert.That(decision.Decide(new Vector3(-2f, 0f, 0f), West), Is.True, "the character crossed the partition");
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundWest"));
        }

        [Test]
        public void OnTheUpperStoreyOnlyTheRoofIsHiddenAndOnlyItsWallsAreCut()
        {
            decision.Decide(UpperEast, new Vector3(2f, 15f, -12f));
            Assert.That(decision.PlayerStorey, Is.EqualTo(1));
            AssertHidden(building.Roof, building.CutRoot("UpperSouth"));
        }

        [Test]
        public void OnTheWayDownTheCharacterKeepsItsStoreyOneStepBelowTheFloor()
        {
            decision.Decide(UpperEast, Overhead);
            Assert.That(decision.PlayerStorey, Is.EqualTo(1));

            decision.Decide(UpperEast + (Vector3.down * 0.3f), Overhead);
            Assert.That(decision.PlayerStorey, Is.EqualTo(1), "on the top step");
            AssertHidden(building.Roof);

            Assert.That(decision.Decide(UpperEast + (Vector3.down * 0.4f), Overhead), Is.True);
            Assert.That(decision.PlayerStorey, Is.EqualTo(0));
            AssertHidden(building.Upper, building.Roof);

            decision.Decide(UpperEast + (Vector3.down * 0.3f), Overhead);
            Assert.That(decision.PlayerStorey, Is.EqualTo(0), "the same step on the way up");
        }

        [Test]
        public void ACharacterThatEntersAgainStartsFromNoStorey()
        {
            decision.Decide(UpperEast, Overhead);
            decision.Decide(new Vector3(0f, 0f, -10f), Overhead);
            Assert.That(decision.OpenBuilding, Is.Null);

            decision.Decide(UpperEast + (Vector3.down * 0.3f), Overhead);
            Assert.That(decision.PlayerStorey, Is.EqualTo(0));
        }

        [Test]
        public void ACutWallStaysCutUntilTheCameraIsBackInsideItsPlane()
        {
            decision.Decide(GroundEast, South);
            // Half the camera side margin outside the south wall's plane at z -3.9.
            var justOutside = new Vector3(2f, 8f, -3.95f);
            Assert.That(decision.Decide(GroundEast, justOutside), Is.False, "within the margin of the cut wall");
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundSouth"));

            Assert.That(decision.Decide(GroundEast, Overhead), Is.True);
            Assert.That(decision.Decide(GroundEast, justOutside), Is.False, "within the margin of an uncut wall");
            AssertHidden(building.Upper, building.Roof);
        }

        [Test]
        public void TheSameFrameAgainChangesNothing()
        {
            Assert.That(decision.Decide(GroundEast, South), Is.True);
            Assert.That(decision.Decide(GroundEast, South), Is.False);
            Assert.That(decision.Decide(GroundEast + new Vector3(0.5f, 0f, 0.5f), South), Is.False);
        }

        [Test]
        public void ClearingShowsEverything()
        {
            decision.Decide(GroundEast, South);
            Assert.That(decision.Clear(), Is.True);
            Assert.That(decision.OpenBuilding, Is.Null);
            Assert.That(decision.PlayerStorey, Is.EqualTo(-1));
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

            Assert.That(decision.Decide(GroundEast, South), Is.False, "the local position in the world is outside");
            decision.Decide(building.World(GroundEast), building.World(South));
            Assert.That(decision.PlayerStorey, Is.EqualTo(0));
            AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundSouth"));
        }

        [Test]
        public void OnlyTheBuildingTheCharacterStandsInOpens()
        {
            using (var other = new CutawayTestBuilding(new Vector3(40f, 0f, 0f), Quaternion.identity))
            {
                decision = new BuildingCutawayDecision(new[] { other.Building, building.Building });

                decision.Decide(GroundEast, South);
                Assert.That(decision.OpenBuilding, Is.SameAs(building.Building));
                AssertHidden(building.Upper, building.Roof, building.CutRoot("GroundSouth"));

                decision.Decide(other.World(GroundEast), other.World(South));
                Assert.That(decision.OpenBuilding, Is.SameAs(other.Building));
                AssertHidden(other.Upper, other.Roof, other.CutRoot("GroundSouth"));
            }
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
