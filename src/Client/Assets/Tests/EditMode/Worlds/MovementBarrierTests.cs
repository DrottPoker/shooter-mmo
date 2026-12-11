using System;
using System.Linq;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Worlds;
using Mmorpg.GameSimulation;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Tests.EditMode
{
    // A movement barrier in a scene as the collision bake reads it: one box for character
    // movement alone where the barrier's box lies, turned and scaled with its object, which a
    // walker meets and combat's queries never do. It has no collider, so the orbit camera's cast
    // and the pointer picker, which ask Unity physics, never meet it.
    public sealed class MovementBarrierTests
    {
        private const float Tolerance = 0.0001f;

        [Test]
        public void ABarrierBakesAsAMovementOnlyBoxAndHasNoCollider()
        {
            var root = new GameObject("Environment");
            try
            {
                var barrier = Barrier(root, "Barrier");
                barrier.transform.SetPositionAndRotation(new Vector3(5f, 3f, 0f), Quaternion.Euler(0f, 90f, 0f));
                barrier.transform.localScale = new Vector3(2f, 1f, 1f);
                barrier.Configure(new Vector3(0f, 0.5f, 0f), new Vector3(4f, 1f, 0.5f));
                Barrier(root, "Disabled").enabled = false;
                Barrier(root, "Inactive").gameObject.SetActive(false);
                Assert.That(root.GetComponentsInChildren<Collider>(true), Is.Empty);

                var boxes = WorldCollisionBaker.MovementBarrierBoxes(root.transform);

                Assert.That(boxes, Has.Length.EqualTo(1));
                var box = boxes[0];
                Assert.That(box.LayerMask, Is.EqualTo(CollisionLayers.CharacterMovement));
                Assert.That(box.SourcePath, Does.EndWith("/Environment/Barrier#MovementBarrier0"));
                Assert.That(Vector3.Distance(new Vector3(box.CenterX, box.CenterY, box.CenterZ), new Vector3(5f, 3.5f, 0f)), Is.LessThan(Tolerance));
                Assert.That(box.HalfExtentX, Is.EqualTo(4f).Within(Tolerance));
                Assert.That(box.HalfExtentY, Is.EqualTo(0.5f).Within(Tolerance));
                Assert.That(box.HalfExtentZ, Is.EqualTo(0.25f).Within(Tolerance));
                var rotation = new Quaternion(box.RotationX, box.RotationY, box.RotationZ, box.RotationW);
                Assert.That(Quaternion.Angle(rotation, Quaternion.Euler(0f, 90f, 0f)), Is.LessThan(0.01f));

                // Compiled as the bake compiles it: turned, the box reaches from X 4.75 to 5.25 and
                // from Y 3 to 4, where a walker's ray meets it and combat's passes.
                var world = Compile(boxes);
                var around = new CollisionAabb(new SimulationVector3(0f, 0f, -10f), new SimulationVector3(10f, 10f, 10f));
                var movement = new CollisionQueryBuffer();
                world.QueryShapes(around, CollisionLayers.CharacterMovement, movement);
                Assert.That(movement.Shapes, Has.Count.EqualTo(1));
                var combat = new CollisionQueryBuffer();
                world.QueryShapes(around, CollisionLayers.CombatQueries, combat);
                Assert.That(combat.Shapes, Is.Empty);

                var origin = new SimulationVector3(0f, 3.5f, 0f);
                var right = new SimulationVector3(1f, 0f, 0f);
                Assert.That(CollisionRaycast.TryRaycast(world, origin, right, 20f, CollisionLayers.CharacterMovement, movement, out var hit), Is.True);
                Assert.That(hit.Distance, Is.EqualTo(4.75f).Within(0.001f));
                Assert.That(CollisionRaycast.TryRaycast(world, origin, right, 20f, CollisionLayers.CombatQueries, combat, out _), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ABarrierWithoutRoomInItIsRefused()
        {
            var root = new GameObject("Environment");
            try
            {
                Barrier(root, "Flat").Configure(Vector3.zero, new Vector3(4f, 0f, 0.5f));

                Assert.That(
                    () => WorldCollisionBaker.MovementBarrierBoxes(root.transform),
                    Throws.InstanceOf<InvalidOperationException>().With.Message.Contains("Flat"));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static MovementBarrier Barrier(GameObject root, string name)
        {
            var owner = new GameObject(name);
            owner.transform.SetParent(root.transform, false);
            return owner.AddComponent<MovementBarrier>();
        }

        private static ChunkedStaticCollisionWorld Compile(CollisionBoxAuthoringEntry[] boxes)
        {
            var bake = CollisionWorldCompiler.Compile(new CollisionWorldAuthoringDocument
            {
                FormatVersion = CollisionDataFormat.Version,
                WorldId = "development-world-1",
                ChunkSize = 32f,
                Boxes = boxes
            });
            return new ChunkedStaticCollisionWorld(
                bake.Manifest.WorldId,
                bake.Manifest.Revision,
                bake.Manifest.ChunkSize,
                bake.Chunks.Select(chunk => CollisionChunkCodec.Decode(chunk.Data)));
        }
    }
}
