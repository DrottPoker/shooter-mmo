using Mmorpg.Client.Worlds;
using Mmorpg.GameSimulation;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The decisions of the building cutaway on plain values in a building's local space: who is
    // inside, which storey a character stands on, which wall is cut, and who is concealed.
    public sealed class BuildingCutawayRulesTests
    {
        private static readonly float[] Floors = { 0f, 3f, 6f };

        private static readonly Bounds Interior = new Bounds(new Vector3(0f, 4f, 0f), new Vector3(10f, 8f, 8f));

        private static readonly Vector3 NorthPoint = new Vector3(0f, 0f, 3.9f);

        private const float WallThickness = 0.2f;

        // How far from the plane a character stands in a wall's doorway.
        private const float DoorwayReach = (WallThickness * 0.5f) + BuildingCutawayRules.DoorwayMargin;

        [Test]
        public void ACharacterIsInsideOverTheFootprintFromJustBelowTheGroundUpToTheTop()
        {
            Assert.That(BuildingCutawayRules.Contains(Interior, new Vector3(4.9f, 1f, -3.9f)), Is.True);
            Assert.That(BuildingCutawayRules.Contains(Interior, new Vector3(5.29f, 1f, 0f)), Is.True, "in a door, outside the outer face");
            Assert.That(BuildingCutawayRules.Contains(Interior, new Vector3(5.31f, 1f, 0f)), Is.False);
            Assert.That(BuildingCutawayRules.Contains(Interior, new Vector3(0f, 1f, -4.31f)), Is.False);
            Assert.That(BuildingCutawayRules.Contains(Interior, new Vector3(4.9f, 1f, 4.29f)), Is.True, "in a door near a corner");
            Assert.That(BuildingCutawayRules.Contains(Interior, new Vector3(5.29f, 1f, 4.29f)), Is.False, "walking around a corner");
            Assert.That(BuildingCutawayRules.Contains(Interior, new Vector3(-5.01f, 1f, -4.01f)), Is.False, "at a corner");
            var besideTheWall = 5f + CharacterCollisionSettings.Default.Radius;
            Assert.That(BuildingCutawayRules.Contains(Interior, new Vector3(besideTheWall, 1f, 0f)), Is.False, "standing against the outer face");
            Assert.That(BuildingCutawayRules.Contains(Interior, new Vector3(0f, -0.3f, 0f)), Is.True, "a step below the ground floor");
            Assert.That(BuildingCutawayRules.Contains(Interior, new Vector3(0f, -0.4f, 0f)), Is.False);
            Assert.That(BuildingCutawayRules.Contains(Interior, new Vector3(0f, 8f, 0f)), Is.True);
            Assert.That(BuildingCutawayRules.Contains(Interior, new Vector3(0f, 8.01f, 0f)), Is.False);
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
        public void AnOuterWallIsCutWhileTheCameraIsOutsideItBeyondTheMargin()
        {
            var character = new Vector3(0f, 1f, 0f);
            Assert.That(North(character, new Vector3(0f, 8f, 12f), false), Is.True, "the camera outside");
            Assert.That(North(character, new Vector3(0f, 8f, 0f), false), Is.False, "the camera inside");
            Assert.That(North(character, new Vector3(0f, 8f, -12f), false), Is.False, "the camera beyond the other wall");

            var withinMargin = new Vector3(0f, 8f, NorthPoint.z + (BuildingCutawayRules.CameraSideMargin * 0.5f));
            Assert.That(North(character, withinMargin, false), Is.False, "within the margin of an uncut wall");
            Assert.That(North(character, withinMargin, true), Is.True, "a cut wall stays cut up to its plane");
            var beyondMargin = new Vector3(0f, 8f, NorthPoint.z + (BuildingCutawayRules.CameraSideMargin * 1.5f));
            Assert.That(North(character, beyondMargin, false), Is.True);
            var onThePlaneInside = new Vector3(0f, 8f, NorthPoint.z - 0.01f);
            Assert.That(North(character, onThePlaneInside, true), Is.False);
        }

        // A building in the camera's way opens with the character outside it: the outer wall
        // between them is cut, and a wall with both on the same side stands.
        [Test]
        public void AnOuterWallIsCutWhileTheCharacterIsOutsideItAndTheCameraInside()
        {
            var outside = new Vector3(0f, 1f, 8f);
            var cameraInside = new Vector3(0f, 8f, 0f);
            Assert.That(North(outside, cameraInside, false), Is.True);
            Assert.That(North(outside, new Vector3(0f, 8f, -12f), false), Is.True, "the camera beyond the building");
            Assert.That(North(outside, new Vector3(0f, 8f, 20f), false), Is.False, "both outside");
            Assert.That(North(new Vector3(0f, 1f, 0f), cameraInside, false), Is.False, "both inside");

            var withinMargin = new Vector3(0f, 8f, NorthPoint.z - (BuildingCutawayRules.CameraSideMargin * 0.5f));
            Assert.That(North(outside, withinMargin, false), Is.False, "within the margin of an uncut wall");
            Assert.That(North(outside, withinMargin, true), Is.True, "a cut wall stays cut up to its plane");
            Assert.That(North(outside, new Vector3(0f, 8f, NorthPoint.z + 0.01f), true), Is.False, "the camera back outside");
        }

        [Test]
        public void APartitionIsCutWhileTheCameraIsOnTheOtherSideOfIt()
        {
            var east = new Vector3(2f, 1f, 0f);
            var west = new Vector3(-2f, 1f, 0f);
            var cameraEast = new Vector3(6f, 8f, 0f);
            var cameraWest = new Vector3(-6f, 8f, 0f);

            Assert.That(Partition(east, cameraWest, false), Is.True);
            Assert.That(Partition(east, cameraEast, false), Is.False);
            Assert.That(Partition(west, cameraEast, false), Is.True);
            Assert.That(Partition(west, cameraWest, false), Is.False);

            var cameraJustWest = new Vector3(-BuildingCutawayRules.CameraSideMargin * 0.5f, 8f, 0f);
            Assert.That(Partition(east, cameraJustWest, false), Is.False, "within the margin of an uncut partition");
            Assert.That(Partition(east, cameraJustWest, true), Is.True);
        }

        [Test]
        public void APartitionIsCutWhileTheCharacterStandsInItsDoorwayWhereverTheCameraIs()
        {
            var doorway = new Vector3(DoorwayReach * 0.5f, 1f, 0f);
            Assert.That(Partition(doorway, new Vector3(6f, 8f, 0f), false), Is.True);
            Assert.That(Partition(doorway, new Vector3(-6f, 8f, 0f), false), Is.True);
            Assert.That(Partition(doorway, new Vector3(BuildingCutawayRules.CameraSideMargin * 0.5f, 8f, 0f), false), Is.True);

            // A camera exactly in the plane of a wall that was not cut, looking along it.
            Assert.That(Partition(doorway, new Vector3(0f, 8f, 6f), false), Is.True, "the camera in the plane");
            Assert.That(Partition(new Vector3(0f, 1f, 0f), new Vector3(0f, 8f, 6f), false), Is.True, "on the plane");

            var pastTheDoorway = new Vector3(DoorwayReach + 0.01f, 1f, 0f);
            Assert.That(Partition(pastTheDoorway, new Vector3(6f, 8f, 0f), false), Is.False);
            Assert.That(Partition(pastTheDoorway, new Vector3(-6f, 8f, 0f), false), Is.True, "the camera across it");
        }

        [Test]
        public void AnOuterWallIsCutWhileTheCharacterStandsInItsDoorwayWhereverTheCameraIs()
        {
            var cameraInside = new Vector3(0f, 8f, 0f);
            var cameraOutside = new Vector3(0f, 8f, 12f);
            var cameraAlongTheWall = new Vector3(12f, 8f, NorthPoint.z - 0.5f);
            var inTheDoorway = new[] { 0f, DoorwayReach - 0.01f, -(DoorwayReach - 0.01f) };
            foreach (var offset in inTheDoorway)
            {
                var character = new Vector3(0f, 1f, NorthPoint.z + offset);
                Assert.That(North(character, cameraInside, false), Is.True, "offset " + offset);
                Assert.That(North(character, cameraOutside, false), Is.True, "offset " + offset + ", outside");
                Assert.That(North(character, cameraAlongTheWall, false), Is.True, "offset " + offset + ", along the wall");
                Assert.That(North(character, new Vector3(0f, 8f, NorthPoint.z), false), Is.True, "offset " + offset + ", in the plane");
            }

            var pastTheDoorwayInside = new Vector3(0f, 1f, NorthPoint.z - DoorwayReach - 0.01f);
            Assert.That(North(pastTheDoorwayInside, cameraInside, false), Is.False);
            Assert.That(North(pastTheDoorwayInside, cameraAlongTheWall, true), Is.False, "a cut wall stands again");
            var pastTheDoorwayOutside = new Vector3(0f, 1f, NorthPoint.z + DoorwayReach + 0.01f);
            Assert.That(North(pastTheDoorwayOutside, cameraOutside, false), Is.False);
            Assert.That(North(pastTheDoorwayOutside, cameraInside, false), Is.True, "the camera across it");
        }

        [Test]
        public void ACharacterLeaningOnAWallDoesNotCutIt()
        {
            var radius = CharacterCollisionSettings.Default.Radius;
            var leaningInside = new Vector3(0f, 1f, NorthPoint.z - (WallThickness * 0.5f) - radius);
            Assert.That(North(leaningInside, new Vector3(0f, 8f, 0f), false), Is.False);
            Assert.That(North(leaningInside, new Vector3(12f, 8f, NorthPoint.z - 0.5f), false), Is.False, "the camera along the wall");

            var leaningOutside = new Vector3(0f, 1f, NorthPoint.z + (WallThickness * 0.5f) + radius);
            Assert.That(North(leaningOutside, new Vector3(0f, 8f, 12f), false), Is.False);
            Assert.That(North(leaningOutside, new Vector3(12f, 8f, NorthPoint.z + 0.5f), false), Is.False, "the camera along the wall");
        }

        [Test]
        public void ACharacterIsConcealedFromJustBelowTheLowestHiddenFloorUpToTheTop()
        {
            var lowest = 3f;
            Assert.That(BuildingCutawayRules.Conceals(Interior, lowest, new Vector3(0f, 3f, 0f)), Is.True);
            Assert.That(BuildingCutawayRules.Conceals(Interior, lowest, new Vector3(0f, lowest - BuildingCutawayRules.ConcealMargin + 0.001f, 0f)), Is.True);
            Assert.That(BuildingCutawayRules.Conceals(Interior, lowest, new Vector3(0f, lowest - BuildingCutawayRules.ConcealMargin - 0.01f, 0f)), Is.False);
            Assert.That(BuildingCutawayRules.Conceals(Interior, lowest, new Vector3(0f, 8f, 0f)), Is.True);
            Assert.That(BuildingCutawayRules.Conceals(Interior, lowest, new Vector3(0f, 8.01f, 0f)), Is.False);
            Assert.That(BuildingCutawayRules.Conceals(Interior, lowest, new Vector3(5.1f, 4f, 0f)), Is.False, "outside the footprint");
            Assert.That(BuildingCutawayRules.Conceals(Interior, lowest, new Vector3(0f, 1f, 0f)), Is.False, "on the open storey");
        }

        // The north outer wall, whose normal points out of the building.
        private static bool North(Vector3 character, Vector3 camera, bool wasCut)
        {
            return BuildingCutawayRules.IsWallCut(NorthPoint, Vector3.forward, WallThickness, character, camera, wasCut);
        }

        private static bool Partition(Vector3 character, Vector3 camera, bool wasCut)
        {
            return BuildingCutawayRules.IsWallCut(Vector3.zero, Vector3.right, WallThickness, character, camera, wasCut);
        }
    }
}
