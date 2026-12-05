using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The building cutaway on a building that is not rectangular: a keep with an eight-sided
    // tower one storey taller, see CutawayKeepBuilding. Inside is where a storey above covers the
    // character, an outer wall is cut while it faces the camera, and any wall while it lies on
    // the line between the character and the camera seen from above.
    public sealed class CutawayKeepTests
    {
        private const float Fade = BuildingCutawayRules.FadeSeconds;

        private static readonly Vector3 KeepRoom = new Vector3(-1f, 0f, 0f);
        private static readonly Vector3 TowerRoom = new Vector3(5f, 0f, 0f);

        private CutawayKeepBuilding keep;
        private BuildingCutawayDecision decision;

        [SetUp]
        public void SetUp()
        {
            keep = new CutawayKeepBuilding();
            decision = new BuildingCutawayDecision(new[] { keep.Building });
        }

        [TearDown]
        public void TearDown()
        {
            keep.Dispose();
        }

        [Test]
        public void TheKeepValidates()
        {
            Assert.That(keep.Building.TryValidate(out var error), Is.True, error);
        }

        [Test]
        public void ACharacterIsInsideOnlyWhereAStoreyAboveCoversIt()
        {
            Assert.That(Inside(KeepRoom), Is.True, "in the keep below its roof");
            Assert.That(Inside(TowerRoom), Is.True, "in the tower's ground room");
            Assert.That(Inside(new Vector3(2f, 0f, 0f)), Is.True, "in the doorway between them");
            Assert.That(Inside(new Vector3(2.5f, 0f, 2.8f)), Is.False, "in the corner beside the tower");
            Assert.That(Inside(new Vector3(8.2f, 0f, 0f)), Is.False, "outside the tower");
            Assert.That(Inside(new Vector3(-2f, CutawayKeepBuilding.UpperFloor, 0f)), Is.False, "on the keep's roof");
            Assert.That(Inside(new Vector3(5f, CutawayKeepBuilding.UpperFloor, 0f)), Is.True, "in the tower's upper room");
            Assert.That(Inside(new Vector3(7f, CutawayKeepBuilding.UpperFloor, 1.5f)), Is.True, "near a corner of the upper room");
            Assert.That(Inside(new Vector3(7.5f, CutawayKeepBuilding.UpperFloor, 2f)), Is.False, "beyond the tower's northeast side");
            Assert.That(Inside(new Vector3(5f, CutawayKeepBuilding.RoofUnderside + 0.2f, 0f)), Is.False, "on the tower's roof");
        }

        // A tower side's outer face extends across the keep: a character that crosses that line
        // inside the keep changes nothing about the side, which stands while it faces away from
        // the camera and is not between them.
        [Test]
        public void AFarOuterWallPieceIsNotCutWhenTheCharacterCrossesTheLineOfItsFace()
        {
            var camera = new Vector3(-4f, 9f, -6f);
            var north = Part("Tower2");
            foreach (var z in new[] { 2.5f, 3.4f })
            {
                Decide(new Vector3(-4f, 0f, z), camera);
                Assert.That(decision.IsOpen(0), Is.True);
                Assert.That(decision.IsHidden(north), Is.False, "the tower's north side, at z " + z);
                Assert.That(decision.IsHidden(Part("KeepSouth")), Is.True, "the keep's south wall, at z " + z);
                Assert.That(decision.IsHidden(Part("KeepNorth")), Is.False, "the keep's north wall, at z " + z);
            }
        }

        // The camera looks at the tower from the southeast: the sides that face it are cut, those
        // that face away stand, and so does the partition behind the character.
        [Test]
        public void TheTowerSidesThatFaceTheCameraAreCutAndThoseThatFaceAwayStand()
        {
            var southeast = new Vector3(1f, 0f, -1f).normalized;
            Decide(TowerRoom, TowerRoom + (southeast * 9f) + (Vector3.up * 9f));

            AssertHidden(
                keep.Upper,
                keep.Roof,
                keep.CutRoot("Tower0"),
                keep.CutRoot("Tower6"),
                keep.CutRoot("Tower7"),
                keep.CutRoot("KeepSouth"),
                keep.CutRoot("KeepEastNorth"),
                keep.CutRoot("KeepEastSouth"));
        }

        [Test]
        public void APartitionIsCutExactlyWhileItLiesBetweenInPlan()
        {
            var partition = Part("Partition");
            Decide(KeepRoom, new Vector3(12f, 9f, 0f));
            Assert.That(decision.IsHidden(partition), Is.True, "through the doorway");
            Decide(KeepRoom, new Vector3(12f, 9f, 5f));
            Assert.That(decision.IsHidden(partition), Is.True, "through its north end");
            Decide(KeepRoom, new Vector3(12f, 9f, 8f));
            Assert.That(decision.IsHidden(partition), Is.False, "past its north end");
            Assert.That(decision.IsHidden(Part("KeepEastNorth")), Is.True, "through the keep's east wall instead");
            Decide(KeepRoom, new Vector3(-1f, 9f, -12f));
            Assert.That(decision.IsHidden(partition), Is.False, "the camera south");
        }

        [Test]
        public void ACharacterInADoorwayCutsItsWallFromEveryCameraDirection()
        {
            var doorway = new Vector3(2f, 0f, 0f);
            for (var turn = 0; turn < 360; turn += 30)
            {
                var direction = Quaternion.Euler(0f, turn, 0f) * Vector3.forward;
                Decide(doorway, doorway + (direction * 9f) + (Vector3.up * 9f));
                Assert.That(decision.IsHidden(Part("Partition")), Is.True, "the camera at " + turn + " degrees");
            }
        }

        // The character's radius keeps it 0.35 m from the keep's north wall, beyond the margin.
        [Test]
        public void ACharacterLeaningOnAWallWithTheCameraOnItsSideDoesNotCutIt()
        {
            var leaning = new Vector3(-2f, 0f, 3.45f);
            foreach (var camera in new[] { new Vector3(-11f, 9f, 3.45f), new Vector3(-2f, 9f, -3f), new Vector3(0f, 12f, 3f) })
            {
                Decide(leaning, camera);
                Assert.That(decision.IsOpen(0), Is.True);
                Assert.That(decision.IsHidden(Part("KeepNorth")), Is.False, "the camera at " + camera);
            }
        }

        // The upper storey's footprint is the keep and the tower, the roof's only the tower.
        [Test]
        public void ConcealmentFollowsTheFootprintsOfTheHiddenStoreys()
        {
            var cutaway = new WorldCutaway();
            Decide(TowerRoom, new Vector3(5f, 12f, 0f));
            cutaway.Set(decision, decision.HidesAnything, null);
            Assert.That(cutaway.Conceals(new Vector3(5f, CutawayKeepBuilding.UpperFloor, 0f)), Is.True, "in the tower's upper room");
            Assert.That(cutaway.Conceals(new Vector3(-2f, CutawayKeepBuilding.UpperFloor, 0f)), Is.True, "on the keep's hidden roof");
            Assert.That(cutaway.Conceals(new Vector3(2.5f, CutawayKeepBuilding.UpperFloor, 2.8f)), Is.False, "beside the tower");
            Assert.That(cutaway.Conceals(TowerRoom), Is.False, "on the open storey");

            // On the keep's roof, with the camera's line through the tower's upper storey.
            var onTheRoof = new Vector3(-2f, CutawayKeepBuilding.UpperFloor, 0f);
            Decide(onTheRoof, new Vector3(12f, 9f, 0f));
            cutaway.Set(decision, decision.HidesAnything, null);
            Assert.That(decision.StoreyOf(0), Is.EqualTo(1));
            Assert.That(cutaway.Conceals(new Vector3(5f, CutawayKeepBuilding.RoofUnderside + 0.2f, 0f)), Is.True, "on the tower's roof");
            Assert.That(cutaway.Conceals(new Vector3(5f, CutawayKeepBuilding.UpperFloor, 0f)), Is.False, "in the open upper room");
            Assert.That(cutaway.Conceals(new Vector3(-2f, CutawayKeepBuilding.RoofUnderside + 0.2f, 0f)), Is.False, "above the keep");
        }

        // A torch on a tower side goes off while the side is cut and comes back with it.
        [Test]
        public void ALightOnACutPieceGoesOffAndOnWithIt()
        {
            var torch = new GameObject("Torch").AddComponent<Light>();
            torch.transform.SetParent(keep.CutRoot("Tower0"), false);
            var host = new GameObject("BuildingCutaway");
            var controller = host.AddComponent<BuildingCutawayController>();
            try
            {
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(BuildingCutawayControllerTests.FadeShaderPath);
                controller.Initialize(new WorldCutaway(), null, new[] { keep.Building }, shader);
                controller.Present(TowerRoom, CutawayTestBuilding.Focus(TowerRoom), new Vector3(14f, 9f, 0f), Fade);
                Assert.That(torch.enabled, Is.False, "the east side faces the camera");
                controller.Present(TowerRoom, CutawayTestBuilding.Focus(TowerRoom), new Vector3(-4f, 9f, 0f), Fade);
                Assert.That(torch.enabled, Is.True, "the east side faces away");
            }
            finally
            {
                controller.ShowEverything();
                Object.DestroyImmediate(host);
            }
        }

        private bool Inside(Vector3 position)
        {
            var floors = new[] { 0f, CutawayKeepBuilding.UpperFloor, CutawayKeepBuilding.RoofUnderside };
            var level = BuildingCutawayRules.StoreyAt(floors, position.y, -1);
            return BuildingCutawayRules.IsInside(keep.Building.Storeys, level, position);
        }

        private void Decide(Vector3 character, Vector3 camera)
        {
            decision.Decide(character, CutawayTestBuilding.Focus(character), camera);
        }

        private int Part(string wall)
        {
            return decision.IndexOf(keep.CutRoot(wall));
        }

        // Exactly the parts with these roots are hidden by the decision itself.
        private void AssertHidden(params Transform[] roots)
        {
            for (var part = 0; part < decision.PartCount; part++)
            {
                var root = decision.PartRoot(part);
                Assert.That(decision.IsHidden(part), Is.EqualTo(System.Array.IndexOf(roots, root) >= 0), root.name);
            }
        }
    }
}
