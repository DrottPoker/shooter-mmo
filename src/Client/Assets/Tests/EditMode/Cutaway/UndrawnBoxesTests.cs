using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Worlds;
using Mmorpg.GameSimulation;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The undrawn boxes of an underground room as a pointer ray sees them. A one-sided wall, whose
    // front faces the room, stops the ray where it meets the wall's front face from its front and
    // is passed anywhere else; a movement barrier above a low wall is passed from every side, the
    // ray going on just inside its far face, so it meets the top of the wall below it; and a
    // ground click reaches the floor behind what it passes.
    public sealed class UndrawnBoxesTests
    {
        private const float MaximumDistance = 100f;

        // A wall 4 m long, 3 m high, and 0.5 m thick from X -2 to 2, Y 0 to 3, and Z -0.25 to
        // 0.25, its front face toward -Z, where the room lies; the next piece of the same wall
        // continues it from X 2 to 6; a barrier above the wall from Y 3 to 5; a barrier that
        // stands on the floor as high as the wall; and the floor under them, its top at 0.
        private static readonly CutawayBox Wall = new CutawayBox(new Vector3(0f, 1.5f, 0f), Quaternion.identity, new Vector3(2f, 1.5f, 0.25f));
        private static readonly CutawayBox NextWall = new CutawayBox(new Vector3(4f, 1.5f, 0f), Quaternion.identity, new Vector3(2f, 1.5f, 0.25f));
        private static readonly CutawayBox BarrierAbove = new CutawayBox(new Vector3(0f, 4f, 0f), Quaternion.identity, new Vector3(2f, 1f, 0.25f));
        private static readonly CutawayBox BarrierOnTheFloor = new CutawayBox(new Vector3(0f, 1.5f, 0f), Quaternion.identity, new Vector3(2f, 1.5f, 0.25f));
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
            Assert.That(resume, Is.EqualTo(5.25f + UndrawnBoxes.ResumeBeyondBox).Within(0.0001f));
        }

        [Test]
        public void ARayThatHitsTheTopGoesOnBehindTheBox()
        {
            var walls = Walls(Wall);

            Assert.That(walls.TryPass(new Vector3(0f, 5f, 0f), Vector3.down, 2f, out var resume), Is.True, "straight down");
            Assert.That(resume, Is.EqualTo(5f + UndrawnBoxes.ResumeBeyondBox).Within(0.0001f), "out of the bottom");

            // Down toward the room: in at the top at Z 0 and out through the front face from behind.
            var direction = new Vector3(0f, -1f, -0.1f).normalized;
            var origin = new Vector3(0f, 5f, 0.2f);
            Assert.That(walls.TryPass(origin, direction, Vector3.Distance(origin, new Vector3(0f, 3f, 0f)), out resume), Is.True, "toward the room");
            Assert.That(resume, Is.EqualTo(Vector3.Distance(origin, new Vector3(0f, 0.5f, -0.25f)) + UndrawnBoxes.ResumeBeyondBox).Within(0.0001f));
        }

        [Test]
        public void ARayOnTheDrawnFacesPlaneFromBehindGoesOnBehindTheBox()
        {
            var walls = Walls(Wall);

            Assert.That(walls.TryPass(new Vector3(0f, 1f, 5f), Vector3.back, 5.25f, out var resume), Is.True);
            Assert.That(resume, Is.EqualTo(5.25f + UndrawnBoxes.ResumeBeyondBox).Within(0.0001f));
        }

        [Test]
        public void ARayAtTheJointOfTwoPiecesGoesOnBehindBoth()
        {
            // Down onto the top at the joint at X 2 and on through the next piece to its bottom.
            var direction = new Vector3(0.6f, -0.8f, 0f);
            var origin = new Vector3(0.5f, 5f, 0f);

            Assert.That(Walls(Wall).TryPass(origin, direction, 2.5f, out var resume), Is.True, "one piece");
            Assert.That(resume, Is.EqualTo(2.5f + UndrawnBoxes.ResumeBeyondBox).Within(0.001f), "one piece ends at the joint");
            Assert.That(Walls(Wall, NextWall).TryPass(origin, direction, 2.5f, out resume), Is.True, "two pieces");
            Assert.That(resume, Is.EqualTo(6.25f + UndrawnBoxes.ResumeBeyondBox).Within(0.001f), "out of the next piece's bottom");
        }

        [Test]
        public void ARayThatHitsNoWallStops()
        {
            Assert.That(Walls(Wall).TryPass(new Vector3(0f, 1f, -5f), Vector3.forward, 3f, out _), Is.False, "in front of the wall");
            Assert.That(Walls(Wall).TryPass(new Vector3(0f, 1f, 5f), Vector3.zero, 4.75f, out _), Is.False, "no direction");
            var none = new UndrawnBoxes();
            Assert.That(none.Count, Is.Zero);
            Assert.That(none.TryPass(new Vector3(0f, 1f, 5f), Vector3.back, 4.75f, out _), Is.False, "no boxes");
        }

        // A barrier has no front face: the ray goes on from just inside its far face from either
        // side and from above, and a hit at or beyond that point, such as on the top of the wall
        // below it, is not passed.
        [Test]
        public void ARayGoesOnJustInsideABarriersFarFaceFromEverySide()
        {
            var barriers = Barriers(BarrierAbove);

            Assert.That(barriers.TryPass(new Vector3(0f, 4f, -5f), Vector3.forward, 4.75f, out var resume), Is.True, "from the room's side");
            Assert.That(resume, Is.EqualTo(5.25f - UndrawnBoxes.InsideBarrier).Within(0.0001f));
            Assert.That(barriers.TryPass(new Vector3(0f, 4f, 5f), Vector3.back, 4.75f, out resume), Is.True, "from the rock's side");
            Assert.That(resume, Is.EqualTo(5.25f - UndrawnBoxes.InsideBarrier).Within(0.0001f));
            Assert.That(barriers.TryPass(new Vector3(0f, 8f, 0f), Vector3.down, 3f, out resume), Is.True, "from above");
            Assert.That(resume, Is.EqualTo(5f - UndrawnBoxes.InsideBarrier).Within(0.0001f));
            Assert.That(barriers.TryPass(new Vector3(0f, 8f, 0f), Vector3.down, 5f, out _), Is.False, "on the bottom face");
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
            Assert.That(Cast(world, new UndrawnBoxes(), ray, buffer, out point), Is.True);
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
        // goes on inside the next piece, and leaves it through its front face from behind.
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

        // A barrier on the floor, met at the default pitch from either side: the click lands on
        // the floor behind it, and only without the barrier among the undrawn boxes on its face.
        [Test]
        public void AGroundClickReachesTheFloorBehindABarrierFromBothSides()
        {
            var world = World(BarrierOnTheFloor, Floor);
            var buffer = new CollisionQueryBuffer();
            var barriers = Barriers(BarrierOnTheFloor);
            foreach (var (target, yaw, face) in new[]
            {
                (new Vector3(0f, 0f, 2.25f), 0f, -0.25f),
                (new Vector3(0f, 0f, -2.25f), 180f, 0.25f)
            })
            {
                var name = "from yaw " + yaw;
                var ray = Toward(target, Quaternion.Euler(40f, yaw, 0f) * Vector3.forward);
                Assert.That(Cast(world, barriers, ray, buffer, out var point), Is.True, name);
                Assert.That(Vector3.Distance(point, target), Is.LessThan(0.001f), name + ": the floor behind it, not " + point.ToString("F3"));
                Assert.That(Cast(world, null, ray, buffer, out point), Is.True, name);
                Assert.That(point.z, Is.EqualTo(face).Within(0.001f), name + " without the barrier: its face");
            }
        }

        // A barrier above a one-sided wall, as the room builder sets one above a low wall: a click
        // from outside the room passes the barrier and lands on the room's floor, and one from
        // inside the room passes it toward the floor behind the wall, above the wall's top.
        [Test]
        public void AGroundClickPassesTheBarrierAboveAWallFromBothSides()
        {
            var world = World(Wall, BarrierAbove, Floor);
            var buffer = new CollisionQueryBuffer();
            var undrawn = Walls(Wall);
            undrawn.AddBarrier(BarrierAbove);
            foreach (var (target, yaw) in new[] { (new Vector3(0f, 0f, -4f), 180f), (new Vector3(0f, 0f, 4f), 0f) })
            {
                var name = "from yaw " + yaw;
                var ray = Toward(target, Quaternion.Euler(40f, yaw, 0f) * Vector3.forward);
                Assert.That(Cast(world, undrawn, ray, buffer, out var point), Is.True, name);
                Assert.That(Vector3.Distance(point, target), Is.LessThan(0.001f), name + ": the floor, not " + point.ToString("F3"));
                Assert.That(Cast(world, Walls(Wall), ray, buffer, out point), Is.True, name);
                Assert.That(point.y, Is.GreaterThan(3f), name + " without the barrier: on the barrier");
            }
        }

        // A plain wall, which is not undrawn, below a barrier: a click aimed at the wall's top
        // passes the barrier and lands on the top, steeply or at the default pitch and from either
        // side, rather than starting inside the wall, which the raycast would then ignore.
        [Test]
        public void AGroundClickOnThePlainWallBelowABarrierLandsOnItsTop()
        {
            var world = World(Wall, BarrierAbove, Floor);
            var buffer = new CollisionQueryBuffer();
            var barriers = Barriers(BarrierAbove);
            foreach (var pitch in new[] { 80f, 40f })
            {
                foreach (var (target, yaw) in new[] { (new Vector3(0.5f, 3f, 0.1f), 0f), (new Vector3(-0.5f, 3f, -0.1f), 180f) })
                {
                    var name = "pitch " + pitch + " from yaw " + yaw;
                    var ray = Toward(target, Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward);
                    Assert.That(Cast(world, barriers, ray, buffer, out var point), Is.True, name);
                    Assert.That(Vector3.Distance(point, target), Is.LessThan(0.001f), name + ": the wall's top, not " + point.ToString("F3"));
                    Assert.That(Cast(world, null, ray, buffer, out point), Is.True, name);
                    Assert.That(point.y, Is.GreaterThan(3.01f), name + " without the barrier among the undrawn boxes: on the barrier");
                }
            }
        }

        // Two plain walls that meet at a corner of a room toward -X and -Z, each with a barrier
        // above it; the barriers overlap above the corner. A click through both lands on the floor
        // behind them: from outside the corner into the room, in through both at once, and from
        // the room out of it, in through one and out through both.
        [Test]
        public void AGroundClickPassesTwoOverlappingBarriersAtACorner()
        {
            var cornerWall = new CutawayBox(new Vector3(1.75f, 1.5f, -1.75f), Quaternion.identity, new Vector3(0.25f, 1.5f, 2f));
            var cornerBarrier = new CutawayBox(new Vector3(1.75f, 4f, -1.75f), Quaternion.identity, new Vector3(0.25f, 1f, 2f));
            var world = World(Wall, cornerWall, BarrierAbove, cornerBarrier, Floor);
            var buffer = new CollisionQueryBuffer();
            var barriers = Barriers(BarrierAbove, cornerBarrier);
            foreach (var (through, direction) in new[]
            {
                (new Vector3(1.8f, 4f, 0.1f), new Vector3(-1f, -1f, -1f)),
                (new Vector3(1.8f, 4f, -0.1f), new Vector3(1f, -1f, 1f))
            })
            {
                var name = "through " + through.ToString("F1");
                var target = through + (direction * (through.y / -direction.y));
                var ray = Toward(target, direction);
                Assert.That(Cast(world, barriers, ray, buffer, out var point), Is.True, name);
                Assert.That(Vector3.Distance(point, target), Is.LessThan(0.001f), name + ": the floor behind, not " + point.ToString("F3"));
                Assert.That(Cast(world, null, ray, buffer, out point), Is.True, name);
                Assert.That(point.y, Is.GreaterThan(3.01f), name + " without the barriers among the undrawn boxes: on a barrier");
            }
        }

        // A ray that crosses a barrier only within InsideBarrier of its surface, across an edge
        // or almost parallel to the face it leaves through, ends on the barrier; one that crosses
        // its inside almost parallel to that face ends on the top of the wall below it.
        [Test]
        public void AGroundRayThatGrazesABarrierEnds()
        {
            var world = World(Wall, BarrierAbove, Floor);
            var buffer = new CollisionQueryBuffer();
            var barriers = Barriers(BarrierAbove);
            var alongTheTop = new Vector3(1f, -0.002f, 0f);
            foreach (var (name, through, direction, end) in new[]
            {
                ("across the edge between its top and its face toward the room", new Vector3(0f, 5f, -0.248f), Quaternion.Euler(40f, 180f, 0f) * Vector3.forward, new Vector3(0f, 5f, -0.248f)),
                ("along the wall's top 4 mm above it", new Vector3(-2f, 3.004f, 0f), alongTheTop, new Vector3(-2f, 3.004f, 0f)),
                ("along the wall's top 7 mm above it", new Vector3(-2f, 3.007f, 0f), alongTheTop, new Vector3(1.5f, 3f, 0f))
            })
            {
                var ray = new Ray(through - (direction.normalized * 20f), direction);
                Assert.That(Cast(world, barriers, ray, buffer, out var point), Is.True, name);
                Assert.That(Vector3.Distance(point, end), Is.LessThan(0.001f), name + ": " + point.ToString("F4"));
            }
        }

        // The composition root reads a scene's walls from their box colliders and their front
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
                var walls = new UndrawnBoxes(new[] { owner.GetComponent<OneSidedWall>(), null }, null);

                // Turned, the wall reaches from X 4.75 to 5.25 and faces -X.
                Assert.That(walls.Count, Is.EqualTo(1));
                Assert.That(walls.TryPass(new Vector3(0f, 1f, 0f), Vector3.right, 4.75f, out _), Is.False, "the front face");
                Assert.That(walls.TryPass(new Vector3(10f, 1f, 0f), Vector3.left, 4.75f, out var resume), Is.True, "the outer face");
                Assert.That(resume, Is.EqualTo(5.25f + UndrawnBoxes.ResumeBeyondBox).Within(0.0001f));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        // The composition root reads a scene's barriers from their boxes in their own space, which
        // turn with the barrier, and a barrier has no collider for Unity physics to meet.
        [Test]
        public void TheBarriersOfASceneAreReadFromTheirBoxes()
        {
            var owner = new GameObject("Barrier");
            try
            {
                owner.transform.SetPositionAndRotation(new Vector3(5f, 3f, 0f), Quaternion.Euler(0f, 90f, 0f));
                var barrier = owner.AddComponent<MovementBarrier>();
                barrier.Configure(new Vector3(0f, 0.5f, 0f), new Vector3(4f, 1f, 0.5f));
                Assert.That(owner.GetComponent<Collider>(), Is.Null);
                var barriers = new UndrawnBoxes(null, new[] { barrier, null });

                // Turned, the barrier reaches from X 4.75 to 5.25 and from Y 3 to 4.
                Assert.That(barriers.Count, Is.EqualTo(1));
                Assert.That(barriers.TryPass(new Vector3(0f, 3.5f, 0f), Vector3.right, 4.75f, out var resume), Is.True, "from -X");
                Assert.That(resume, Is.EqualTo(5.25f - UndrawnBoxes.InsideBarrier).Within(0.0001f));
                Assert.That(barriers.TryPass(new Vector3(10f, 3.5f, 0f), Vector3.left, 4.75f, out resume), Is.True, "from +X");
                Assert.That(resume, Is.EqualTo(5.25f - UndrawnBoxes.InsideBarrier).Within(0.0001f));
                Assert.That(barriers.TryPass(new Vector3(0f, 2.5f, 0f), Vector3.right, 4.75f, out _), Is.False, "below it");
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void PassingUndrawnBoxesAllocatesNothing()
        {
            var world = World(Wall, BarrierAbove, Floor);
            var buffer = new CollisionQueryBuffer();
            var undrawn = Walls(Wall);
            undrawn.AddBarrier(BarrierAbove);
            var ray = Toward(new Vector3(0f, 0f, -4f), Quaternion.Euler(40f, 180f, 0f) * Vector3.forward);
            var found = true;

            Assert.That(
                ManagedAllocations.Of(() =>
                {
                    found &= undrawn.TryPass(new Vector3(0f, 1f, 5f), Vector3.back, 4.75f, out _);
                    found &= undrawn.TryPass(new Vector3(0f, 4f, -5f), Vector3.forward, 4.75f, out _);
                    found &= Cast(world, undrawn, ray, buffer, out _);
                }),
                Is.Zero);
            Assert.That(found, Is.True);
        }

        // Walls that face -Z.
        private static UndrawnBoxes Walls(params CutawayBox[] boxes)
        {
            var walls = new UndrawnBoxes();
            foreach (var box in boxes)
            {
                walls.AddWall(box, Vector3.back);
            }

            return walls;
        }

        private static UndrawnBoxes Barriers(params CutawayBox[] boxes)
        {
            var barriers = new UndrawnBoxes();
            foreach (var box in boxes)
            {
                barriers.AddBarrier(box);
            }

            return barriers;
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

        private static bool Cast(ICollisionWorld world, UndrawnBoxes undrawn, Ray ray, CollisionQueryBuffer buffer, out Vector3 point)
        {
            return CutawayGroundRay.TryCast(world, null, undrawn, ray, MaximumDistance, CollisionLayers.CharacterMovement, buffer, out point);
        }
    }
}
