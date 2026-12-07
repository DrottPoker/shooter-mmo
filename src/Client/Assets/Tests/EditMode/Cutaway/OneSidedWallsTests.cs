using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Worlds;
using Mmorpg.GameSimulation;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The walls of an underground room that are drawn toward the room only, as a pointer ray sees
    // them: the ray stops where it meets a wall's drawn face from its front and passes the wall's
    // box anywhere else, and a ground click reaches the floor behind a wall it passes.
    public sealed class OneSidedWallsTests
    {
        private const float MaximumDistance = 100f;

        // A wall 4 m long, 3 m high, and 0.5 m thick from X -2 to 2, Y 0 to 3, and Z -0.25 to
        // 0.25, drawn on its face toward -Z, where the room lies; the next piece of the same wall
        // continues it from X 2 to 6; and the floor under the room and the wall, its top at 0.
        private static readonly CutawayBox Wall = new CutawayBox(new Vector3(0f, 1.5f, 0f), Quaternion.identity, new Vector3(2f, 1.5f, 0.25f));
        private static readonly CutawayBox NextWall = new CutawayBox(new Vector3(4f, 1.5f, 0f), Quaternion.identity, new Vector3(2f, 1.5f, 0.25f));
        private static readonly CutawayBox Floor = new CutawayBox(new Vector3(0f, -0.25f, 0f), Quaternion.identity, new Vector3(10f, 0.25f, 10f));

        [Test]
        public void ARayThatMeetsTheDrawnFaceFromItsFrontStops()
        {
            var walls = Walls(Wall);

            Assert.That(walls.TryPass(new Vector3(0f, 1f, -5f), Vector3.forward, 4.75f, out _), Is.False);

            // Within the tolerance in front of the face, with a direction that is not a unit.
            Assert.That(walls.TryPass(new Vector3(0f, 1f, -5f), Vector3.forward * 3f, 4.72f, out _), Is.False);
        }

        [Test]
        public void ARayThatHitsTheOuterFaceGoesOnBehindTheBox()
        {
            var walls = Walls(Wall);

            Assert.That(walls.TryPass(new Vector3(0f, 1f, 5f), Vector3.back, 4.75f, out var resume), Is.True);
            Assert.That(resume, Is.EqualTo(5.25f + OneSidedWalls.ResumeBeyondWall).Within(0.0001f));
        }

        [Test]
        public void ARayThatHitsTheTopGoesOnBehindTheBox()
        {
            var walls = Walls(Wall);

            Assert.That(walls.TryPass(new Vector3(0f, 5f, 0f), Vector3.down, 2f, out var resume), Is.True, "straight down");
            Assert.That(resume, Is.EqualTo(5f + OneSidedWalls.ResumeBeyondWall).Within(0.0001f), "out of the bottom");

            // Down toward the room: in at the top at Z 0 and out through the drawn face from behind.
            var direction = new Vector3(0f, -1f, -0.1f).normalized;
            var origin = new Vector3(0f, 5f, 0.2f);
            Assert.That(walls.TryPass(origin, direction, Vector3.Distance(origin, new Vector3(0f, 3f, 0f)), out resume), Is.True, "toward the room");
            Assert.That(resume, Is.EqualTo(Vector3.Distance(origin, new Vector3(0f, 0.5f, -0.25f)) + OneSidedWalls.ResumeBeyondWall).Within(0.0001f));
        }

        [Test]
        public void ARayOnTheDrawnFacesPlaneFromBehindGoesOnBehindTheBox()
        {
            var walls = Walls(Wall);

            Assert.That(walls.TryPass(new Vector3(0f, 1f, 5f), Vector3.back, 5.25f, out var resume), Is.True);
            Assert.That(resume, Is.EqualTo(5.25f + OneSidedWalls.ResumeBeyondWall).Within(0.0001f));
        }

        [Test]
        public void ARayAtTheJointOfTwoPiecesGoesOnBehindBoth()
        {
            // Down onto the top at the joint at X 2 and on through the next piece to its bottom.
            var direction = new Vector3(0.6f, -0.8f, 0f);
            var origin = new Vector3(0.5f, 5f, 0f);

            Assert.That(Walls(Wall).TryPass(origin, direction, 2.5f, out var resume), Is.True, "one piece");
            Assert.That(resume, Is.EqualTo(2.5f + OneSidedWalls.ResumeBeyondWall).Within(0.001f), "one piece ends at the joint");
            Assert.That(Walls(Wall, NextWall).TryPass(origin, direction, 2.5f, out resume), Is.True, "two pieces");
            Assert.That(resume, Is.EqualTo(6.25f + OneSidedWalls.ResumeBeyondWall).Within(0.001f), "out of the next piece's bottom");
        }

        [Test]
        public void ARayThatHitsNoWallStops()
        {
            Assert.That(Walls(Wall).TryPass(new Vector3(0f, 1f, -5f), Vector3.forward, 3f, out _), Is.False, "in front of the wall");
            Assert.That(Walls(Wall).TryPass(new Vector3(0f, 1f, 5f), Vector3.zero, 4.75f, out _), Is.False, "no direction");
            var none = new OneSidedWalls();
            Assert.That(none.Count, Is.Zero);
            Assert.That(none.TryPass(new Vector3(0f, 1f, 5f), Vector3.back, 4.75f, out _), Is.False, "no walls");
        }

        // From outside the room above its wall at the default pitch of 40 degrees toward the floor
        // 2 m inside the wall, as the camera behind the wall sees it.
        [Test]
        public void AGroundClickReachesTheFloorBehindAWallFromOutside()
        {
            var world = World(Wall, Floor);
            var buffer = new CollisionQueryBuffer();
            var target = new Vector3(0f, 0f, -2.25f);
            var ray = Toward(target, Quaternion.Euler(40f, 180f, 0f) * Vector3.forward);

            Assert.That(Cast(world, Walls(Wall), ray, buffer, out var point), Is.True);
            Assert.That(Vector3.Distance(point, target), Is.LessThan(0.001f), "the floor");

            Assert.That(Cast(world, null, ray, buffer, out point), Is.True);
            Assert.That(point.z, Is.EqualTo(0.25f).Within(0.001f), "without walls the outer face");
            Assert.That(Cast(world, new OneSidedWalls(), ray, buffer, out point), Is.True);
            Assert.That(point.z, Is.EqualTo(0.25f).Within(0.001f), "with no walls the outer face");
        }

        [Test]
        public void AGroundClickStopsOnTheDrawnFaceFromInsideTheRoom()
        {
            var world = World(Wall, Floor);
            var buffer = new CollisionQueryBuffer();
            var ray = Toward(new Vector3(0f, 1.5f, -0.25f), new Vector3(0f, -0.5f, 1f));

            Assert.That(Cast(world, Walls(Wall), ray, buffer, out var point), Is.True);
            Assert.That(point.z, Is.EqualTo(-0.25f).Within(0.001f));
            Assert.That(point.y, Is.EqualTo(1.5f).Within(0.001f));
        }

        // Along the wall through both pieces: the ray passes the first piece's box to the joint,
        // goes on inside the next piece, and leaves it through its drawn face from behind.
        [Test]
        public void AGroundClickPassesTwoPiecesEndToEnd()
        {
            var world = World(Wall, NextWall, Floor);
            var buffer = new CollisionQueryBuffer();
            var direction = new Vector3(1f, -0.5f, -0.1f);
            var top = new Vector3(-1f, 3f, 0.2f);
            var ray = new Ray(top - (direction.normalized * 5f), direction);

            Assert.That(Cast(world, Walls(Wall, NextWall), ray, buffer, out var point), Is.True);
            Assert.That(Vector3.Distance(point, new Vector3(5f, 0f, -0.4f)), Is.LessThan(0.001f), "the floor");
            Assert.That(Cast(world, null, ray, buffer, out point), Is.True);
            Assert.That(Vector3.Distance(point, top), Is.LessThan(0.001f), "without walls the top");
        }

        // The composition root reads a scene's walls from their box colliders and their drawn
        // faces, which turn with the wall.
        [Test]
        public void TheWallsOfASceneAreReadFromTheirBoxesAndFaces()
        {
            var owner = new GameObject("Wall", typeof(BoxCollider));
            try
            {
                owner.transform.SetPositionAndRotation(new Vector3(5f, 1.5f, 0f), Quaternion.Euler(0f, 90f, 0f));
                owner.transform.localScale = new Vector3(4f, 3f, 0.5f);
                owner.AddComponent<OneSidedWall>().Configure(Vector3.back);
                var walls = new OneSidedWalls(new[] { owner.GetComponent<OneSidedWall>(), null });

                // Turned, the wall reaches from X 4.75 to 5.25 and is drawn toward -X.
                Assert.That(walls.Count, Is.EqualTo(1));
                Assert.That(walls.TryPass(new Vector3(0f, 1f, 0f), Vector3.right, 4.75f, out _), Is.False, "the drawn face");
                Assert.That(walls.TryPass(new Vector3(10f, 1f, 0f), Vector3.left, 4.75f, out var resume), Is.True, "the outer face");
                Assert.That(resume, Is.EqualTo(5.25f + OneSidedWalls.ResumeBeyondWall).Within(0.0001f));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void PassingOneSidedWallsAllocatesNothing()
        {
            var world = World(Wall, Floor);
            var buffer = new CollisionQueryBuffer();
            var walls = Walls(Wall);
            var ray = Toward(new Vector3(0f, 0f, -2.25f), Quaternion.Euler(40f, 180f, 0f) * Vector3.forward);
            var found = true;

            Assert.That(
                ManagedAllocations.Of(() =>
                {
                    found &= walls.TryPass(new Vector3(0f, 1f, 5f), Vector3.back, 4.75f, out _);
                    found &= Cast(world, walls, ray, buffer, out _);
                }),
                Is.Zero);
            Assert.That(found, Is.True);
        }

        // Walls drawn toward -Z.
        private static OneSidedWalls Walls(params CutawayBox[] boxes)
        {
            var walls = new OneSidedWalls();
            foreach (var box in boxes)
            {
                walls.Add(box, Vector3.back);
            }

            return walls;
        }

        // A ray that ends at the target after 20 m along the direction.
        private static Ray Toward(Vector3 target, Vector3 direction)
        {
            return new Ray(target - (direction.normalized * 20f), direction);
        }

        private static DynamicCollisionWorld World(params CutawayBox[] boxes)
        {
            var world = new DynamicCollisionWorld(16f);
            for (var index = 0; index < boxes.Length; index++)
            {
                var box = boxes[index];
                world.Upsert(new CollisionBox(
                    (ulong)(index + 1),
                    CollisionLayers.CharacterMovement,
                    new SimulationVector3(box.Center.x, box.Center.y, box.Center.z),
                    new SimulationVector3(box.HalfExtents.x, box.HalfExtents.y, box.HalfExtents.z),
                    SimulationQuaternion.Identity));
            }

            return world;
        }

        private static bool Cast(ICollisionWorld world, OneSidedWalls walls, Ray ray, CollisionQueryBuffer buffer, out Vector3 point)
        {
            return CutawayGroundRay.TryCast(world, null, walls, ray, MaximumDistance, CollisionLayers.CharacterMovement, buffer, out point);
        }
    }
}
