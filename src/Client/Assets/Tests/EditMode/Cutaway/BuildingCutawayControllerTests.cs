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
    // The building cutaway controller on the test building: hidden parts and a storey that shows
    // early lose their colliders at once; hidden parts fade away on runtime copies of their
    // materials on the cutaway fade shader, and then draw only their shadows, still on those
    // copies, with their lights off; everything comes back on its original materials when the
    // character leaves, at once when the controller stops.
    public sealed class BuildingCutawayControllerTests
    {
        public const string FadeShaderPath = "Assets/Art/Shaders/BuildingCutawayFade.shader";

        private const float Fade = BuildingCutawayRules.FadeSeconds;

        private static readonly Vector3 GroundEast = new Vector3(2f, 0f, 0f);
        private static readonly Vector3 UpperEast = new Vector3(2f, CutawayTestBuilding.UpperFloor, 0f);

        // On the stair a metre below the upper floor, where the upper storey shows early: the
        // camera's focus is above the floor slab, so the floor does not cover the character.
        private static readonly Vector3 OnTheStair = new Vector3(2f, CutawayTestBuilding.UpperFloor - 1f, 0f);

        private static readonly Vector3 Outside = new Vector3(0f, 0f, -10f);
        private static readonly Vector3 Overhead = new Vector3(2f, 12f, 0f);
        private static readonly Vector3 South = new Vector3(2f, 8f, -12f);

        private CutawayTestBuilding building;
        private GameObject host;
        private BuildingCutawayController controller;
        private Shader fadeShader;

        [SetUp]
        public void SetUp()
        {
            building = new CutawayTestBuilding();
            fadeShader = AssetDatabase.LoadAssetAtPath<Shader>(FadeShaderPath);
            host = new GameObject("BuildingCutaway");
            controller = host.AddComponent<BuildingCutawayController>();
            Initialize(fadeShader);
        }

        [TearDown]
        public void TearDown()
        {
            Send("OnDestroy");
            Object.DestroyImmediate(host);
            building.Dispose();
        }

        [Test]
        public void TheFadeShaderIsSupportedAndHasTheFadeProperty()
        {
            Assert.That(fadeShader, Is.Not.Null);
            Assert.That(fadeShader.isSupported, Is.True);
            Assert.That(fadeShader.FindPropertyIndex(BuildingCutawayController.FadeProperty), Is.GreaterThanOrEqualTo(0));
            Assert.That(controller.CanFade, Is.True);
        }

        [Test]
        public void AHiddenPartsCollidersGoOffAtOnceAndComeBackAtOnce()
        {
            Present(GroundEast, South, 0f);

            Assert.That(Enabled("UpperFloor"), Is.False);
            Assert.That(Enabled("UpperNorthBase"), Is.False);
            Assert.That(Enabled("UpperNorthWall"), Is.False, "a wall of a hidden storey");
            Assert.That(Enabled("RoofSlab"), Is.False);
            Assert.That(Enabled("GroundSouthWall"), Is.False);
            Assert.That(Enabled("GroundSouthBase"), Is.True, "the base of a cut wall stays");
            Assert.That(Enabled("GroundNorthWall"), Is.True);
            Assert.That(Enabled("GroundFloor"), Is.True);
            Assert.That(controller.IsPartHidden(Part(building.CutRoot("UpperNorth"))), Is.True);
            Assert.That(controller.PartVisibility(Part(building.Roof)), Is.EqualTo(1f), "no time passed");

            Present(GroundEast, Overhead, 0f);
            Assert.That(Enabled("GroundSouthWall"), Is.True);
            Assert.That(Enabled("RoofSlab"), Is.False);

            Present(Outside, Overhead, 0f);
            foreach (var name in new[] { "UpperFloor", "UpperNorthBase", "UpperNorthWall", "RoofSlab", "GroundSouthWall" })
            {
                Assert.That(Enabled(name), Is.True, name);
            }
        }

        // A part that hides at once, without a frame of fading, gets its copies then; shown
        // again, it is back on its originals.
        [Test]
        public void AHiddenPartThatCanFadeDrawsOnlyItsShadowOnItsCopiesUntilItIsShown()
        {
            Present(GroundEast, Overhead, Fade);

            var roof = Cube("RoofSlab");
            var copy = roof.sharedMaterial;
            Assert.That(copy, Is.Not.SameAs(building.Material));
            Assert.That(copy.shader, Is.SameAs(fadeShader));
            Assert.That(copy.GetFloat(BuildingCutawayController.FadeProperty), Is.Zero);
            Assert.That(copy.GetColor("_BaseColor"), Is.EqualTo(building.Material.GetColor("_BaseColor")));
            Assert.That(roof.shadowCastingMode, Is.EqualTo(ShadowCastingMode.ShadowsOnly));
            Assert.That(roof.forceRenderingOff, Is.False);

            controller.ShowEverything();
            AssertVisibleLook("RoofSlab");

            Present(GroundEast, Overhead, Fade);
            Assert.That(roof.sharedMaterial, Is.SameAs(copy), "the copy is made once");
            Present(Outside, Overhead, Fade);
            AssertVisibleLook("RoofSlab");
            Assert.That(copy == null, Is.False, "the copy stays for the next time");
        }

        [Test]
        public void AHiddenPartDrawsOnlyItsShadow()
        {
            Present(GroundEast, South, Fade);

            AssertHiddenLook("RoofSlab");
            AssertHiddenLook("UpperFloor");
            AssertHiddenLook("UpperNorthWall");
            AssertHiddenLook("GroundSouthWall");
            AssertVisibleLook("GroundFloor");
            AssertVisibleLook("GroundSouthBase");
            AssertVisibleLook("GroundNorthWall");
            Assert.That(controller.PartVisibility(Part(building.Roof)), Is.EqualTo(0f));
        }

        [Test]
        public void AFadingPartDrawsWithARuntimeCopyOnTheFadeShader()
        {
            Present(GroundEast, South, Fade * 0.5f);

            var roof = Cube("RoofSlab");
            Assert.That(roof.sharedMaterial, Is.Not.SameAs(building.Material));
            Assert.That(roof.sharedMaterial.shader, Is.SameAs(fadeShader));
            Assert.That(roof.sharedMaterial.GetFloat(BuildingCutawayController.FadeProperty), Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(roof.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On));
            Assert.That(controller.PartVisibility(Part(building.Roof)), Is.EqualTo(0.5f).Within(0.001f));

            // One copy per source material and part.
            Assert.That(Cube("UpperFloor").sharedMaterial, Is.SameAs(Cube("UpperNorthBase").sharedMaterial));
            Assert.That(Cube("UpperFloor").sharedMaterial, Is.Not.SameAs(roof.sharedMaterial));
            AssertVisibleLook("GroundFloor");

            Present(GroundEast, South, Fade * 0.5f);
            AssertHiddenLook("RoofSlab");
        }

        [Test]
        public void LeavingTheBuildingFadesEveryPartBack()
        {
            Present(GroundEast, South, Fade);
            Present(Outside, South, Fade * 0.5f);

            Assert.That(Enabled("RoofSlab"), Is.True);
            Assert.That(Cube("RoofSlab").sharedMaterial.shader, Is.SameAs(fadeShader));
            Assert.That(controller.State.HidesAnything, Is.False);

            Present(Outside, South, Fade * 0.5f);
            foreach (var name in new[] { "RoofSlab", "UpperFloor", "UpperNorthWall", "GroundSouthWall", "GroundFloor" })
            {
                AssertVisibleLook(name);
            }
        }

        [Test]
        public void ShowingEverythingRestoresEveryPartAtOnce()
        {
            Present(GroundEast, South, Fade * 0.5f);
            controller.ShowEverything();

            AssertEverythingShown();
        }

        [Test]
        public void DisablingOrDestroyingTheControllerRestoresEverythingAndDestroysTheCopies()
        {
            Present(GroundEast, South, Fade * 0.5f);
            Send("OnDisable");
            AssertEverythingShown();

            Present(GroundEast, South, Fade * 0.5f);
            var copy = Cube("RoofSlab").sharedMaterial;
            Assert.That(copy.shader, Is.SameAs(fadeShader));
            Send("OnDestroy");
            AssertEverythingShown();
            Assert.That(copy == null, Is.True, "the runtime copy is destroyed");
            Assert.That(building.Material == null, Is.False);
        }

        [Test]
        public void AHiddenRendererThatCastsNoShadowIsNotDrawnAtAll()
        {
            Cube("RoofSlab").shadowCastingMode = ShadowCastingMode.Off;
            Initialize(fadeShader);

            Present(GroundEast, Overhead, Fade);
            Assert.That(Cube("RoofSlab").forceRenderingOff, Is.True);
            Assert.That(Cube("RoofSlab").shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));

            Present(Outside, Overhead, Fade);
            Assert.That(Cube("RoofSlab").forceRenderingOff, Is.False);
            Assert.That(Cube("RoofSlab").sharedMaterial, Is.SameAs(building.Material));
        }

        [Test]
        public void APartOnAnotherShaderKeepsItsMaterialWhileItFades()
        {
            var unlit = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            try
            {
                Cube("RoofSlab").sharedMaterial = unlit;
                Initialize(fadeShader);

                Present(GroundEast, Overhead, Fade * 0.5f);
                Assert.That(Cube("RoofSlab").sharedMaterial, Is.SameAs(unlit));
                Assert.That(Cube("RoofSlab").shadowCastingMode, Is.EqualTo(ShadowCastingMode.On));
                Assert.That(Cube("UpperFloor").sharedMaterial.shader, Is.SameAs(fadeShader));

                Present(GroundEast, Overhead, Fade * 0.5f);
                Assert.That(Cube("RoofSlab").sharedMaterial, Is.SameAs(unlit), "hidden on its original");
                Assert.That(Cube("RoofSlab").shadowCastingMode, Is.EqualTo(ShadowCastingMode.ShadowsOnly));
            }
            finally
            {
                Send("OnDestroy");
                Object.DestroyImmediate(unlit);
            }
        }

        [Test]
        public void AGlowingPartFadesOnACopyThatGlowsTheSame()
        {
            var emission = new Color(1f, 0.5f, 0.2f);
            var glow = new Material(Shader.Find(BuildingCutawayController.FadingShaderName));
            glow.EnableKeyword("_EMISSION");
            glow.SetColor("_EmissionColor", emission);
            try
            {
                Cube("RoofSlab").sharedMaterial = glow;
                Initialize(fadeShader);

                Present(GroundEast, Overhead, Fade * 0.5f);
                var copy = Cube("RoofSlab").sharedMaterial;
                Assert.That(copy, Is.Not.SameAs(glow));
                Assert.That(copy.shader, Is.SameAs(fadeShader));
                Assert.That(copy.IsKeywordEnabled("_EMISSION"), Is.True);
                Assert.That(copy.GetColor("_EmissionColor"), Is.EqualTo(emission));
                Assert.That(copy.GetFloat(BuildingCutawayController.FadeProperty), Is.EqualTo(0.5f).Within(0.001f));
            }
            finally
            {
                Send("OnDestroy");
                Object.DestroyImmediate(glow);
            }
        }

        [Test]
        public void APaintedPartFadesOnACopyWithTheSameMapAndTiling()
        {
            var tile = new Texture2D(4, 4) { wrapMode = TextureWrapMode.Repeat };
            var painted = new Material(Shader.Find(BuildingCutawayController.FadingShaderName));
            painted.SetTexture("_BaseMap", tile);
            painted.SetTextureScale("_BaseMap", new Vector2(2f, 3f));
            painted.SetTextureOffset("_BaseMap", new Vector2(0.25f, 0.5f));
            try
            {
                Cube("RoofSlab").sharedMaterial = painted;
                Initialize(fadeShader);

                Present(GroundEast, Overhead, Fade * 0.5f);
                var copy = Cube("RoofSlab").sharedMaterial;
                Assert.That(copy, Is.Not.SameAs(painted));
                Assert.That(copy.shader, Is.SameAs(fadeShader));
                Assert.That(copy.GetTexture("_BaseMap"), Is.SameAs(tile));
                Assert.That(copy.GetTextureScale("_BaseMap"), Is.EqualTo(new Vector2(2f, 3f)));
                Assert.That(copy.GetTextureOffset("_BaseMap"), Is.EqualTo(new Vector2(0.25f, 0.5f)));
                Assert.That(copy.GetFloat(BuildingCutawayController.FadeProperty), Is.EqualTo(0.5f).Within(0.001f));
            }
            finally
            {
                Send("OnDestroy");
                Object.DestroyImmediate(painted);
                Object.DestroyImmediate(tile);
            }
        }

        [Test]
        public void WithoutTheFadeShaderPartsSwitchAtOnce()
        {
            Initialize(null);
            Assert.That(controller.CanFade, Is.False);

            Present(GroundEast, Overhead, 0f);
            AssertHiddenLook("RoofSlab");
            Present(Outside, Overhead, 0f);
            AssertVisibleLook("RoofSlab");
        }

        [Test]
        public void TheStateNamesTheOpenBuildingAndTheBoxesOfTheHiddenParts()
        {
            var revision = controller.State.Revision;
            Present(GroundEast, South, 0f);

            var state = controller.State;
            Assert.That(state.Revision, Is.Not.EqualTo(revision));
            Assert.That(state.HidesAnything, Is.True);
            Assert.That(state.OpenBuildingCount, Is.EqualTo(1));
            Assert.That(state.OpenBuilding(0), Is.SameAs(building.Building));
            Assert.That(state.OpenStorey(0), Is.EqualTo(0));

            // The upper floor and four wall bases, four upper walls, the roof, and the south wall.
            Assert.That(state.HiddenBoxCount, Is.EqualTo(11));
            Assert.That(state.Conceals(new Vector3(0f, CutawayTestBuilding.UpperFloor, 0f)), Is.True);
            Assert.That(state.Conceals(new Vector3(0f, 0f, 0f)), Is.False);

            revision = state.Revision;
            Present(GroundEast, South, 0f);
            Assert.That(state.Revision, Is.EqualTo(revision), "nothing changed");

            Present(Outside, South, 0f);
            Assert.That(state.HidesAnything, Is.False);
            Assert.That(state.OpenBuildingCount, Is.Zero);
            Assert.That(state.HiddenBoxCount, Is.Zero);
            Assert.That(state.Conceals(new Vector3(0f, CutawayTestBuilding.UpperFloor, 0f)), Is.False);
        }

        // The character stands on the upper floor of the test building, and another building,
        // 3 m higher up, stands in the camera's way: both open, each above the storey the
        // character is level with, and both conceal what stands on their hidden storeys.
        [Test]
        public void TheStateHoldsEveryOpenBuildingWithItsStorey()
        {
            using (var other = new CutawayTestBuilding(new Vector3(0f, 3f, -14f), Quaternion.identity))
            {
                controller.Initialize(new WorldCutaway(), null, new[] { building.Building, other.Building }, null, fadeShader);
                var upperEast = new Vector3(2f, CutawayTestBuilding.UpperFloor, 0f);
                controller.Present(upperEast, CutawayTestBuilding.Focus(upperEast), new Vector3(2f, 10f, -24f), 0f);

                var state = controller.State;
                Assert.That(state.OpenBuildingCount, Is.EqualTo(2));
                Assert.That(state.OpenBuilding(0), Is.SameAs(building.Building));
                Assert.That(state.OpenStorey(0), Is.EqualTo(1));
                Assert.That(state.OpenBuilding(1), Is.SameAs(other.Building));
                Assert.That(state.OpenStorey(1), Is.EqualTo(0));
                Assert.That(Enabled("RoofSlab"), Is.False);
                Assert.That(other.ColliderOf("UpperFloor").enabled, Is.False);

                Assert.That(state.Conceals(building.World(new Vector3(0f, CutawayTestBuilding.RoofUnderside, 0f))), Is.True, "on the roof");
                Assert.That(state.Conceals(building.World(new Vector3(0f, CutawayTestBuilding.UpperFloor, 0f))), Is.False, "on the open storey");
                Assert.That(state.Conceals(other.World(new Vector3(0f, CutawayTestBuilding.UpperFloor, 0f))), Is.True, "on the other's upper floor");
                Assert.That(state.Conceals(other.World(Vector3.zero)), Is.False, "on the other's ground floor");

                controller.Present(upperEast, CutawayTestBuilding.Focus(upperEast), new Vector3(2f, 15f, 0f), 0f);
                Assert.That(state.OpenBuildingCount, Is.EqualTo(1), "the other out of the way");
                Assert.That(state.OpenBuilding(0), Is.SameAs(building.Building));
                Assert.That(other.ColliderOf("UpperFloor").enabled, Is.True);
                Assert.That(state.Conceals(other.World(new Vector3(0f, CutawayTestBuilding.UpperFloor, 0f))), Is.False);

                controller.ShowEverything();
            }
        }

        // On the stair a storey that shows early is drawn and lit as usual, but the camera and the
        // pointer pass it and its walls until the character stands on it, and it conceals
        // nothing: its boxes are not hidden boxes.
        [Test]
        public void AStoreyThatShowsEarlyIsDrawnWithItsCollidersOffUntilTheCharacterStandsOnIt()
        {
            var lamp = new GameObject("Lamp").AddComponent<Light>();
            lamp.transform.SetParent(building.Upper, false);
            Initialize(fadeShader);

            Present(GroundEast, South, Fade);
            Present(OnTheStair, South, Fade);
            var state = controller.State;
            Assert.That(state.OpenStorey(0), Is.EqualTo(1), "the upper storey shows early");
            foreach (var name in new[] { "UpperFloor", "UpperNorthBase", "UpperNorthWall", "UpperSouthBase" })
            {
                AssertDrawnLook(name);
                Assert.That(Enabled(name), Is.False, name);
            }

            Assert.That(lamp.enabled, Is.True);
            Assert.That(controller.IsPartHidden(Part(building.Upper)), Is.False);
            Assert.That(controller.IsPartPassable(Part(building.Upper)), Is.True);
            Assert.That(controller.IsPartPassable(Part(building.CutRoot("UpperNorth"))), Is.True, "a standing wall with its storey");
            AssertHiddenLook("UpperSouthWall");
            Assert.That(Enabled("UpperSouthWall"), Is.False);
            Assert.That(Enabled("GroundFloor"), Is.True);

            // The roof, the ground storey's south wall, and the upper storey's south wall.
            Assert.That(state.HiddenBoxCount, Is.EqualTo(3));
            var inTheUpperFloor = new Vector3(0f, CutawayTestBuilding.UpperFloor - 0.1f, 0f);
            for (var index = 0; index < state.HiddenBoxCount; index++)
            {
                Assert.That(state.HiddenBox(index).Contains(inTheUpperFloor, 0f), Is.False, "the upper floor is no hidden box");
            }

            Assert.That(state.Conceals(new Vector3(0f, CutawayTestBuilding.UpperFloor, 0f)), Is.False);

            Present(UpperEast, South, Fade);
            foreach (var name in new[] { "UpperFloor", "UpperNorthBase", "UpperNorthWall", "UpperSouthBase", "GroundSouthWall" })
            {
                AssertVisibleLook(name);
            }

            Assert.That(controller.IsPartPassable(Part(building.Upper)), Is.False);
            Assert.That(Enabled("UpperSouthWall"), Is.False, "still cut");
            Assert.That(Enabled("RoofSlab"), Is.False, "still hidden");
        }

        [Test]
        public void ShowingEverythingFromAStoreyThatShowsEarlyTurnsItsCollidersOn()
        {
            Present(GroundEast, South, Fade);
            Present(OnTheStair, South, Fade * 0.5f);
            Assert.That(Enabled("UpperFloor"), Is.False);

            controller.ShowEverything();
            AssertEverythingShown();
            Assert.That(Enabled("UpperSouthBase"), Is.True);
        }

        // A torch on a cut wall must not keep lighting the room: a hidden part's lights that were
        // on go off once it is hidden and come back with it, and a light that was off stays off.
        [Test]
        public void AHiddenPartsLightsGoOffAndComeBackWithIt()
        {
            var torch = new GameObject("Torch").AddComponent<Light>();
            torch.transform.SetParent(building.CutRoot("GroundSouth"), false);
            var lamp = new GameObject("Lamp").AddComponent<Light>();
            lamp.transform.SetParent(building.Upper, false);
            var unlit = new GameObject("Unlit").AddComponent<Light>();
            unlit.transform.SetParent(building.Roof, false);
            unlit.enabled = false;
            var groundLight = new GameObject("GroundLight").AddComponent<Light>();
            groundLight.transform.SetParent(building.Ground, false);
            Initialize(fadeShader);

            Present(GroundEast, South, 0f);
            Assert.That(torch.enabled, Is.True, "still fading");
            Present(GroundEast, South, Fade);
            Assert.That(torch.enabled, Is.False);
            Assert.That(lamp.enabled, Is.False, "on a hidden storey");
            Assert.That(unlit.enabled, Is.False);
            Assert.That(groundLight.enabled, Is.True, "on the open storey");

            Present(GroundEast, Overhead, Fade * 0.5f);
            Assert.That(torch.enabled, Is.True, "the wall fades back");
            Assert.That(lamp.enabled, Is.False);

            controller.ShowEverything();
            Assert.That(lamp.enabled, Is.True);
            Assert.That(unlit.enabled, Is.False, "a light that was off stays off");
            Assert.That(groundLight.enabled, Is.True);
        }

        [Test]
        public void ABuildingThatDoesNotValidateIsLeftOut()
        {
            building.Building.Configure(new[] { building.Building.Storeys[0] });
            LogAssert.Expect(LogType.Warning, new Regex("TestBuilding does not open: A building needs a storey and something above it"));
            Initialize(fadeShader);

            Assert.That(controller.PartCount, Is.Zero);
            Present(GroundEast, Overhead, Fade);
            Assert.That(controller.State.HidesAnything, Is.False);
        }

        [Test]
        public void PresentingFramesAllocatesNothing()
        {
            void Frames()
            {
                for (var frame = 0; frame < 12; frame++)
                {
                    Present(GroundEast, frame % 6 < 3 ? South : Overhead, Fade * 0.4f);
                }

                Present(Outside, Overhead, Fade);
            }

            Assert.That(ManagedAllocations.Of(Frames), Is.Zero);
        }

        private void Initialize(Shader shader)
        {
            controller.Initialize(new WorldCutaway(), null, new[] { building.Building }, null, shader);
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

        private int Part(Transform root)
        {
            return controller.Decision.IndexOf(root);
        }

        private Renderer Cube(string name)
        {
            return building.Cube(name);
        }

        private bool Enabled(string name)
        {
            return building.ColliderOf(name).enabled;
        }

        // A hidden part draws only its shadow: on its fade copies with the fade at 0 when it can
        // fade, otherwise on its originals.
        private void AssertHiddenLook(string name)
        {
            var renderer = Cube(name);
            if (controller.CanFade)
            {
                Assert.That(renderer.sharedMaterial, Is.Not.SameAs(building.Material), name);
                Assert.That(renderer.sharedMaterial.shader, Is.SameAs(fadeShader), name);
                Assert.That(renderer.sharedMaterial.GetFloat(BuildingCutawayController.FadeProperty), Is.Zero, name);
            }
            else
            {
                Assert.That(renderer.sharedMaterial, Is.SameAs(building.Material), name);
            }

            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.ShadowsOnly), name);
            Assert.That(renderer.forceRenderingOff, Is.False, name);
        }

        private void AssertVisibleLook(string name)
        {
            AssertDrawnLook(name);
            Assert.That(Enabled(name), Is.True, name);
        }

        // Drawn on its original materials with its original shadows, whatever its colliders.
        private void AssertDrawnLook(string name)
        {
            var renderer = Cube(name);
            Assert.That(renderer.sharedMaterial, Is.SameAs(building.Material), name);
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On), name);
            Assert.That(renderer.forceRenderingOff, Is.False, name);
        }

        private void AssertEverythingShown()
        {
            foreach (var name in new[] { "RoofSlab", "UpperFloor", "UpperNorthBase", "UpperNorthWall", "GroundSouthWall", "GroundFloor" })
            {
                AssertVisibleLook(name);
            }

            for (var part = 0; part < controller.PartCount; part++)
            {
                Assert.That(controller.IsPartHidden(part), Is.False);
                Assert.That(controller.IsPartPassable(part), Is.False);
                Assert.That(controller.PartVisibility(part), Is.EqualTo(1f));
            }

            Assert.That(controller.State.HidesAnything, Is.False);
        }
    }
}
