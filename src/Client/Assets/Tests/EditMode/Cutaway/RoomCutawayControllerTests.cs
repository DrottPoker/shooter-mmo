using System.Reflection;
using System.Text.RegularExpressions;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace Mmorpg.Client.Tests.EditMode
{
    // The building cutaway controller on the test room: a cut piece goes through the same part
    // code as a building's wall. Its colliders go off at once, its boxes reach the WorldCutaway so
    // a click passes it, it fades to its shadow with its lights off, and it comes back. The
    // buildings' parts come first and the rooms' after them, and neither moves the other's.
    public sealed class RoomCutawayControllerTests
    {
        private const float Fade = BuildingCutawayRules.FadeSeconds;
        private const float Hold = BuildingCutawayRules.RoomCutHoldSeconds;

        private static readonly Vector3 Middle = new Vector3(2f, 0f, 0f);
        private static readonly Vector3 Overhead = new Vector3(2f, 12f, 0f);
        private static readonly Vector3 EastCamera = new Vector3(20f, 8f, 0f);

        private CutawayTestRoom room;
        private GameObject host;
        private BuildingCutawayController controller;
        private Shader fadeShader;

        [SetUp]
        public void SetUp()
        {
            room = new CutawayTestRoom();
            fadeShader = AssetDatabase.LoadAssetAtPath<Shader>(BuildingCutawayControllerTests.FadeShaderPath);
            host = new GameObject("BuildingCutaway");
            controller = host.AddComponent<BuildingCutawayController>();
            controller.Initialize(new WorldCutaway(), null, null, new[] { room.Room }, fadeShader);
        }

        [TearDown]
        public void TearDown()
        {
            Send("OnDestroy");
            Object.DestroyImmediate(host);
            room.Dispose();
        }

        // The east wall faces the camera, and the post that joins it hides with it.
        [Test]
        public void ACutPieceLosesItsCollidersAtOnceAndAClickPassesIt()
        {
            Assert.That(controller.PartCount, Is.EqualTo(CutawayTestRoom.PieceNames.Length));
            Present(Middle, EastCamera, 0f);

            Assert.That(Enabled("EastCut"), Is.False);
            Assert.That(Enabled("NorthEastPostCut"), Is.False);
            Assert.That(Enabled("EastBase"), Is.True, "the base of a cut piece stays");
            Assert.That(Enabled("PillarCut"), Is.True);
            Assert.That(controller.IsPartHidden(Part(CutawayTestRoom.East)), Is.True);
            Assert.That(controller.IsPartPassable(Part(CutawayTestRoom.East)), Is.True);
            Assert.That(controller.IsPartHidden(Part(CutawayTestRoom.Pillar)), Is.False);
            Assert.That(controller.PartVisibility(Part(CutawayTestRoom.East)), Is.EqualTo(1f), "no time passed");

            var state = controller.State;
            Assert.That(state.HidesAnything, Is.True);
            Assert.That(state.HiddenBoxCount, Is.EqualTo(2));
            Assert.That(state.OpenBuildingCount, Is.Zero);
            Assert.That(state.Conceals(new Vector3(4.9f, 0f, 0f)), Is.False, "a room conceals nothing");

            // A click from straight above the east wall meets the top of its cut part at 3 m and
            // goes on below it, at 1 m.
            var origin = new Vector3(4.9f, 10f, 0f);
            Assert.That(state.TryPassHiddenPart(origin, Vector3.down, 7f, out var resume), Is.True);
            Assert.That(resume, Is.EqualTo(9f + WorldCutaway.ResumeBeyondPart).Within(0.0001f));

            Present(Middle, Overhead, 0f);
            Assert.That(Enabled("EastCut"), Is.False, "a cut piece stays cut for a moment");
            Present(Middle, Overhead, Hold);
            Assert.That(Enabled("EastCut"), Is.True);
            Assert.That(Enabled("NorthEastPostCut"), Is.True);
            Assert.That(state.HidesAnything, Is.False);
            Assert.That(state.HiddenBoxCount, Is.Zero);
            Assert.That(state.TryPassHiddenPart(origin, Vector3.down, 7f, out _), Is.False);
        }

        [Test]
        public void ACutPieceFadesToItsShadowWithItsLightsOffAndComesBack()
        {
            var torch = new GameObject("Torch").AddComponent<Light>();
            torch.transform.SetParent(room.CutRoot(CutawayTestRoom.East), false);
            controller.Initialize(new WorldCutaway(), null, null, new[] { room.Room }, fadeShader);

            Present(Middle, EastCamera, Fade * 0.5f);
            var wall = room.Cube("EastCut");
            Assert.That(wall.sharedMaterial, Is.Not.SameAs(room.Material));
            Assert.That(wall.sharedMaterial.shader, Is.SameAs(fadeShader));
            Assert.That(wall.sharedMaterial.GetFloat(BuildingCutawayController.FadeProperty), Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(wall.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On));
            Assert.That(torch.enabled, Is.True, "still fading");

            Present(Middle, EastCamera, Fade * 0.5f);
            Assert.That(wall.sharedMaterial.shader, Is.SameAs(fadeShader));
            Assert.That(wall.sharedMaterial.GetFloat(BuildingCutawayController.FadeProperty), Is.Zero);
            Assert.That(wall.shadowCastingMode, Is.EqualTo(ShadowCastingMode.ShadowsOnly));
            Assert.That(wall.forceRenderingOff, Is.False);
            Assert.That(torch.enabled, Is.False);
            AssertVisibleLook("EastBase");
            AssertVisibleLook("PillarCut");

            Present(Middle, Overhead, Hold - (Fade * 0.25f));
            Assert.That(torch.enabled, Is.False, "still cut");
            Present(Middle, Overhead, Fade * 0.5f);
            Assert.That(torch.enabled, Is.True, "the wall fades back");
            Present(Middle, Overhead, Fade * 0.5f);
            AssertVisibleLook("EastCut");
            AssertVisibleLook("NorthEastPostCut");
            Assert.That(controller.PartVisibility(Part(CutawayTestRoom.East)), Is.EqualTo(1f));
        }

        [Test]
        public void ShowingEverythingRestoresTheRoomAtOnce()
        {
            Present(Middle, EastCamera, Fade * 0.5f);
            controller.ShowEverything();

            foreach (var name in new[] { "EastCut", "NorthEastPostCut", "PillarCut" })
            {
                AssertVisibleLook(name);
            }

            for (var part = 0; part < controller.PartCount; part++)
            {
                Assert.That(controller.IsPartHidden(part), Is.False);
                Assert.That(controller.IsPartPassable(part), Is.False);
                Assert.That(controller.PartVisibility(part), Is.EqualTo(1f));
            }

            Assert.That(controller.Rooms.IsOpen(0), Is.False);
            Assert.That(controller.State.HidesAnything, Is.False);
            Assert.That(controller.State.HiddenBoxCount, Is.Zero);
        }

        [Test]
        public void ARoomThatDoesNotValidateIsLeftOut()
        {
            room.Room.Configure(null, room.Pieces());
            LogAssert.Expect(LogType.Warning, new Regex("TestRoom does not open: A room needs a footprint of whole triangles"));
            controller.Initialize(new WorldCutaway(), null, null, new[] { room.Room, null }, fadeShader);

            Assert.That(controller.PartCount, Is.Zero);
            Assert.That(controller.Rooms.RoomCount, Is.Zero);
            Present(Middle, EastCamera, Fade);
            Assert.That(controller.State.HidesAnything, Is.False);
            AssertVisibleLook("EastCut");
        }

        // A building 40 m south of the room. Each room piece is the controller's part after the
        // building's parts, so the room's east wall, its piece 2, is never the building's part 2,
        // the cut root of its ground storey's south wall, and the other way round.
        [Test]
        public void BuildingsAndRoomsKeepTheirOwnParts()
        {
            using (var building = new CutawayTestBuilding(new Vector3(0f, 0f, -40f), Quaternion.identity))
            {
                controller.Initialize(new WorldCutaway(), null, new[] { building.Building }, new[] { room.Room }, fadeShader);
                var buildingParts = controller.Decision.PartCount;
                var groundSouth = controller.Decision.IndexOf(building.CutRoot("GroundSouth"));
                Assert.That(groundSouth, Is.EqualTo(CutawayTestRoom.East), "the same number in each source");
                Assert.That(controller.PartCount, Is.EqualTo(buildingParts + controller.Rooms.PartCount));
                for (var piece = 0; piece < CutawayTestRoom.PieceNames.Length; piece++)
                {
                    Assert.That(controller.PartRoot(buildingParts + piece), Is.SameAs(room.CutRoot(piece)));
                }

                Present(Middle, EastCamera, 0f);
                Assert.That(controller.IsPartHidden(buildingParts + CutawayTestRoom.East), Is.True);
                for (var part = 0; part < buildingParts; part++)
                {
                    Assert.That(controller.IsPartHidden(part), Is.False, "building part " + part);
                    Assert.That(controller.IsPartPassable(part), Is.False, "building part " + part);
                }

                Assert.That(building.ColliderOf("GroundSouthWall").enabled, Is.True);
                Assert.That(controller.State.OpenBuildingCount, Is.Zero);

                var inTheBuilding = building.World(new Vector3(2f, 0f, 0f));
                Present(inTheBuilding, building.World(new Vector3(2f, 8f, -12f)), 0f);
                Assert.That(controller.IsPartHidden(groundSouth), Is.True);
                Assert.That(building.ColliderOf("GroundSouthWall").enabled, Is.False);
                for (var piece = 0; piece < CutawayTestRoom.PieceNames.Length; piece++)
                {
                    Assert.That(controller.IsPartHidden(buildingParts + piece), Is.False, CutawayTestRoom.PieceNames[piece]);
                }

                Assert.That(Enabled("EastCut"), Is.True);
                Assert.That(controller.Rooms.IsOpen(0), Is.False);
                Assert.That(controller.State.OpenBuildingCount, Is.EqualTo(1));

                controller.ShowEverything();
            }
        }

        [Test]
        public void PresentingRoomFramesAllocatesNothing()
        {
            void Frames()
            {
                for (var frame = 0; frame < 12; frame++)
                {
                    Present(Middle, frame % 6 < 3 ? EastCamera : Overhead, Hold * 0.4f);
                }

                Present(new Vector3(0f, 0f, -10f), Overhead, Fade);
            }

            Assert.That(ManagedAllocations.Of(Frames), Is.Zero);
        }

        // Presents a frame with the camera orbiting the character's pivot.
        private void Present(Vector3 character, Vector3 camera, float deltaTime)
        {
            controller.Present(character, CutawayTestBuilding.Focus(character), camera, deltaTime);
        }

        // Runs one of the controller's Unity messages, which the Editor does not send outside
        // Play Mode.
        private void Send(string message)
        {
            typeof(BuildingCutawayController)
                .GetMethod(message, BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(controller, null);
        }

        // The controller's part of a room piece: after every building part.
        private int Part(int piece)
        {
            return controller.Decision.PartCount + controller.Rooms.IndexOf(room.CutRoot(piece));
        }

        private bool Enabled(string name)
        {
            return room.ColliderOf(name).enabled;
        }

        private void AssertVisibleLook(string name)
        {
            var renderer = room.Cube(name);
            Assert.That(renderer.sharedMaterial, Is.SameAs(room.Material), name);
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On), name);
            Assert.That(renderer.forceRenderingOff, Is.False, name);
            Assert.That(Enabled(name), Is.True, name);
        }
    }
}
