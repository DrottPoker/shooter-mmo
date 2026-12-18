using System.Linq;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Gameplay;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The cloth stress motions keep their courses, the Wardrobe plays them as the game shows a body,
    // and ClothMotionMeter finds what it measures, as docs/EQUIPMENT_VISUALS_DESIGN.md describes
    // under Measuring The Cloth.
    public sealed class ClothStressMotionTests
    {
        private const float Step = 1f / 60f;

        [Test]
        public void ADisplacedHemKeepsItsOrderUntilItCrossesOrReverses()
        {
            var hem = new[] { Vector3.left, Vector3.forward, Vector3.right, Vector3.back, Vector3.left + Vector3.back }
                .Select(point => point + 3f * Vector3.back).ToArray();
            Assert.That(ClothMotionMeter.HemInOrder(hem, Vector3.up), Is.True);
            Assert.That(ClothMotionMeter.HemInOrder(hem.Reverse().ToArray(), Vector3.up), Is.False);
            (hem[3], hem[4]) = (hem[4], hem[3]);
            Assert.That(ClothMotionMeter.HemInOrder(hem, Vector3.up), Is.False);
        }

        [Test]
        public void EveryMotionStartsWhereTheBodyStandsAndKeepsItsPhasesInside()
        {
            Assert.That(ClothStressMotion.All.Select(motion => motion.Name).Distinct().Count(), Is.EqualTo(ClothStressMotion.All.Count));
            foreach (var motion in ClothStressMotion.All)
            {
                Assert.That(motion.Seconds, Is.GreaterThan(1f), motion.Name);
                Assert.That(motion.At(0f).Position.magnitude, Is.LessThan(1e-4f), motion.Name);
                foreach (var (start, end) in motion.Steady)
                {
                    Assert.That(start, Is.GreaterThanOrEqualTo(0f).And.LessThan(end), motion.Name);
                    Assert.That(end, Is.LessThanOrEqualTo(motion.Seconds + 1e-4f), motion.Name);
                }

                Assert.That(motion.Jumps.All(jump => jump > 0f && jump < motion.Seconds), Is.True, motion.Name);
                Assert.That(motion.Frames().Sum(), Is.GreaterThanOrEqualTo(motion.Seconds), motion.Name);
            }
        }

        [TestCase("Spin 720", 720f)]
        [TestCase("Spin 2880", 2880f)]
        public void ASpinTurnsTheBodyAtItsRateOnTheSpot(string name, float rate)
        {
            var motion = ClothStressMotion.Named(name);
            var (start, end) = motion.Spin.Value;
            var quarter = 90f / rate;
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(motion.At(start).Yaw + 90f, motion.At(start + quarter).Yaw)), Is.LessThan(1f));
            Assert.That(Vector3.Distance(motion.At(start).Position, motion.At(end).Position), Is.LessThan(1e-3f));
            Assert.That(motion.Settle.Value.Start, Is.EqualTo(end).Within(1e-4f));
            Assert.That(motion.Settle.Value.End, Is.EqualTo(motion.Seconds).Within(1e-4f));
        }

        [Test]
        public void AJumpLandsAtOnce()
        {
            var motion = ClothStressMotion.Named("Snap 3 m");
            var jump = motion.Jumps.Single();
            var before = motion.At(jump - 0.0005f).Position;
            var after = motion.At(jump + 0.0005f).Position;
            Assert.That(Vector3.Distance(before, after), Is.EqualTo(3f).Within(0.02f));
            Assert.That(Vector3.Distance(motion.At(jump - 0.1f).Position, before), Is.EqualTo(0.1f * HumanLocomotion.JogSpeed).Within(0.02f));
        }

        [Test]
        public void JerkIsMeasuredFromEachFramesOwnTime()
        {
            // Steady speed and steady acceleration in frames of different length have no jerk.
            var times = new[] { 0f, 1f / 30f, 1f / 30f + 1f / 144f, 1f / 30f + 1f / 144f + 1f / 60f };
            Vector3 Moving(float time) => new Vector3(2f * time, 0f, 0f);
            Vector3 Speeding(float time) => new Vector3(0f, 1.5f * time * time, 0f);
            foreach (var place in new System.Func<float, Vector3>[] { Moving, Speeding })
            {
                Assert.That(ClothMotionMeter.Jerk(place(times[3]), place(times[2]), place(times[1]), place(times[0]),
                    times[3] - times[2], times[2] - times[1], times[1] - times[0]), Is.LessThan(1e-2f));
            }

            // In equal frames a cube of the time has the jerk 6.
            Vector3 Cube(float time) => new Vector3(0f, 0f, time * time * time);
            Assert.That(ClothMotionMeter.Jerk(Cube(0.3f), Cube(0.2f), Cube(0.1f), Cube(0f), 0.1f, 0.1f, 0.1f), Is.EqualTo(6f).Within(1e-2f));
        }

        [Test]
        public void TheNetworkMotionShowsTheCourseAsTheGamePresentsARemoteBody()
        {
            using (var preview = new WardrobePreview(WardrobePreview.Bodies().Single(body => body.Name == "Human_Male")))
            {
                var motion = ClothStressMotion.Named("Network 15 Hz");
                preview.Play(motion);
                for (var frame = 0; frame < 90; frame++)
                {
                    preview.Step(Step, Vector3.back * 3f);
                }

                // Four ticks behind the newest snapshot, as remote bodies are shown at 30 ticks and 15 snapshots a second.
                var delay = RemoteMovementPresenter.InterpolationDelayTicks(ClothStressMotion.NetworkTickRateHz,
                    ClothStressMotion.NetworkSnapshotRateHz) / (float)ClothStressMotion.NetworkTickRateHz;
                var shown = preview.Body.transform.position;
                Assert.That(Vector3.Distance(shown, motion.At(preview.StressTime - delay).Position), Is.LessThan(0.15f));
                Assert.That(Vector3.Distance(shown, motion.At(preview.StressTime).Position), Is.GreaterThan(0.3f));
            }
        }

        [Test]
        public void AJogAfterATurnMovesForwardAgain()
        {
            using (var preview = new WardrobePreview(WardrobePreview.Bodies().Single(body => body.Name == "Human_Male")))
            {
                preview.Play(ClothStressMotion.Named("Turn 90"));
                for (var frame = 0; frame < 180; frame++)
                {
                    preview.Step(Step, Vector3.back * 3f);
                }

                Assert.That(Quaternion.Angle(preview.Body.transform.rotation, Quaternion.identity), Is.GreaterThan(45f), "turned");
                preview.Play(WardrobePreview.Motion.Jog);
                var start = preview.Body.transform.position;
                preview.Step(0.5f, Vector3.back * 3f);
                Assert.That(Quaternion.Angle(preview.Body.transform.rotation, Quaternion.identity), Is.LessThan(1e-3f));
                Assert.That(Vector3.Distance(preview.Body.transform.position, start + Vector3.forward * (0.5f * HumanLocomotion.JogSpeed)),
                    Is.LessThan(1e-3f));
            }
        }

        [Test]
        public void TheMeterFindsALegThatComesThroughTheCloth()
        {
            using (var preview = new WardrobePreview(WardrobePreview.Bodies().Single(body => body.Name == "Human_Male")))
            using (var meter = new ClothMotionMeter(preview))
            {
                preview.Wear(new[] { "WoolRobe" });
                preview.Step(Step, Vector3.back * 3f);
                meter.Sample(null, 0f, Step, true);
                Assert.That(meter.LastPoked, Is.EqualTo(0), "standing");

                // The knee raised high in front, and the robe's chains left where they hang.
                var bones = preview.Body.GetComponentsInChildren<Transform>(true).GroupBy(bone => bone.name)
                    .ToDictionary(group => group.Key, group => group.First());
                var thigh = bones["UpperLeg_R"];
                var along = (bones["LowerLeg_R"].position - thigh.position).normalized;
                thigh.rotation = Quaternion.FromToRotation(along, preview.Body.transform.forward) * thigh.rotation;
                // The skirt from the waist moves with the hips above its chains, so the knee comes
                // through below them only.
                meter.Sample(null, 0f, Step, true);
                Assert.That(meter.LastPoked, Is.GreaterThan(5));
                Assert.That(meter.LastPokeDepth, Is.GreaterThan(0.03f));
            }
        }

        [TestCase("Human_Male", false)]
        [TestCase("Human_Male", true)]
        [TestCase("Human_Female", false)]
        [TestCase("Human_Female", true)]
        public void TheRobeAndCloakStayInOrderAsTheBodyFalls(string bodyName, bool springs)
        {
            using (var preview = new WardrobePreview(WardrobePreview.Bodies().Single(body => body.Name == bodyName)))
            {
                preview.Wear(new[] { "WoolRobe", "WoolCloak" });
                preview.Springs = springs;
                foreach (var motion in new[] { "Death", "DeathForward" })
                {
                    var report = ClothMeasurement.Run(preview, ClothStressMotion.Named(motion), meshEvery: 1);
                    Assert.That(report.Frames, Is.GreaterThan(200), motion);
                    Assert.That(report.LegPokeDepth, Is.Zero, motion);
                    Assert.That(report.LayerPokeDepth, Is.Zero, motion);
                    Assert.That(report.OrderBreaks, Is.Zero, motion);
                }
            }
        }

        [TestCase("Human_Male", "WoolRobe", "Walk", 0.015f)]
        [TestCase("Human_Male", "WoolRobe", "Jog", 0.025f)]
        [TestCase("Human_Female", "WoolRobe", "Jog", 0.025f)]
        [TestCase("Human_Male", "WoolCloak", "Walk", 0f)]
        [TestCase("Human_Male", "WoolCloak", "Jog", 0f)]
        [TestCase("Human_Female", "WoolCloak", "Jog", 0f)]
        public void TheLegsStayUnderTheCloth(string bodyName, string garment, string motion, float deepest)
        {
            using (var preview = new WardrobePreview(WardrobePreview.Bodies().Single(body => body.Name == bodyName)))
            {
                preview.Wear(new[] { garment });
                var report = ClothMeasurement.Run(preview, ClothStressMotion.Named(motion));
                Assert.That(report.Frames, Is.GreaterThan(200));
                Assert.That(report.LegPokeDepth, Is.LessThanOrEqualTo(deepest));
            }
        }

        [Test]
        public void TheArmProbeFindsOnlyTheHandMovedIntoTheSkirt()
        {
            using var preview = new WardrobePreview(WardrobePreview.Bodies().Single(body => body.Name == "Human_Female"));
            preview.Wear(new[] { "WoolRobe", "LeatherGloves" });
            preview.Play(ClothStressMotion.Named("Death"));
            preview.Step(Step, new Vector3(0f, 0.3f, -3.2f));
            using var meter = new ClothMotionMeter(preview);
            Assert.That(meter.ArmIntersections(), Is.EqualTo((false, false)));

            var joints = preview.Body.GetComponentsInChildren<Transform>();
            foreach (var side in new[] { "L", "R" })
            {
                var arm = joints.Single(joint => joint.name == "UpperArm_" + side);
                var start = arm.rotation;
                arm.rotation = Quaternion.AngleAxis(side == "L" ? 7f : -7f, Vector3.forward) * start;
                Assert.That(meter.ArmIntersections(), Is.EqualTo((side == "L", side == "R")));
                arm.rotation = start;
            }
        }

        [TestCase("Human_Male", false)]
        [TestCase("Human_Male", true)]
        [TestCase("Human_Female", false)]
        [TestCase("Human_Female", true)]
        public void HandsAndForearmsClearTheSkirtThroughTheFallAndStride(string bodyName, bool springs)
        {
            using var preview = new WardrobePreview(WardrobePreview.Bodies().Single(body => body.Name == bodyName));
            preview.Springs = springs;
            using var meter = new ClothMotionMeter(preview);
            foreach (var garments in new[]
                     {
                         new[] { "WoolRobe", "LeatherBoots" },
                         new[] { "WoolRobe", "LeatherBoots", "LeatherGloves", "WoolCloak" },
                     })
            {
                preview.Wear(garments);
                // Include the idle lead-in, the fall until landing and two full running strides.
                foreach (var motion in new[] { "Death", "DeathForward", "Jog" })
                {
                    preview.Play(ClothStressMotion.Named(motion));
                    var frames = motion == "DeathForward" ? 150 : 100;
                    for (var frame = 1; frame <= frames; frame++)
                    {
                        preview.Step(Step, new Vector3(0f, 0.3f, -3.2f));
                        var contact = meter.ArmIntersections();
                        if (contact.Left || contact.Right)
                        {
                            Assert.Fail($"{string.Join(", ", garments)} in {motion} frame {frame}, left {contact.Left}, right {contact.Right}");
                        }
                    }
                }
            }
        }

        [TestCase("Human_Male")]
        [TestCase("Human_Female")]
        public void TheCloakEdgeStaysOffTheSleevesInSharpTurns(string bodyName)
        {
            using var preview = new WardrobePreview(WardrobePreview.Bodies().Single(body => body.Name == bodyName));
            preview.Wear(new[] { "WoolRobe", "WoolCloak" });
            preview.Springs = true;
            using var meter = new ClothMotionMeter(preview);
            foreach (var name in new[] { "Network 15 Hz", "Turn 180" })
            {
                var motion = ClothStressMotion.Named(name);
                preview.Play(motion);
                foreach (var step in motion.Frames(Step))
                {
                    preview.Step(step, new Vector3(0f, 0.3f, -3.2f));
                    Assert.That(meter.ArmIntersections(), Is.EqualTo((false, false)), $"{name} at {preview.StressTime:F3} s");
                }
            }
        }

        [TestCase("Human_Male")]
        [TestCase("Human_Female")]
        public void TheSideSeamStaysCloseToTheHipOppositeAnOpeningThigh(string bodyName)
        {
            using var preview = new WardrobePreview(WardrobePreview.Bodies().Single(body => body.Name == bodyName));
            preview.Wear(new[] { "WoolRobe", "WoolCloak" });
            preview.Play(ClothStressMotion.Named("Death"));
            var left = ClothChains.All.Single(chain => chain.Bones[0] == "SkirtSide1_L");
            var right = ClothChains.All.Single(chain => chain.Bones[0] == "SkirtSide1_R");
            // In the backward fall the left knee opens while the right stays close.
            for (var frame = 0; frame < 58; frame++)
            {
                preview.Step(Step, new Vector3(0f, 0.3f, -3.2f));
            }

            var across = preview.Solver.CaptureKinematics("crouch").right;
            var near = preview.Solver.ParticlesOf(right);
            var open = preview.Solver.ParticlesOf(left);
            Assert.That(Vector3.Dot(near[1] - near[0], across), Is.InRange(-0.06f, 0.025f));
            Assert.That(Vector3.Dot(open[1] - open[0], -across), Is.GreaterThan(0.07f));
        }

        [TestCase("Human_Male", false)]
        [TestCase("Human_Male", true)]
        [TestCase("Human_Female", false)]
        [TestCase("Human_Female", true)]
        public void TheSkirtRoundsBothKneesWithoutMovingTheCreaseToTheHip(string bodyName, bool springs)
        {
            var front = ClothChains.All.Where(chain => chain.Kind == ClothChainKind.Skirt && Mathf.Abs(chain.Angle) < 90f).ToArray();
            Assert.That(front.Length, Is.EqualTo(3));
            using var preview = new WardrobePreview(WardrobePreview.Bodies().Single(body => body.Name == bodyName));
            preview.Wear(new[] { "WoolRobe", "WoolCloak" });
            preview.Springs = springs;
            foreach (var motion in new[] { "Walk", "Jog" })
            {
                preview.Play(ClothStressMotion.Named(motion));
                var last = new float[front.Length];
                var hip = 0f;
                var knee = 0f;
                var change = 0f;
                var lift = 0f;
                // Let the transition finish before sampling both halves of a stride.
                for (var frame = 0; frame < 150; frame++)
                {
                    preview.Step(Step, new Vector3(0f, 0.3f, -3.2f));
                    if (frame < 60)
                    {
                        continue;
                    }

                    for (var index = 0; index < front.Length; index++)
                    {
                        var points = preview.Solver.ParticlesOf(front[index]);
                        var thigh = points[2] - points[1];
                        var bend = Vector3.Angle(thigh, points[3] - points[2]);
                        hip = Mathf.Max(hip, Vector3.Angle(points[1] - points[0], thigh));
                        knee = Mathf.Max(knee, bend);
                        lift = Mathf.Max(lift, Vector3.Dot(points[2] - points[0], preview.Body.transform.forward));
                        if (frame > 60)
                        {
                            change = Mathf.Max(change, Mathf.Abs(last[index] - bend));
                        }

                        last[index] = bend;
                    }
                }

                Assert.That(lift, Is.GreaterThan(motion == "Jog" ? 0.25f : 0.15f), motion);
                Assert.That(hip, Is.LessThan(42f), motion);
                Assert.That(knee, Is.LessThan(motion == "Jog" ? 68f : 42f), motion);
                Assert.That(change, Is.LessThan(motion == "Jog" ? 18f : 12f), motion);
            }
        }

        // Sample every frame. The heel could slip through for just one frame in a stride.
        [TestCase("Human_Male", false)]
        [TestCase("Human_Male", true)]
        [TestCase("Human_Female", false)]
        [TestCase("Human_Female", true)]
        public void AHighHeelClearsBothLayersWithoutFoldingTheCloakAtTheWaist(string bodyName, bool springs)
        {
            var motion = ClothStressMotion.Named("Jog");
            var center = ClothChains.All.Single(chain => chain.Bones[0] == "CloakCenter1");
            using (var preview = new WardrobePreview(WardrobePreview.Bodies().Single(body => body.Name == bodyName)))
            {
                foreach (var (label, garments) in ClothMeasurement.Outfits)
                {
                    preview.Wear(garments);
                    preview.Springs = springs;
                    preview.Play(motion);
                    using (var meter = new ClothMotionMeter(preview))
                    {
                        var peak = 0f;
                        var change = 0f;
                        var last = -1f;
                        for (var frame = 0; frame < 120; frame++)
                        {
                            preview.Step(Step, new Vector3(0f, 0.3f, -3.2f));
                            meter.Sample(motion, preview.StressTime, Step, true);
                            if (frame < 60 || !garments.Contains("WoolCloak"))
                            {
                                continue;
                            }

                            var points = preview.Solver.ParticlesOf(center);
                            var bend = Vector3.Angle(points[2] - points[1], points[3] - points[2]);
                            peak = Mathf.Max(peak, bend);
                            if (last >= 0f)
                            {
                                change = Mathf.Max(change, Mathf.Abs(last - bend));
                            }

                            last = bend;
                        }

                        Assert.That(peak, Is.LessThan(20f), label);
                        Assert.That(change, Is.LessThan(8f), label);
                        Assert.That(meter.Report.LegPokeDepth, Is.Zero, label);
                        Assert.That(meter.Report.LayerPokeDepth, Is.Zero, label);
                        Assert.That(meter.Report.OrderBreaks, Is.Zero, label);
                    }
                }
            }
        }

        [TestCase("Human_Male")]
        [TestCase("Human_Female")]
        public void TheHemsOpenInATurnAndRecoverAfterTheStop(string bodyName)
        {
            using var preview = new WardrobePreview(WardrobePreview.Bodies().Single(body => body.Name == bodyName));
            var spin = ClothStressMotion.Named("Spin 720");
            var stop = ClothStressMotion.Named("Jog stop jog");
            foreach (var (label, garments) in ClothMeasurement.Outfits)
            {
                preview.Wear(garments);
                var turn = ClothMeasurement.Run(preview, spin, meshEvery: 1);
                Assert.That(turn.Flare, Is.InRange(0.06f, 0.16f), label);
                Assert.That(turn.SettleSeconds, Is.LessThan(0.4f), label);
                Assert.That(turn.OrderBreaks, Is.Zero, label);
                Assert.That(turn.LayerPokeDepth, Is.Zero, label);

                var halt = ClothMeasurement.Run(preview, stop, meshEvery: 1);
                Assert.That(halt.SettleSeconds, Is.LessThan(0.5f), label);
                Assert.That(halt.OrderBreaks, Is.Zero, label);
                Assert.That(halt.LegPokeDepth, Is.Zero, label);
                Assert.That(halt.LayerPokeDepth, Is.Zero, label);
            }
        }

        // A spin flares the hems out, keeps the skirt's chains in their order and the
        // legs and the robe under the cloth, and the cloth settles soon after it.
        [TestCase("Human_Male", "Spin 720")]
        [TestCase("Human_Male", "Spin 2880")]
        [TestCase("Human_Female", "Spin 720")]
        [TestCase("Human_Female", "Spin 2880")]
        public void ASpinFlaresTheClothOutAndItSettles(string bodyName, string name)
        {
            using (var preview = new WardrobePreview(WardrobePreview.Bodies().Single(body => body.Name == bodyName)))
            {
                preview.Wear(new[] { "WoolRobe", "WoolCloak" });
                var report = ClothMeasurement.Run(preview, ClothStressMotion.Named(name), meshEvery: 1);
                Assert.That(report.Frames, Is.GreaterThan(300));
                Assert.That(report.Flare, Is.GreaterThan(0.05f));
                Assert.That(report.SettleSeconds, Is.LessThan(1.5f));
                Assert.That(report.OrderBreaks, Is.EqualTo(0));
                Assert.That(report.LegPokeDepth, Is.LessThanOrEqualTo(0f));
                Assert.That(report.LayerPokeDepth, Is.LessThan(0.01f));
                Assert.That(float.IsNaN(report.JerkRms) || float.IsInfinity(report.JerkRms), Is.False);
            }
        }

        // A remote body seen through the network's 15 snapshots a second moves its cloth no more
        // jerkily than the same course moved smoothly.
        [Test]
        public void TheNetworkDoesNotMakeTheClothJerkier()
        {
            using (var preview = new WardrobePreview(WardrobePreview.Bodies().Single(body => body.Name == "Human_Male")))
            {
                preview.Wear(new[] { "WoolRobe", "WoolCloak" });
                var smooth = ClothMeasurement.Run(preview, ClothStressMotion.Named("Zig-zag"), meshEvery: 1000);
                var network = ClothMeasurement.Run(preview, ClothStressMotion.Named("Network 15 Hz"), meshEvery: 1000);
                Assert.That(network.JerkRms, Is.LessThan(1.2f * smooth.JerkRms));
            }
        }
    }
}
