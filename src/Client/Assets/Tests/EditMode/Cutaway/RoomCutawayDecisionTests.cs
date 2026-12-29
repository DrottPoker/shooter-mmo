using System.Collections.Generic;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The frame's decision of the room cutaway on the test room: a room opens while its footprint
    // covers the character, at any height; in an open room the outer walls that face the camera
    // and the pieces on the camera's line in plan are cut by themselves and stay cut for a
    // moment after, and a piece that joins a cut piece is hidden with it, without passing the
    // cut on.
    public sealed class RoomCutawayDecisionTests
    {
        private static readonly Vector3 Middle = new Vector3(2f, 0f, 0f);
        private static readonly Vector3 Overhead = new Vector3(2f, 12f, 0f);
        private static readonly Vector3 EastCamera = new Vector3(20f, 8f, 0f);
        private static readonly Vector3 Outside = new Vector3(0f, 0f, -10f);

        // A frame long enough for every piece to forget why it was cut.
        private const float Settled = BuildingCutawayRules.RoomCutHoldSeconds;

        private CutawayTestRoom room;
        private RoomCutawayDecision decision;

        [SetUp]
        public void SetUp()
        {
            room = new CutawayTestRoom();
            decision = new RoomCutawayDecision(new[] { room.Room });
        }

        [TearDown]
        public void TearDown()
        {
            room.Dispose();
        }

        [Test]
        public void ThePartsAreThePiecesRoomByRoomInTheirOrder()
        {
            using (var other = new CutawayTestRoom(new Vector3(30f, 0f, 0f), Quaternion.identity, "OtherRoom"))
            {
                var two = new RoomCutawayDecision(new[] { room.Room, other.Room });
                var pieces = CutawayTestRoom.PieceNames.Length;
                Assert.That(two.RoomCount, Is.EqualTo(2));
                Assert.That(two.RoomAt(0), Is.SameAs(room.Room));
                Assert.That(two.RoomAt(1), Is.SameAs(other.Room));
                Assert.That(two.PartCount, Is.EqualTo(2 * pieces));
                Assert.That(two.PartRoot(0), Is.SameAs(room.CutRoot(CutawayTestRoom.North)));
                Assert.That(two.PartRoot(CutawayTestRoom.Pillar), Is.SameAs(room.CutRoot(CutawayTestRoom.Pillar)));
                Assert.That(two.PartRoot(pieces), Is.SameAs(other.CutRoot(CutawayTestRoom.North)));
                Assert.That(two.IndexOf(other.CutRoot(CutawayTestRoom.NorthEastPost)), Is.EqualTo(pieces + CutawayTestRoom.NorthEastPost));
                Assert.That(two.IndexOf(room.Root.transform), Is.EqualTo(-1));
            }

            var none = new RoomCutawayDecision(null);
            Assert.That(none.RoomCount, Is.Zero);
            Assert.That(none.PartCount, Is.Zero);
            Assert.That(none.Decide(Middle, Focus(Middle), Overhead, Settled), Is.False);
        }

        // Heights do not count: a character enters a room through a place transition.
        [Test]
        public void ARoomIsOpenOnlyWhileItsFootprintCoversTheCharacter()
        {
            Assert.That(Decide(Outside, EastCamera), Is.False);
            Assert.That(decision.IsOpen(0), Is.False);
            Assert.That(decision.HidesAnything, Is.False);
            AssertHidden();

            Assert.That(Decide(new Vector3(5f, 0f, 4f), Overhead), Is.True, "on the footprint's corner");
            Assert.That(decision.IsOpen(0), Is.True);
            Assert.That(Decide(new Vector3(5.01f, 0f, 0f), EastCamera), Is.True, "just outside");
            Assert.That(decision.IsOpen(0), Is.False);
            AssertHidden();

            Decide(new Vector3(2f, -40f, 0f), Overhead);
            Assert.That(decision.IsOpen(0), Is.True, "far below the floor");
            Decide(new Vector3(2f, 40f, 0f), Overhead);
            Assert.That(decision.IsOpen(0), Is.True, "far above it");
        }

        // The camera far to the east, so its line in plan crosses the east wall and passes clear
        // of the south wall: the south wall is cut only for facing the camera.
        [Test]
        public void AnOuterWallIsCutOnceTheCameraIsBeyondItsBackFaceByTheMarginAndStaysCutDownToTheFace()
        {
            var margin = BuildingCutawayRules.CameraSideMargin;
            Decide(Middle, SouthOfTheBackFace(margin - 0.01f));
            Assert.That(decision.HidesAnything, Is.True);
            AssertHidden(CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);

            Assert.That(Decide(Middle, SouthOfTheBackFace(margin + 0.01f)), Is.True);
            AssertHidden(CutawayTestRoom.South, CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);

            Assert.That(Decide(Middle, SouthOfTheBackFace(0.01f)), Is.False, "cut down to the face");
            AssertHidden(CutawayTestRoom.South, CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);

            Assert.That(Decide(Middle, SouthOfTheBackFace(-0.01f)), Is.True, "behind the face");
            AssertHidden(CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);

            Decide(Middle, SouthOfTheBackFace(margin - 0.01f));
            AssertHidden(CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);
        }

        [Test]
        public void APieceStaysCutForAMomentAfterTheCamerasLineLeftIt()
        {
            const float MoreThanHalf = Settled * 0.6f;
            DecideAlongX(2f, 0f);
            Assert.That(decision.IsHidden(CutawayTestRoom.Pillar), Is.True, "cut in the first frame");

            DecideAlongX(3f, MoreThanHalf);
            Assert.That(decision.IsHidden(CutawayTestRoom.Pillar), Is.True, "held");
            DecideAlongX(2f, MoreThanHalf);
            DecideAlongX(3f, MoreThanHalf);
            Assert.That(decision.IsHidden(CutawayTestRoom.Pillar), Is.True, "a new cut starts the time again");
            DecideAlongX(3f, MoreThanHalf);
            Assert.That(decision.IsHidden(CutawayTestRoom.Pillar), Is.False, "the time is over");
        }

        // The post joins the east wall, which holds it as long as it is held itself.
        [Test]
        public void AHeldPieceKeepsWhatJoinsItAndLeavingTheRoomHoldsNothing()
        {
            Decide(Middle, EastCamera, 0f);
            Decide(Middle, Overhead, Settled * 0.5f);
            AssertHidden(CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);

            Decide(Outside, Overhead, 0f);
            AssertHidden();
            Decide(Middle, Overhead, 0f);
            AssertHidden();
        }

        // The camera 30 m up: in space the line passes high over the pieces, but heights do not
        // count. The east wall is cut for facing the camera, and the post with it.
        [Test]
        public void APartitionIsCutOnlyWhileTheCamerasLineInPlanPassesWithinTheMargin()
        {
            DecideAlongX(-2f);
            AssertHidden(CutawayTestRoom.Partition, CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);

            // The partition ends at z -0.8.
            var end = -0.8f + BuildingCutawayRules.CameraPathMargin;
            DecideAlongX(end - 0.01f);
            AssertHidden(CutawayTestRoom.Partition, CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);
            DecideAlongX(end + 0.01f);
            AssertHidden(CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);
        }

        [Test]
        public void APillarIsCutOnlyWhileTheCamerasLineInPlanPassesWithinTheMargin()
        {
            DecideAlongX(2f);
            AssertHidden(CutawayTestRoom.Pillar, CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);

            // The pillar reaches z 2.2.
            var side = 2.2f + BuildingCutawayRules.CameraPathMargin;
            DecideAlongX(side - 0.01f);
            AssertHidden(CutawayTestRoom.Pillar, CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);
            DecideAlongX(side + 0.01f);
            AssertHidden(CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);
        }

        // The camera's line passes far from the post, which hides with the wall it joins.
        [Test]
        public void APostIsHiddenWhileAPieceItJoinsIsCutByItself()
        {
            Decide(Middle, Overhead);
            AssertHidden();

            Decide(Middle, EastCamera);
            AssertHidden(CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);

            Decide(Vector3.zero, new Vector3(0f, 8f, 20f));
            AssertHidden(CutawayTestRoom.North, CutawayTestRoom.NorthEastPost);
        }

        // The pillar joins the post, which joins the east wall: a cut east wall hides the post,
        // but not the pillar. A post cut by itself hides the pillar.
        [Test]
        public void JoinsDoNotChain()
        {
            room.Room.Configure(CutawayTestRoom.Footprint, room.Pieces(CutawayTestRoom.NorthEastPost));
            decision = new RoomCutawayDecision(new[] { room.Room });

            Decide(Middle, EastCamera);
            AssertHidden(CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);

            // The line runs through the post's center and clear of the pillar.
            Decide(Middle, new Vector3(16f, 8f, 19f));
            AssertHidden(
                CutawayTestRoom.North,
                CutawayTestRoom.East,
                CutawayTestRoom.Pillar,
                CutawayTestRoom.NorthEastPost);
        }

        [Test]
        public void LeavingTheFootprintShowsEverythingAndForgetsTheCutWalls()
        {
            Decide(Middle, SouthOfTheBackFace(BuildingCutawayRules.CameraSideMargin + 0.01f));
            Decide(Middle, SouthOfTheBackFace(0.01f));
            AssertHidden(CutawayTestRoom.South, CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);

            Assert.That(Decide(Outside, SouthOfTheBackFace(0.01f)), Is.True);
            Assert.That(decision.IsOpen(0), Is.False);
            Assert.That(decision.HidesAnything, Is.False);
            AssertHidden();

            Assert.That(Decide(Middle, SouthOfTheBackFace(0.01f)), Is.True);
            AssertHidden(CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);
        }

        [Test]
        public void DecideIsTrueOnlyWhenTheOpenRoomOrTheHiddenSetChanged()
        {
            Assert.That(Decide(Outside, Overhead), Is.False, "nothing open");
            Assert.That(Decide(Middle, Overhead), Is.True, "the room opens");
            Assert.That(Decide(Middle, Overhead), Is.False);
            Assert.That(Decide(new Vector3(1f, 0f, 1f), Overhead + new Vector3(-1f, 0f, 1f)), Is.False, "moved, nothing cut");
            Assert.That(Decide(Middle, EastCamera), Is.True, "the east wall is cut");
            Assert.That(Decide(Middle, EastCamera + Vector3.up), Is.False);
            Assert.That(Decide(Middle, Overhead), Is.True, "the east wall stands");
            Assert.That(Decide(Outside, Overhead), Is.True, "the room closes");
        }

        [Test]
        public void ClearingClosesTheRoomAndShowsEverything()
        {
            Assert.That(decision.Clear(), Is.False, "nothing to clear");

            Decide(Middle, SouthOfTheBackFace(BuildingCutawayRules.CameraSideMargin + 0.01f));
            Assert.That(decision.Clear(), Is.True);
            Assert.That(decision.IsOpen(0), Is.False);
            Assert.That(decision.HidesAnything, Is.False);
            AssertHidden();
            Assert.That(decision.Clear(), Is.False);

            // The cut wall is forgotten.
            Decide(Middle, SouthOfTheBackFace(0.01f));
            AssertHidden(CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);

            Decide(Middle, Overhead);
            Assert.That(decision.Clear(), Is.True, "an open room without a cut");
        }

        // The footprint, the back faces, and the normals are in the room's local space.
        [Test]
        public void AMovedAndTurnedRoomDecidesInItsOwnSpace()
        {
            using (var turned = new CutawayTestRoom(new Vector3(30f, -20f, 10f), Quaternion.Euler(0f, 90f, 0f), "TurnedRoom"))
            {
                decision = new RoomCutawayDecision(new[] { turned.Room });
                var middle = turned.World(Middle);
                decision.Decide(middle, Focus(middle), turned.World(EastCamera), Settled);
                Assert.That(decision.IsOpen(0), Is.True);
                AssertHidden(CutawayTestRoom.East, CutawayTestRoom.NorthEastPost);

                decision.Decide(Middle, Focus(Middle), EastCamera, Settled);
                Assert.That(decision.IsOpen(0), Is.False, "the room's local position");
            }
        }

        [Test]
        public void DecidingFramesAllocatesNothing()
        {
            void Frames()
            {
                for (var frame = 0; frame < 12; frame++)
                {
                    Decide(Middle, frame % 4 < 2 ? EastCamera : SouthOfTheBackFace(0.2f));
                }

                Decide(Outside, Overhead);
                decision.Clear();
            }

            Assert.That(ManagedAllocations.Of(Frames), Is.Zero);
        }

        // The camera's point orbits the character's pivot.
        private static Vector3 Focus(Vector3 character)
        {
            return CutawayTestBuilding.Focus(character);
        }

        // The camera far east of the room and the given distance beyond the south wall's back
        // face, at local z -4.
        private static Vector3 SouthOfTheBackFace(float beyond)
        {
            return new Vector3(20f, 8f, -4f - beyond);
        }

        private bool Decide(Vector3 character, Vector3 camera, float deltaTime = Settled)
        {
            return decision.Decide(character, Focus(character), camera, deltaTime);
        }

        // The character in the west half of the room and the camera 30 m up to the east, on a
        // line along x at the given z.
        private void DecideAlongX(float z, float deltaTime = Settled)
        {
            var character = new Vector3(-2f, 0f, z);
            Decide(character, new Vector3(12f, 30f, z), deltaTime);
        }

        private void AssertHidden(params int[] pieces)
        {
            var expected = new HashSet<int>(pieces);
            for (var piece = 0; piece < CutawayTestRoom.PieceNames.Length; piece++)
            {
                Assert.That(decision.IsHidden(piece), Is.EqualTo(expected.Contains(piece)), CutawayTestRoom.PieceNames[piece]);
            }
        }
    }
}
