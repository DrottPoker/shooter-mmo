using Mmorpg.Client.Editor;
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
    // the line between the character and the camera seen from above. The imported pilot keep
    // shows that a building opens on approach and that the storey above shows early on real
    // stairs.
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
                controller.Initialize(new WorldCutaway(), null, new[] { keep.Building }, null, shader);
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

        [Test]
        public void ThePilotKeepOpensForACharacterWithinReachOfItsGateWall()
        {
            using (var pilot = new PilotKeep())
            {
                // North of the gate, 3.5 m and then 2.5 m from the north wall's outer face at Z 5,
                // with the camera behind the character.
                var behind = new Vector3(0f, 9.2f, 9.2f);
                var away = new Vector3(-1f, 0f, 8.5f);
                pilot.Decide(away, away + behind);
                Assert.That(pilot.Decision.IsOpen(0), Is.False, "3.5 m from the wall");

                var near = new Vector3(-1f, 0f, 7.5f);
                pilot.Decide(near, near + behind);
                Assert.That(pilot.Decision.StoreyOf(0), Is.EqualTo(0), "2.5 m from the wall");
                pilot.AssertStoreysHiddenAbove(0);
                Assert.That(pilot.IsWallCut("Wall_0_North"), Is.True, "the gate wall faces the camera");
                Assert.That(pilot.IsWallCut("Wall_0_South"), Is.False, "the far wall");
            }
        }

        [Test]
        public void ThePilotKeepOpensForACharacterBesideItsRoundTower()
        {
            using (var pilot = new PilotKeep())
            {
                // East of the tower, whose outline ends at X 10.6, with the camera behind the
                // character.
                var behind = new Vector3(9.2f, 9.2f, 0f);
                var away = new Vector3(14.1f, 0f, 5f);
                pilot.Decide(away, away + behind);
                Assert.That(pilot.Decision.IsOpen(0), Is.False, "3.5 m from the tower");

                var near = new Vector3(13.1f, 0f, 5f);
                pilot.Decide(near, near + behind);
                Assert.That(pilot.Decision.StoreyOf(0), Is.EqualTo(0), "2.5 m from the tower");
                pilot.AssertStoreysHiddenAbove(0);
                Assert.That(pilot.IsWallCut("Wall_0_Tower000"), Is.True, "the tower's side that faces the camera");
                Assert.That(pilot.IsWallCut("Wall_0_Tower315"), Is.True, "the tower's other side that faces the camera");
                Assert.That(pilot.IsWallCut("Wall_0_West"), Is.False, "the keep's far wall");
            }
        }

        // The hall's straight stair rises east in eleven steps of 0.327 m from X -0.1 to the upper
        // floor at 3.6 m, along the keep's south wall, with the upper floor's railing along the
        // stair well's north edge. From the seventh step, at 2.29 m, the feet are within
        // StoreySeeOverHeight of that floor, and from the three sides that look into the well the
        // upper storey shows there. From the gate side the camera looks across the upper floor and
        // its railing at the character, so the storey waits until the line clears the railing,
        // between the ninth step, at 2.95 m, and the tenth, at 3.27 m.
        [Test]
        public void OnThePilotKeepsHallStairTheUpperStoreyShowsEarlyOnlyWhereItDoesNotCoverTheCharacter()
        {
            var hall = new Vector3(-1f, 0f, -3.75f);
            Climb(PilotKeep.Gate, hall, HallStep, (6, 0), (7, 0), (9, 0), (10, 1), (11, 1));
            Climb(PilotKeep.StairEnd, hall, HallStep, (6, 0), (7, 1), (11, 1));
            Climb(PilotKeep.FarSide, hall, HallStep, (6, 0), (7, 1), (11, 1));
            Climb(PilotKeep.StairFoot, hall, HallStep, (6, 0), (7, 1), (11, 1));
        }

        // The tower's curved stair rises counterclockwise around its east side in eleven steps
        // from the upper floor at 3.6 m to the top room at 7.2 m. From the seventh step, at
        // 5.89 m, the top room shows, except from the stair's foot side, where the top room's
        // floor lies on the camera's line until the tenth step.
        [Test]
        public void OnThePilotKeepsTowerStairTheTopRoomShowsEarlyOnlyWhereItDoesNotCoverTheCharacter()
        {
            var upper = new Vector3(7f, PilotKeep.UpperFloor, 3f);
            Climb(PilotKeep.Gate, upper, TowerStep, (6, 1), (7, 2), (10, 2));
            Climb(PilotKeep.StairEnd, upper, TowerStep, (6, 1), (7, 2), (10, 2));
            Climb(PilotKeep.FarSide, upper, TowerStep, (6, 1), (7, 2), (10, 2));
            Climb(PilotKeep.StairFoot, upper, TowerStep, (6, 1), (7, 1), (10, 2));
        }

        // A step of the hall stair, with the feet on its tread.
        private static Vector3 HallStep(int step)
        {
            return new Vector3(-0.35f + (0.5f * step), PilotKeep.UpperFloor * step / 11f, -3.75f);
        }

        // A step of the tower stair on its walking line, 2.2 m from the tower's center: the sixth
        // at 10 degrees, the seventh at 20, and the tenth at 60.
        private static Vector3 TowerStep(int step)
        {
            var degrees = step <= 7 ? 10f + ((step - 6) * 10f) : 20f + ((step - 7) * 40f / 3f);
            var angle = degrees * Mathf.Deg2Rad;
            return new Vector3(
                7f + (2.2f * Mathf.Cos(angle)),
                PilotKeep.UpperFloor + (PilotKeep.UpperFloor * step / 11f),
                5f + (2.2f * Mathf.Sin(angle)));
        }

        // Climbs from the start through the steps with the camera 12 m from the focus at a pitch
        // of 40 degrees on one side, and checks the highest storey that shows on each step.
        private static void Climb(Vector3 side, Vector3 start, System.Func<int, Vector3> stepAt, params (int Step, int Shown)[] steps)
        {
            using (var pilot = new PilotKeep())
            {
                var shownAtStart = StoreyOfStart(start);
                pilot.DecideFrom(start, side);
                Assert.That(pilot.Decision.StoreyOf(0), Is.EqualTo(shownAtStart), "at the start, the camera " + side);
                foreach (var (step, shown) in steps)
                {
                    pilot.DecideFrom(stepAt(step), side);
                    Assert.That(pilot.Decision.StoreyOf(0), Is.EqualTo(shown), "on step " + step + ", the camera " + side);
                    pilot.AssertStoreysHiddenAbove(shown);
                }
            }
        }

        private static int StoreyOfStart(Vector3 start)
        {
            return start.y >= PilotKeep.UpperFloor ? 1 : 0;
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

        // The imported pilot keep at the origin, unturned, with a decision of its own: its gate in
        // the north wall, whose outer face lies at Z 5, a round tower at the northeast with its
        // center at X 7 and Z 5 and a radius of 3.6 m, an upper floor at 3.6 m, and the tower's
        // top room at 7.2 m. BuildingModelImportTests holds the model itself.
        private sealed class PilotKeep : System.IDisposable
        {
            public const float UpperFloor = 3.6f;

            // The camera's sides, the directions from the character to the camera seen from
            // above: the gate's side, north; the hall stair's upper end, east; the far side,
            // south; and the hall stair's foot, west. In Development World 2, where the keep is
            // turned half around, these are the camera yaws 0, 90, 180, and 270.
            public static readonly Vector3 Gate = Vector3.forward;
            public static readonly Vector3 StairEnd = Vector3.right;
            public static readonly Vector3 FarSide = Vector3.back;
            public static readonly Vector3 StairFoot = Vector3.left;

            private const float CameraDistance = 12f;
            private const float CameraPitch = 40f;

            private readonly GameObject instance;
            private readonly BuildingCutaway cutaway;

            public PilotKeep()
            {
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(
                    ArtAssetManifests.LoadAsset("art/Buildings/PilotKeep").UnityTargetPath);
                instance = Object.Instantiate(model);
                cutaway = instance.GetComponent<BuildingCutaway>();
                Decision = new BuildingCutawayDecision(new[] { cutaway });
            }

            public BuildingCutawayDecision Decision { get; }

            public void Decide(Vector3 character, Vector3 camera)
            {
                Decision.Decide(character, CutawayTestBuilding.Focus(character), camera);
            }

            // Decides a frame with the camera 12 m from the focus at a pitch of 40 degrees on
            // the side.
            public void DecideFrom(Vector3 character, Vector3 side)
            {
                var focus = CutawayTestBuilding.Focus(character);
                var pitch = CameraPitch * Mathf.Deg2Rad;
                var camera = focus
                    + (side * (CameraDistance * Mathf.Cos(pitch)))
                    + (Vector3.up * (CameraDistance * Mathf.Sin(pitch)));
                Decision.Decide(character, focus, camera);
            }

            // Whether the decision cuts the wall whose cut root's parent has the name.
            public bool IsWallCut(string wall)
            {
                foreach (var storey in cutaway.Storeys)
                {
                    foreach (var candidate in storey.Walls)
                    {
                        if (candidate.CutRoot.parent.name == wall)
                        {
                            return Decision.IsHidden(Decision.IndexOf(candidate.CutRoot));
                        }
                    }
                }

                throw new System.ArgumentException("No wall " + wall, nameof(wall));
            }

            // The storeys above the shown one are hidden and the others not.
            public void AssertStoreysHiddenAbove(int shown)
            {
                var storeys = cutaway.Storeys;
                for (var index = 0; index < storeys.Length; index++)
                {
                    Assert.That(
                        Decision.IsHidden(Decision.IndexOf(storeys[index].Root)),
                        Is.EqualTo(index > shown),
                        storeys[index].Root.name);
                }
            }

            public void Dispose()
            {
                Object.DestroyImmediate(instance);
            }
        }
    }
}
