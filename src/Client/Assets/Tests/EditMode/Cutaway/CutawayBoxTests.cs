using Mmorpg.Client.Gameplay;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The oriented boxes of the hidden building parts: whether a point lies in one, where a ray
    // leaves one, and the box a collider takes.
    public sealed class CutawayBoxTests
    {
        [Test]
        public void APointLiesInTheBoxUpToTheTolerance()
        {
            var box = new CutawayBox(new Vector3(10f, 0f, 0f), Quaternion.identity, Vector3.one);

            Assert.That(box.Contains(new Vector3(10f, 0f, 0f), 0f), Is.True);
            Assert.That(box.Contains(new Vector3(11f, 1f, -1f), 0f), Is.True, "a corner");
            Assert.That(box.Contains(new Vector3(11.04f, 0f, 0f), 0.05f), Is.True);
            Assert.That(box.Contains(new Vector3(11.06f, 0f, 0f), 0.05f), Is.False);
            Assert.That(box.Contains(new Vector3(10f, -1.06f, 0f), 0.05f), Is.False);
        }

        [Test]
        public void ARayLeavesTheBoxAtItsFarFace()
        {
            var box = new CutawayBox(Vector3.zero, Quaternion.identity, new Vector3(1f, 2f, 3f));

            Assert.That(box.TryGetExit(new Vector3(-5f, 0f, 0f), Vector3.right, out var through), Is.True);
            Assert.That(through, Is.EqualTo(6f).Within(0.0001f));
            Assert.That(box.TryGetExit(new Vector3(0f, 10f, 0f), Vector3.down, out var down), Is.True);
            Assert.That(down, Is.EqualTo(12f).Within(0.0001f));
            Assert.That(box.TryGetExit(Vector3.zero, Vector3.back, out var inside), Is.True, "from inside");
            Assert.That(inside, Is.EqualTo(3f).Within(0.0001f));

            Assert.That(box.TryGetExit(new Vector3(-5f, 2.5f, 0f), Vector3.right, out _), Is.False, "past the box");
            Assert.That(box.TryGetExit(new Vector3(5f, 0f, 0f), Vector3.right, out _), Is.False, "behind the origin");
            var diagonal = new Vector3(1f, 0f, 1f).normalized;
            Assert.That(box.TryGetExit(new Vector3(-5f, 0f, -5f), diagonal, out var slanted), Is.True);
            Assert.That(slanted, Is.EqualTo(6f * Mathf.Sqrt(2f)).Within(0.0001f), "through the side face at x 1");
        }

        [Test]
        public void ARotatedBoxContainsAndLeavesAlongItsOwnAxes()
        {
            var rotation = Quaternion.Euler(0f, 45f, 0f);
            var box = new CutawayBox(Vector3.zero, rotation, new Vector3(2f, 1f, 0.5f));

            Assert.That(box.Contains(rotation * new Vector3(1.9f, 0f, 0f), 0f), Is.True, "along its long axis");
            Assert.That(box.Contains(new Vector3(1.9f, 0f, 0f), 0f), Is.False, "the same distance along the world's x");
            Assert.That(box.Contains(rotation * new Vector3(0f, 0f, 0.54f), 0.05f), Is.True);

            // Along the world's x the ray crosses the thin axis at 45 degrees.
            Assert.That(box.TryGetExit(new Vector3(-10f, 0f, 0f), Vector3.right, out var exit), Is.True);
            Assert.That(exit, Is.EqualTo(10f + (0.5f * Mathf.Sqrt(2f))).Within(0.0001f));
            Assert.That(box.TryGetExit(rotation * new Vector3(-10f, 0f, 0f), rotation * Vector3.right, out var along), Is.True);
            Assert.That(along, Is.EqualTo(12f).Within(0.0001f));
        }

        [Test]
        public void ABoxColliderGivesItsBoxAndAMeshColliderTheBoundsOfItsMesh()
        {
            var boxObject = new GameObject("Box");
            var meshObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                boxObject.transform.SetPositionAndRotation(new Vector3(1f, 2f, 3f), Quaternion.Euler(0f, 30f, 0f));
                boxObject.transform.localScale = new Vector3(2f, 1f, 4f);
                var collider = boxObject.AddComponent<BoxCollider>();
                collider.center = new Vector3(0.5f, 0f, 0f);
                collider.size = new Vector3(1f, 2f, 0.5f);

                var box = CutawayBox.FromCollider(collider);
                Assert.That(Vector3.Distance(box.Center, boxObject.transform.TransformPoint(collider.center)), Is.LessThan(0.0001f));
                Assert.That(Quaternion.Angle(box.Rotation, boxObject.transform.rotation), Is.LessThan(0.01f));
                Assert.That(Vector3.Distance(box.HalfExtents, new Vector3(1f, 1f, 1f)), Is.LessThan(0.0001f));

                Object.DestroyImmediate(meshObject.GetComponent<BoxCollider>());
                meshObject.transform.position = new Vector3(0f, 5f, 0f);
                meshObject.transform.localScale = new Vector3(3f, 1f, 1f);
                var meshCollider = meshObject.AddComponent<MeshCollider>();
                var meshBox = CutawayBox.FromCollider(meshCollider);
                Assert.That(Vector3.Distance(meshBox.Center, new Vector3(0f, 5f, 0f)), Is.LessThan(0.0001f));
                Assert.That(Vector3.Distance(meshBox.HalfExtents, new Vector3(1.5f, 0.5f, 0.5f)), Is.LessThan(0.0001f));
            }
            finally
            {
                Object.DestroyImmediate(boxObject);
                Object.DestroyImmediate(meshObject);
            }
        }
    }
}
