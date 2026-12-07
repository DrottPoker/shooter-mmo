using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // A room opens only when its values hold together; each problem has its own error, which
    // names the piece by its index.
    public sealed class RoomCutawayValidationTests
    {
        private CutawayTestRoom room;
        private GameObject outside;

        [SetUp]
        public void SetUp()
        {
            room = new CutawayTestRoom();
            outside = new GameObject("Outside");
            outside.AddComponent<BoxCollider>();
        }

        [TearDown]
        public void TearDown()
        {
            room.Dispose();
            UnityEngine.Object.DestroyImmediate(outside);
        }

        [Test]
        public void AGoodRoomValidates()
        {
            AssertValid();
        }

        [Test]
        public void ARoomWithoutPiecesValidates()
        {
            room.Room.Configure(CutawayTestRoom.Footprint, null);
            Assert.That(room.Room.Pieces, Is.Empty);
            AssertValid();
        }

        [Test]
        public void ARoomNeedsAFootprintOfWholeTriangles()
        {
            var footprints = new[]
            {
                null,
                new Vector2[0],
                new[] { Vector2.zero, Vector2.right },
                new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one }
            };
            foreach (var footprint in footprints)
            {
                room.Room.Configure(footprint, room.Pieces());
                AssertError("A room needs a footprint of whole triangles.");
            }
        }

        [Test]
        public void EveryPieceNeedsACutRootBelowTheRoom()
        {
            foreach (var piece in new[]
            {
                null,
                new RoomCutawayPiece(null),
                new RoomCutawayPiece(room.Root.transform),
                new RoomCutawayPiece(outside.transform)
            })
            {
                Configure(piece);
                AssertError("Piece 1 needs a cut root below the room.");
            }
        }

        [Test]
        public void AnOuterWallNeedsAUnitNormalAndAPartitionNone()
        {
            var cutRoot = room.CutRoot(CutawayTestRoom.South);
            Configure(new RoomCutawayPiece(cutRoot, Vector3.zero, new Vector3(0f, 0f, 2f)));
            AssertError("Piece 1 is an outer wall and needs a unit normal.");

            Configure(new RoomCutawayPiece(cutRoot, Vector3.zero, Vector3.zero));
            AssertError("Piece 1 is an outer wall and needs a unit normal.");

            Configure(new RoomCutawayPiece(cutRoot, Vector3.zero, Vector3.back));
            AssertValid();

            Configure(new RoomCutawayPiece(cutRoot));
            AssertValid();
        }

        [Test]
        public void EveryJoinNamesAnotherPieceOfTheRoom()
        {
            var cutRoot = room.CutRoot(CutawayTestRoom.South);
            foreach (var join in new[] { -1, 1, 2 })
            {
                Configure(new RoomCutawayPiece(cutRoot, new[] { join }));
                AssertError("Piece 1 joins a piece that the room does not have.");
            }

            Configure(new RoomCutawayPiece(cutRoot, new[] { 0 }));
            AssertValid();
        }

        // The cutaway finds where a piece lies from the colliders below its cut root.
        [Test]
        public void EveryPieceNeedsAnEnabledSolidColliderBelowItsCutRoot()
        {
            var empty = new GameObject("EmptyCutRoot").transform;
            empty.SetParent(room.Root.transform, false);
            Configure(new RoomCutawayPiece(empty));
            AssertError("Piece 1 needs an enabled collider below its cut root.");

            var collider = room.ColliderOf("SouthCut");
            collider.enabled = false;
            Configure(new RoomCutawayPiece(room.CutRoot(CutawayTestRoom.South)));
            AssertError("Piece 1 needs an enabled collider below its cut root.");

            collider.enabled = true;
            collider.isTrigger = true;
            AssertError("Piece 1 needs an enabled collider below its cut root.");

            collider.isTrigger = false;
            AssertValid();
        }

        // The room's north wall as piece 0 and the given piece as piece 1.
        private void Configure(RoomCutawayPiece piece)
        {
            room.Room.Configure(
                CutawayTestRoom.Footprint,
                new[] { room.Pieces()[CutawayTestRoom.North], piece });
        }

        private void AssertValid()
        {
            Assert.That(room.Room.TryValidate(out var error), Is.True, error);
            Assert.That(error, Is.Empty);
        }

        private void AssertError(string expected)
        {
            Assert.That(room.Room.TryValidate(out var error), Is.False);
            Assert.That(error, Is.EqualTo(expected));
        }
    }
}
