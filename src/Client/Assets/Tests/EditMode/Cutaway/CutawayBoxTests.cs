using Mmorpg.Client.Gameplay;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The oriented boxes of the building parts: whether a point lies in one, where a ray enters
    // and leaves one, whether a segment touches one, the box around several, and the box a
    // collider takes.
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
        public void ARaysSpanLiesInTheBoxShrunkByTheInset()
        {
            var box = new CutawayBox(Vector3.zero, Quaternion.identity, new Vector3(1f, 2f, 3f));

            Assert.That(box.TryGetSpan(new Vector3(-5f, 0f, 0f), Vector3.right, 0f, out var entry, out var exit), Is.True);
            Assert.That(entry, Is.EqualTo(4f).Within(0.0001f));
            Assert.That(exit, Is.EqualTo(6f).Within(0.0001f));
            Assert.That(box.TryGetSpan(new Vector3(-5f, 0f, 0f), Vector3.right, 0.1f, out entry, out exit), Is.True, "shrunk");
            Assert.That(entry, Is.EqualTo(4.1f).Within(0.0001f));
            Assert.That(exit, Is.EqualTo(5.9f).Within(0.0001f));
            Assert.That(box.TryGetSpan(Vector3.zero, Vector3.back, 0.1f, out entry, out exit), Is.True, "from inside");
            Assert.That(entry, Is.EqualTo(-2.9f).Within(0.0001f), "behind the origin");
            Assert.That(exit, Is.EqualTo(2.9f).Within(0.0001f));

            Assert.That(box.TryGetSpan(new Vector3(-5f, 1.95f, 0f), Vector3.right, 0f, out _, out _), Is.True, "near a face");
            Assert.That(box.TryGetSpan(new Vector3(-5f, 1.95f, 0f), Vector3.right, 0.1f, out _, out _), Is.False, "within the inset of a face");
            Assert.That(box.TryGetSpan(new Vector3(-5f, 0f, 0f), Vector3.right, 1.5f, out _, out _), Is.False, "no box left");
            Assert.That(box.TryGetSpan(new Vector3(5f, 0f, 0f), Vector3.right, 0.1f, out _, out _), Is.False, "behind the origin");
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
        public void ASegmentTouchesTheBoxWhenItPassesThroughItOrWithinTheMarginBesideAFace()
        {
            var box = new CutawayBox(Vector3.zero, Quaternion.identity, new Vector3(1f, 2f, 3f));
            const float margin = 0.3f;

            Assert.That(box.Touches(new Vector3(-5f, 0f, 0f), new Vector3(5f, 0f, 0f), margin), Is.True, "through the box");
            Assert.That(box.Touches(new Vector3(-5f, 0f, 2.9f), new Vector3(5f, 0f, 2.9f), 0f), Is.True, "through it near a face");
            Assert.That(box.Touches(new Vector3(-5f, 0f, 5f), new Vector3(5f, 0f, 5f), margin), Is.False, "missing it");

            // Beside the face at z 3: within the margin and beyond it.
            Assert.That(box.Touches(new Vector3(-5f, 0f, 3.25f), new Vector3(5f, 0f, 3.25f), margin), Is.True, "within the margin");
            Assert.That(box.Touches(new Vector3(-5f, 0f, 3.35f), new Vector3(5f, 0f, 3.35f), margin), Is.False, "beyond the margin");
            Assert.That(box.Touches(new Vector3(-5f, 0f, 3.25f), new Vector3(5f, 0f, 3.25f), 0f), Is.False, "without a margin");

            // Along the line through the box, but ending before it or starting past it.
            Assert.That(box.Touches(new Vector3(-5f, 0f, 0f), new Vector3(-1.5f, 0f, 0f), margin), Is.False, "ending before the box");
            Assert.That(box.Touches(new Vector3(-5f, 0f, 0f), new Vector3(-1.25f, 0f, 0f), margin), Is.True, "ending within the margin");
            Assert.That(box.Touches(new Vector3(1.5f, 0f, 0f), new Vector3(5f, 0f, 0f), margin), Is.False, "starting past the box");
            Assert.That(box.Touches(new Vector3(5f, 0f, 0f), new Vector3(1.5f, 0f, 0f), margin), Is.False, "the other way");

            Assert.That(box.Touches(new Vector3(0.5f, 1f, 0f), new Vector3(10f, 8f, 0f), margin), Is.True, "starting inside it");
            Assert.That(box.Touches(new Vector3(0.5f, 1f, 0f), new Vector3(0.5f, 1f, 0f), margin), Is.True, "a point inside it");
            Assert.That(box.Touches(new Vector3(1.2f, 0f, 0f), new Vector3(1.2f, 0f, 0f), margin), Is.True, "a point within the margin");
            Assert.That(box.Touches(new Vector3(1.4f, 0f, 0f), new Vector3(1.4f, 0f, 0f), margin), Is.False, "a point beyond the margin");
        }

        [Test]
        public void ASegmentTouchesATurnedBoxAlongItsOwnAxes()
        {
            var rotation = Quaternion.Euler(0f, 45f, 0f);
            var box = new CutawayBox(new Vector3(10f, 0f, 0f), rotation, new Vector3(2f, 1f, 0.5f));
            var center = box.Center;
            var across = rotation * Vector3.right;
            var thin = rotation * Vector3.forward;

            Assert.That(box.Touches(center + (thin * -5f), center + (thin * 5f), 0f), Is.True, "across its thin axis");
            Assert.That(box.Touches(center + (across * 1.9f) + (thin * -5f), center + (across * 1.9f) + (thin * 5f), 0f), Is.True, "near its end");
            Assert.That(box.Touches(center + (across * 2.2f) + (thin * -5f), center + (across * 2.2f) + (thin * 5f), 0.3f), Is.True, "within the margin of its end");
            Assert.That(box.Touches(center + (across * 2.4f) + (thin * -5f), center + (across * 2.4f) + (thin * 5f), 0.3f), Is.False, "beyond the margin of its end");

            // 2.2 m from the center along the world's x lies 1.56 m beside its thin axis.
            var worldX = center + new Vector3(2.2f, 0f, 0f);
            Assert.That(box.Touches(worldX + new Vector3(0f, -5f, 0f), worldX + new Vector3(0f, 5f, 0f), 0.3f), Is.False, "upright along the world's x");
        }

        // Seen from above, the box reaches infinitely far up and down.
        [Test]
        public void ASegmentTouchesTheBoxInPlanWhateverItsHeight()
        {
            var box = new CutawayBox(Vector3.zero, Quaternion.identity, new Vector3(1f, 2f, 3f));
            const float margin = 0.3f;

            Assert.That(box.TouchesInPlan(new Vector3(-5f, 0f, 0f), new Vector3(5f, 0f, 0f), margin), Is.True, "through the box");
            Assert.That(box.TouchesInPlan(new Vector3(-5f, 50f, 0f), new Vector3(5f, 60f, 0f), margin), Is.True, "far above it");
            Assert.That(box.Touches(new Vector3(-5f, 50f, 0f), new Vector3(5f, 60f, 0f), margin), Is.False, "far above it in 3D");
            Assert.That(box.TouchesInPlan(new Vector3(0f, -40f, 0f), new Vector3(0f, 40f, 0f), margin), Is.True, "upright through it");
            Assert.That(box.TouchesInPlan(new Vector3(-5f, 0f, 3.25f), new Vector3(5f, 9f, 3.25f), margin), Is.True, "within the margin");
            Assert.That(box.TouchesInPlan(new Vector3(-5f, 0f, 3.35f), new Vector3(5f, 9f, 3.35f), margin), Is.False, "beyond the margin");
            Assert.That(box.TouchesInPlan(new Vector3(-5f, 0f, 0f), new Vector3(-1.5f, 9f, 0f), margin), Is.False, "ending before it");
            Assert.That(box.TouchesInPlan(new Vector3(0.5f, 7f, 1f), new Vector3(0.5f, 7f, 1f), margin), Is.True, "a point above it");
            Assert.That(box.TouchesInPlan(new Vector3(1.4f, 0f, 0f), new Vector3(1.4f, 0f, 0f), margin), Is.False, "a point beside it");

            // A box turned about the vertical keeps its own X and Z axes in plan.
            var rotation = Quaternion.Euler(0f, 45f, 0f);
            var turned = new CutawayBox(new Vector3(10f, 0f, 0f), rotation, new Vector3(2f, 1f, 0.5f));
            var across = rotation * Vector3.right;
            var thin = rotation * Vector3.forward;
            var nearEnd = turned.Center + (across * 2.2f) + (Vector3.up * 20f);
            Assert.That(turned.TouchesInPlan(nearEnd + (thin * -5f), nearEnd + (thin * 5f), margin), Is.True, "within the margin of its end");
            var pastEnd = turned.Center + (across * 2.4f) + (Vector3.up * 20f);
            Assert.That(turned.TouchesInPlan(pastEnd + (thin * -5f), pastEnd + (thin * 5f), margin), Is.False, "beyond the margin of its end");
        }

        [Test]
        public void TheBoxAroundBoxesHoldsEveryOneOfThemAlongTheWorldsAxes()
        {
            var turned = new CutawayBox(new Vector3(10f, 1f, 0f), Quaternion.Euler(0f, 90f, 0f), new Vector3(2f, 1f, 0.5f));
            var flat = new CutawayBox(new Vector3(-4f, -1f, 3f), Quaternion.identity, new Vector3(1f, 0.5f, 1f));
            var around = CutawayBox.Around(new[] { turned, flat });

            Assert.That(around.Rotation, Is.EqualTo(Quaternion.identity));

            // The turned box reaches x 9.5 to 10.5 and z -2 to 2; the flat one x -5 to -3,
            // y -1.5 to -0.5, and z 2 to 4.
            Assert.That(Vector3.Distance(around.Center - around.HalfExtents, new Vector3(-5f, -1.5f, -2f)), Is.LessThan(0.0001f));
            Assert.That(Vector3.Distance(around.Center + around.HalfExtents, new Vector3(10.5f, 2f, 4f)), Is.LessThan(0.0001f));

            var one = CutawayBox.Around(new[] { flat });
            Assert.That(Vector3.Distance(one.Center, flat.Center), Is.LessThan(0.0001f));
            Assert.That(Vector3.Distance(one.HalfExtents, flat.HalfExtents), Is.LessThan(0.0001f));

            var none = CutawayBox.Around(new CutawayBox[0]);
            Assert.That(none.HalfExtents, Is.EqualTo(Vector3.zero));
            Assert.That(CutawayBox.Around(null).HalfExtents, Is.EqualTo(Vector3.zero));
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
