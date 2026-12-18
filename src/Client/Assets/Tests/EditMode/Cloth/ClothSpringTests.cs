using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Cloth;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Gameplay;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The springs on the cloth's target pose hold what docs/EQUIPMENT_VISUALS_DESIGN.md promises of
    // them: a body in its bind pose shows its garments as they were made, a jump carries the cloth
    // along, the swing hardly depends on the frame time, random poses and frame times break nothing,
    // and a change of the level of detail does not jolt the cloth.
    public sealed class ClothSpringTests
    {
        private const float Step = 1f / 60f;
        private static readonly Vector3 CameraOffset = new Vector3(0f, 0.3f, -3.2f);

        private static readonly string[][] Outfits =
        {
            new[] { "WoolRobe" }, new[] { "WoolCloak" }, new[] { "WoolRobe", "WoolCloak" },
        };

        [Test]
        public void ASpinOpensTheHemInEitherDirectionAndLeavesTheAnchorAlone()
        {
            var up = new float3(0f, 1f, 0f);
            var hem = new float3(0.25f, -1f, 0f);
            var clockwise = Spin(8f, hem);
            var left = Spin(-8f, hem);
            var pressure = clockwise.Felt(float3.zero, float3.zero, 1f);
            Assert.That(pressure.x, Is.GreaterThan(0f));
            Assert.That(pressure.yz, Is.EqualTo(float2.zero));
            Assert.That(left.Felt(float3.zero, float3.zero, 1f), Is.EqualTo(pressure));
            Assert.That(clockwise.Felt(float3.zero, float3.zero, 0.5f), Is.EqualTo(0.25f * pressure));
            Assert.That(clockwise.Felt(float3.zero, float3.zero, 0f), Is.EqualTo(float3.zero));
            Assert.That(Spin(0f, hem).Felt(float3.zero, float3.zero, 1f), Is.EqualTo(float3.zero));
            Assert.That(Spin(8f, float3.zero).Felt(float3.zero, float3.zero, 1f), Is.EqualTo(float3.zero));
            Assert.That(Spin(9f, 10f * hem).Felt(float3.zero, float3.zero, 1f).x, Is.EqualTo(100f).Within(1e-4f));

            ClothSprings.Forces Spin(float speed, float3 tip)
            {
                var anchor = new ClothAnchor { FeltAngularVelocity = speed * up };
                return new ClothSprings.Forces(ClothProfile.Robe.Spring, anchor, quaternion.identity, up, tip);
            }
        }

        [Test]
        public void ASharpSwingSpreadsAcrossTheFoldWithoutFlatteningTheLegPose()
        {
            var down = new float3(0f, -0.2f, 0f);
            var forward = new float3(0f, 0f, 0.2f);
            var origin = new float3(0.5f, 1f, 0f);
            var points = new[] { origin, origin + down, origin + down + forward, origin + 2f * down + forward };
            using var targets = new NativeArray<float3>(points, Allocator.Temp);
            using var places = new NativeArray<float3>(points, Allocator.Temp);
            ClothSprings.SoftenFolds(places, targets, 0, 3);
            for (var index = 0; index < points.Length; index++)
            {
                Assert.That(math.distance(places[index], points[index]), Is.LessThan(1e-6f));
            }

            var movement = new float3(0.12f, 0f, -0.04f);
            points[2] += movement;
            points[3] += movement;
            places.CopyFrom(points);
            ClothSprings.SoftenFolds(places, targets, 0, 3);
            Assert.That(places[0], Is.EqualTo(origin));
            for (var index = 1; index < points.Length; index++)
            {
                var link = places[index] - places[index - 1];
                Assert.That(math.length(link), Is.EqualTo(0.2f).Within(1e-6f));
                Assert.That(link.x, Is.InRange(0.01f, 0.1f));
            }
        }

        [Test]
        public void APassingSleeveHoldsOnlyTheUpperCloakLinks()
        {
            var down = new float3(0f, -0.2f, 0f);
            var swing = new float3(0.12f, -0.16f, 0f);
            var points = Enumerable.Range(0, 6);
            using var targets = new NativeArray<float3>(points.Select(i => i * down).ToArray(), Allocator.Temp);
            using var places = new NativeArray<float3>(points.Select(i => i * swing).ToArray(), Allocator.Temp);
            var near = new ClothCapsule { A = swing, B = 2f * swing, Widest = 0.05f, Role = ClothRoles.Arm };
            var far = new ClothCapsule { A = swing + 1f, B = 2f * swing + 1f, Widest = 0.05f, Role = ClothRoles.Arm };
            using var capsules = new NativeArray<ClothCapsule>(new[] { far, near }, Allocator.Temp);

            ClothSprings.ClearSleeve(places, targets, 0, 5, capsules, 0, 1, 1f);
            Assert.That(places[1], Is.EqualTo(swing));
            ClothSprings.ClearSleeve(places, targets, 0, 5, capsules, 1, 1, 1f);
            for (var index = 1; index < 6; index++)
            {
                var link = places[index] - places[index - 1];
                Assert.That(math.distance(link, index <= 2 ? down : swing), Is.LessThan(1e-5f));
            }
        }

        [Test]
        public void ThighSupportKeepsLengthAndAllowsMoreSwingAtTheHemThanTheKnee()
        {
            var forward = new float3(0f, 0f, 1f);
            var swing = new float3(0.6f, 0f, 0.8f);
            var pin = new float3(1f, 2f, 3f);
            var points = Enumerable.Range(0, 5);
            using var targets = new NativeArray<float3>(points.Select(i => pin + i * forward).ToArray(), Allocator.Temp);
            using var places = new NativeArray<float3>(points.Select(i => pin + i * swing).ToArray(), Allocator.Temp);

            ClothSprings.SupportKnee(places, targets, 0, -forward);
            Assert.That(places[4], Is.EqualTo(pin + 4f * swing));
            ClothSprings.SupportKnee(places, targets, 0, forward);
            Assert.That(places[0], Is.EqualTo(pin));
            for (var index = 1; index < 5; index++)
            {
                Assert.That(math.distance(places[index], places[index - 1]), Is.EqualTo(1f).Within(1e-5f));
            }

            var knee = places[2].x - places[1].x;
            var hem = places[4].x - places[3].x;
            Assert.That(knee, Is.InRange(0.01f, 0.2f));
            Assert.That(hem, Is.InRange(0.3f, 0.6f));
        }

        [Test]
        public void APanelResistsShearAndFoldingAndKeepsItsPins()
        {
            var points = new[]
            {
                new float3(0f, 0f, 0f), new float3(0f, -1f, 0f), new float3(0f, -2f, 0f),
                new float3(1f, 0f, 0f), new float3(1f, -1f, 0f), new float3(1f, -2f, 0f),
            };
            using (var targets = new NativeArray<float3>(points, Allocator.Temp))
            using (var places = new NativeArray<float3>(points, Allocator.Temp))
            using (var multipliers = new NativeArray<float4>(points.Length, Allocator.Temp))
            {
                points[1].x = 0.25f;
                points[2].y = -1.5f;
                places.CopyFrom(points);
                ClothSprings.ConstrainPanel(places, targets, multipliers, 0, 2, 3, 2);
                Assert.That(places[0], Is.EqualTo(points[0]));
                Assert.That(places[3], Is.EqualTo(points[3]));
                Assert.That(places[1].x, Is.InRange(0.01f, 0.249f));
                Assert.That(places[2].y, Is.InRange(-1.999f, -1.501f));
                Assert.That(math.all(math.abs(multipliers[2]) > 1e-6f), Is.True);

                // One isolated chord reaches its compliant solution in one pass. Resetting
                // the multiplier on every pass would make the cloth artificially stiff.
                points[1].x = 0f;
                places.CopyFrom(points);
                multipliers.CopyFrom(new float4[points.Length]);
                ClothSprings.ConstrainPanel(places, targets, multipliers, 0, 2, 0, 0);
                var after = places[2].y;
                Assert.That(after, Is.LessThan(-1.5f));
                ClothSprings.ConstrainPanel(places, targets, multipliers, 0, 2, 0, 0);
                Assert.That(places[2].y, Is.EqualTo(after).Within(1e-6f));
            }
        }

        [Test]
        public void InTheBindPoseTheSpringsShowTheGarmentsAsTheyWereMade()
        {
            foreach (var outfit in Outfits)
            {
                using (var preview = Preview(outfit))
                {
                    // The body holds its bind pose: no clip plays, and nothing moves it.
                    preview.Frozen = true;
                    preview.Body.GetComponent<Animator>().enabled = false;
                    preview.Play(WardrobePreview.Motion.Idle);
                    foreach (var transform in preview.Body.GetComponentsInChildren<SkinnedMeshRenderer>(true).SelectMany(part => part.bones)
                                 .Where(bone => bone != null).Distinct())
                    {
                        Rest(transform, preview);
                    }

                    for (var frame = 0; frame < 90; frame++)
                    {
                        preview.Step(Step, CameraOffset);
                    }

                    Assert.That(preview.Solver.CurrentDetail, Is.EqualTo(ClothDetail.Spring), string.Join("+", outfit));
                    Assert.That(preview.Solver.SpringWeight, Is.EqualTo(1f), string.Join("+", outfit));
                    foreach (var chain in ClothChains.All)
                    {
                        var shown = preview.Solver.ParticlesOf(chain);
                        var target = preview.Solver.TargetsOf(chain);
                        for (var index = 1; index < shown.Count; index++)
                        {
                            Assert.That(Vector3.Angle(shown[index] - shown[index - 1], target[index] - target[index - 1]), Is.LessThan(0.01f),
                                string.Join("+", outfit) + " " + chain.Bones[0] + " " + index);
                        }
                    }
                }
            }
        }

        // A jump, found on its own, moves the cloth against its bone in the frame of the jump and the
        // next no more than a centimeter beyond what the same motion without the jump moves it.
        [TestCase("Jog", "Snap 3 m")]
        [TestCase("Jog", "Teleport")]
        [TestCase("Idle", "Snap 180")]
        public void AJumpCarriesTheClothAlong(string smooth, string jumping)
        {
            using (var without = Preview(new[] { "WoolRobe", "WoolCloak" }))
            using (var with = Preview(new[] { "WoolRobe", "WoolCloak" }))
            {
                var motion = ClothStressMotion.Named(jumping);
                var jump = motion.Jumps.Single();
                without.Play(ClothStressMotion.Named(smooth));
                with.Play(motion);
                var withBefore = Local(with);
                var withoutBefore = Local(without);
                var checkedFrames = 0;
                while (with.StressTime < jump + 2.5f * Step)
                {
                    without.Step(Step, CameraOffset);
                    with.Step(Step, CameraOffset);
                    var withNow = Local(with);
                    var withoutNow = Local(without);
                    if (with.StressTime >= jump)
                    {
                        var withMove = withNow.Select((place, index) => Vector3.Distance(place, withBefore[index])).Max();
                        var withoutMove = withoutNow.Select((place, index) => Vector3.Distance(place, withoutBefore[index])).Max();
                        Assert.That(withMove, Is.LessThan(withoutMove + 0.01f), "at " + with.StressTime);
                        checkedFrames++;
                    }

                    withBefore = withNow;
                    withoutBefore = withoutNow;
                }

                Assert.That(checkedFrames, Is.GreaterThanOrEqualTo(2));
            }
        }

        [Test]
        public void TheGameTellsTheClothOfAJumpTooSmallToFindOnItsOwn()
        {
            // A step of 25 cm in a frame is a speed of 15 m/s, which a body may run at, so only the
            // game knows it was a jump.
            foreach (var told in new[] { true, false })
            {
                using (var still = Preview(new[] { "WoolCloak" }))
                using (var stepped = Preview(new[] { "WoolCloak" }))
                {
                    var largest = 0f;
                    for (var frame = 0; frame < 120; frame++)
                    {
                        if (frame == 60)
                        {
                            stepped.Body.transform.position += new Vector3(0.25f, 0f, 0f);
                            if (told)
                            {
                                stepped.Solver.NotifyDiscontinuity();
                            }
                        }

                        still.Step(Step, CameraOffset);
                        stepped.Step(Step, CameraOffset);
                        largest = Mathf.Max(largest, Apart(still, stepped));
                    }

                    if (told)
                    {
                        Assert.That(largest, Is.LessThan(0.01f));
                    }
                    else
                    {
                        Assert.That(largest, Is.GreaterThan(0.01f));
                    }
                }
            }
        }

        // With the body's pose held, so only the springs and not the clips' sampling differ, the
        // chains' tips lie within a centimeter of where they lie stepped at 1/240 s, as RMS.
        [TestCase("Zig-zag")]
        [TestCase("Spin 1440")]
        [TestCase("Jog stop jog")]
        public void TheSwingHardlyDependsOnTheFrameTime(string name)
        {
            using (var preview = Preview(new[] { "WoolRobe", "WoolCloak" }))
            {
                var deviations = ClothMeasurement.FrameTimeDeviations(preview, ClothStressMotion.Named(name), true);
                foreach (var (_, rms) in deviations)
                {
                    Assert.That(rms, Is.LessThan(0.01f));
                }
            }
        }

        [Test]
        public void RandomPosesAndFrameTimesBreakNothing()
        {
            var random = new System.Random(3);
            using (var preview = Preview(new[] { "WoolRobe", "WoolCloak" }))
            {
                preview.Frozen = true;
                preview.Body.GetComponent<Animator>().enabled = false;
                var bones = preview.Body.GetComponentsInChildren<Transform>(true).GroupBy(bone => bone.name)
                    .ToDictionary(group => group.Key, group => group.First());
                var moved = new[]
                    {
                        "Hips", "Spine", "Chest", "UpperChest", "UpperLeg_L", "UpperLeg_R", "LowerLeg_L", "LowerLeg_R", "UpperArm_L",
                        "UpperArm_R",
                    }
                    .Select(name => (Bone: bones[name], Held: bones[name].localRotation)).ToArray();
                float Range(float low, float high) => low + (high - low) * (float)random.NextDouble();
                for (var frame = 0; frame < 400; frame++)
                {
                    foreach (var (bone, held) in moved)
                    {
                        bone.localRotation = held * Quaternion.Euler(Range(-70f, 70f), Range(-70f, 70f), Range(-70f, 70f));
                    }

                    var root = preview.Body.transform;
                    var jump = random.NextDouble();
                    var span = jump < 0.05 ? 50f : 0.1f;
                    root.position += new Vector3(Range(-span, span), 0f, Range(-span, span));
                    root.rotation *= Quaternion.Euler(0f, jump > 0.95 ? Range(-180f, 180f) : Range(-20f, 20f), 0f);
                    var dt = random.NextDouble() < 0.05 ? 0f : Range(0.001f, 0.25f);
                    preview.Step(Mathf.Max(dt, 1e-4f), CameraOffset);
                    foreach (var chain in ClothChains.All)
                    {
                        var anchor = bones[chain.Parent].position;
                        var reach = chain.Bones.Count * 0.35f + 0.2f;
                        foreach (var particle in preview.Solver.ParticlesOf(chain))
                        {
                            Assert.That(float.IsNaN(particle.x) || float.IsNaN(particle.y) || float.IsNaN(particle.z), Is.False, chain.Bones[0]);
                            Assert.That(Vector3.Distance(particle, anchor), Is.LessThan(reach), chain.Bones[0]);
                        }
                    }
                }
            }
        }

        // Taking the springs away and giving them back fades them out and in: fading out, the cloth
        // leaves the swing of a body that keeps its springs only by the fade's share of it, and fading
        // in, it starts from the target pose and swings only by the fade's share, so no frame jolts it
        // by more than a centimeter.
        [Test]
        public void ChangingTheLevelOfDetailDoesNotJoltTheCloth()
        {
            using (var kept = Preview(new[] { "WoolRobe", "WoolCloak" }))
            using (var changed = Preview(new[] { "WoolRobe", "WoolCloak" }))
            {
                var motion = ClothStressMotion.Named("Jog");
                kept.Play(motion);
                changed.Play(motion);
                var fadeFrames = Mathf.CeilToInt(ClothSprings.FadeSeconds / Step);
                var keptLargest = 0f;
                for (var frame = 0; frame < 240; frame++)
                {
                    changed.Springs = frame < 100 || frame >= 160;
                    kept.Step(Step, CameraOffset);
                    changed.Step(Step, CameraOffset);
                    var keptSwing = Swing(kept);
                    var changedSwing = Swing(changed);
                    keptLargest = Mathf.Max(keptLargest, keptSwing.Max(offset => offset.magnitude));
                    for (var index = 0; index < keptSwing.Count; index++)
                    {
                        if (frame >= 100 && frame < 100 + fadeFrames)
                        {
                            var faded = Mathf.Min(1f, (frame - 99) * Step / ClothSprings.FadeSeconds + 0.001f);
                            Assert.That(Vector3.Distance(changedSwing[index], keptSwing[index]),
                                Is.LessThan(faded * keptSwing[index].magnitude + 0.01f), "frame " + frame);
                        }
                        else if (frame >= 160 && frame < 160 + fadeFrames)
                        {
                            var shown = (frame - 160) * Step / ClothSprings.FadeSeconds;
                            Assert.That(changedSwing[index].magnitude, Is.LessThan(shown * keptLargest + 0.01f), "frame " + frame);
                        }
                    }
                }

                Assert.That(changed.Solver.SpringWeight, Is.EqualTo(1f));
            }
        }

        // A world that grows for another body keeps the springs of the bodies already in it: their
        // cloth swings on as the same body's cloth in a world that did not grow.
        [Test]
        public void AGrowingWorldKeepsTheSwingOfItsBodies()
        {
            using (var kept = Preview(new[] { "WoolRobe", "WoolCloak" }))
            using (var grown = Preview(new[] { "WoolRobe", "WoolCloak" }))
            using (var joining = Preview(new[] { "WoolCloak" }))
            {
                kept.Play(WardrobePreview.Motion.Jog);
                grown.Play(WardrobePreview.Motion.Jog);
                for (var frame = 0; frame < 60; frame++)
                {
                    kept.Step(Step, CameraOffset);
                    grown.Step(Step, CameraOffset);
                }

                Assert.That(Apart(kept, grown), Is.LessThan(0.0001f));

                // The world held one body; the joining body makes it grow.
                joining.Solver.ShareWorld(grown.Solver.World);
                for (var frame = 0; frame < 10; frame++)
                {
                    kept.Step(Step, CameraOffset);
                    grown.Step(Step, CameraOffset);
                    Assert.That(grown.Solver.SpringWeight, Is.EqualTo(1f), "frame " + frame);
                    Assert.That(Apart(kept, grown), Is.LessThan(0.001f), "frame " + frame);
                }
            }
        }

        // A world that reserves room for the bodies of a crowd ahead grows at once to the next
        // doubling that holds them, keeps the swing of the bodies in it, and grows no more while
        // they join.
        [Test]
        public void AWorldThatReservesRoomGrowsOnceAndKeepsTheSwingOfItsBodies()
        {
            using (var kept = Preview(new[] { "WoolRobe", "WoolCloak" }))
            using (var grown = Preview(new[] { "WoolRobe", "WoolCloak" }))
            using (var joining = Preview(new[] { "WoolCloak" }))
            {
                kept.Play(WardrobePreview.Motion.Jog);
                grown.Play(WardrobePreview.Motion.Jog);
                for (var frame = 0; frame < 60; frame++)
                {
                    kept.Step(Step, CameraOffset);
                    grown.Step(Step, CameraOffset);
                }

                var world = grown.Solver.World;
                Assert.That(world.Capacity, Is.EqualTo(1));
                Assert.That(world.Reserve(world.Count + 2), Is.True);
                Assert.That(world.Capacity, Is.EqualTo(4), "the next doubling that holds three bodies");
                Assert.That(world.Reserve(world.Count + 2), Is.False, "a world with room grows no more");
                joining.Solver.ShareWorld(world);
                Assert.That(world.Capacity, Is.EqualTo(4));
                for (var frame = 0; frame < 10; frame++)
                {
                    kept.Step(Step, CameraOffset);
                    grown.Step(Step, CameraOffset);
                    Assert.That(grown.Solver.SpringWeight, Is.EqualTo(1f), "frame " + frame);
                    Assert.That(Apart(kept, grown), Is.LessThan(0.001f), "frame " + frame);
                }
            }
        }

        private static WardrobePreview Preview(string[] garments)
        {
            var preview = new WardrobePreview(WardrobePreview.Bodies().Single(body => body.Name == "Human_Male"));
            preview.Wear(garments);
            return preview;
        }

        // Puts a bone back to its bind pose under its parent, from its renderer's bind poses.
        private static void Rest(Transform bone, WardrobePreview preview)
        {
            foreach (var part in preview.Body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var index = System.Array.IndexOf(part.bones, bone);
                if (index < 0 || index >= part.sharedMesh.bindposes.Length)
                {
                    continue;
                }

                var parentIndex = bone.parent != null ? System.Array.IndexOf(part.bones, bone.parent) : -1;
                if (parentIndex < 0 || parentIndex >= part.sharedMesh.bindposes.Length)
                {
                    return;
                }

                var local = part.sharedMesh.bindposes[parentIndex] * part.sharedMesh.bindposes[index].inverse;
                bone.localPosition = local.GetPosition();
                bone.localRotation = local.rotation;
                return;
            }
        }

        // Every particle of every chain in the frame of the bone its chain hangs from.
        private static List<Vector3> Local(WardrobePreview preview)
        {
            var bones = preview.Body.GetComponentsInChildren<Transform>(true).GroupBy(bone => bone.name)
                .ToDictionary(group => group.Key, group => group.First());
            var found = new List<Vector3>();
            foreach (var chain in ClothChains.All)
            {
                found.AddRange(preview.Solver.ParticlesOf(chain).Select(particle => bones[chain.Parent].InverseTransformPoint(particle)));
            }

            return found;
        }

        // How far every particle lies from its target pose, in the frame of the bone its chain hangs
        // from.
        private static List<Vector3> Swing(WardrobePreview preview)
        {
            var bones = preview.Body.GetComponentsInChildren<Transform>(true).GroupBy(bone => bone.name)
                .ToDictionary(group => group.Key, group => group.First());
            var found = new List<Vector3>();
            foreach (var chain in ClothChains.All)
            {
                var targets = preview.Solver.TargetsOf(chain);
                found.AddRange(preview.Solver.ParticlesOf(chain).Select((particle, index) =>
                    bones[chain.Parent].InverseTransformVector(particle - targets[index])));
            }

            return found;
        }

        // How far apart two bodies' chains lie in the frames of their bones, at most.
        private static float Apart(WardrobePreview first, WardrobePreview second)
        {
            var a = Local(first);
            var b = Local(second);
            return a.Count == b.Count
                ? a.Select((place, index) => Vector3.Distance(place, b[index])).DefaultIfEmpty(0f).Max()
                : float.PositiveInfinity;
        }
    }
}
