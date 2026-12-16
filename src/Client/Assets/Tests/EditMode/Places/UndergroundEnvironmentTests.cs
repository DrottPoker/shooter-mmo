using System.Collections.Generic;
using System.Reflection;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mmorpg.Client.Tests.EditMode
{
    // The light of an underground place: the underground values, the exact way back to the
    // surface's, the sun that stays the shadow-casting Sun Source, the camera's black clear, the
    // own light, and the linear fog that a player build keeps. The tests set the lighting of the
    // test runner's scene and put it back afterwards.
    public sealed class UndergroundEnvironmentTests
    {
        private const string LocalPlayerPrefabPath = "Assets/Prefabs/Player/LocalPlayer.prefab";

        private static readonly Color SurfaceAmbient = new Color(0.4f, 0.45f, 0.5f);
        private static readonly Color SurfaceFog = new Color(0.6f, 0.7f, 0.8f);
        private static readonly Quaternion SurfaceSunRotation = Quaternion.Euler(50f, -30f, 0f);
        private static readonly Color SurfaceSunColor = new Color(1f, 0.95f, 0.84f);

        private readonly List<Object> objects = new List<Object>();
        private SceneLighting testSceneLighting;
        private Light testSceneSun;
        private Light sun;
        private Quaternion surfaceSunRotation;

        [SetUp]
        public void SetUp()
        {
            testSceneLighting = SceneLighting.Capture();
            testSceneSun = RenderSettings.sun;

            sun = new GameObject("Directional Light").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = SurfaceSunRotation;
            surfaceSunRotation = sun.transform.rotation;
            sun.color = SurfaceSunColor;
            sun.intensity = 1.2f;
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = SurfaceAmbient;
            RenderSettings.ambientEquatorColor = new Color(0.3f, 0.3f, 0.3f);
            RenderSettings.ambientGroundColor = new Color(0.2f, 0.18f, 0.15f);
            RenderSettings.ambientIntensity = 1.1f;
            RenderSettings.reflectionIntensity = 0.8f;
            RenderSettings.fog = false;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = SurfaceFog;
            RenderSettings.fogStartDistance = 100f;
            RenderSettings.fogEndDistance = 400f;
            RenderSettings.fogDensity = 0.01f;
        }

        [TearDown]
        public void TearDown()
        {
            testSceneLighting.Restore();
            RenderSettings.sun = testSceneSun;
            foreach (var value in objects)
            {
                if (value != null)
                {
                    Object.DestroyImmediate(value);
                }
            }

            objects.Clear();
        }

        [Test]
        public void MineralLightAndFogGiveWayToTheNextRoom()
        {
            UndergroundEnvironment.Apply(UndergroundAtmosphere.Mineral);
            Assert.That(RenderSettings.fogStartDistance, Is.EqualTo(12f));
            Assert.That(RenderSettings.fogEndDistance, Is.EqualTo(42f));
            Assert.That(sun.color.g, Is.GreaterThan(sun.color.r));
            Assert.That(RenderSettings.ambientLight, Is.Not.EqualTo(UndergroundEnvironment.Ambient));
            UndergroundEnvironment.Apply();
            Assert.That(RenderSettings.ambientLight, Is.EqualTo(UndergroundEnvironment.Ambient));
            Assert.That(RenderSettings.fogEndDistance, Is.EqualTo(UndergroundEnvironment.FogEndDistance));
            Assert.That(sun.color, Is.EqualTo(UndergroundEnvironment.SunColor));
        }

        [Test]
        public void TheUndergroundValuesApplyAndTheSurfaceComesBackExactly()
        {
            var surface = SceneLighting.Capture();
            var probe = RenderSettings.ambientProbe;

            UndergroundEnvironment.Apply();
            Assert.That(RenderSettings.ambientMode, Is.EqualTo(AmbientMode.Flat));
            Assert.That(RenderSettings.ambientLight, Is.EqualTo(UndergroundEnvironment.Ambient));

            // The probe is the one Unity derives from the flat color, in linear space.
            var expectedProbe = new SphericalHarmonicsL2();
            expectedProbe.AddAmbientLight(UndergroundEnvironment.Ambient.linear);
            Assert.That(RenderSettings.ambientProbe, Is.EqualTo(expectedProbe));
            Assert.That(RenderSettings.reflectionIntensity, Is.Zero);
            Assert.That(RenderSettings.fog, Is.True);
            Assert.That(RenderSettings.fogMode, Is.EqualTo(FogMode.Linear));
            Assert.That(RenderSettings.fogColor, Is.EqualTo(Color.black));
            Assert.That(RenderSettings.fogStartDistance, Is.EqualTo(35f));
            Assert.That(RenderSettings.fogEndDistance, Is.EqualTo(70f));
            Assert.That(RenderSettings.sun, Is.SameAs(sun));
            Assert.That(sun.enabled, Is.True);
            Assert.That(sun.shadows, Is.EqualTo(LightShadows.Soft), "the bodies keep their shadows");
            Assert.That(Vector3.Angle(sun.transform.forward, Vector3.down), Is.LessThan(0.01f));
            Assert.That(sun.color, Is.EqualTo(UndergroundEnvironment.SunColor));
            Assert.That(sun.intensity, Is.EqualTo(UndergroundEnvironment.SunIntensity));

            surface.Restore();
            Assert.That(RenderSettings.ambientMode, Is.EqualTo(AmbientMode.Trilight));
            Assert.That(RenderSettings.ambientSkyColor, Is.EqualTo(SurfaceAmbient));
            Assert.That(RenderSettings.ambientEquatorColor, Is.EqualTo(new Color(0.3f, 0.3f, 0.3f)));
            Assert.That(RenderSettings.ambientGroundColor, Is.EqualTo(new Color(0.2f, 0.18f, 0.15f)));
            Assert.That(RenderSettings.ambientIntensity, Is.EqualTo(1.1f));
            Assert.That(RenderSettings.ambientProbe, Is.EqualTo(probe));
            Assert.That(RenderSettings.reflectionIntensity, Is.EqualTo(0.8f));
            Assert.That(RenderSettings.fog, Is.False);
            Assert.That(RenderSettings.fogMode, Is.EqualTo(FogMode.ExponentialSquared));
            Assert.That(RenderSettings.fogColor, Is.EqualTo(SurfaceFog));
            Assert.That(RenderSettings.fogStartDistance, Is.EqualTo(100f));
            Assert.That(RenderSettings.fogEndDistance, Is.EqualTo(400f));
            Assert.That(RenderSettings.fogDensity, Is.EqualTo(0.01f));
            Assert.That(RenderSettings.sun, Is.SameAs(sun));
            Assert.That(sun.transform.rotation, Is.EqualTo(surfaceSunRotation), "the rotation as the scene held it");
            Assert.That(sun.color, Is.EqualTo(SurfaceSunColor));
            Assert.That(sun.intensity, Is.EqualTo(1.2f));
        }

        // The environment follows the presenter's place: underground the camera clears black and
        // the own light goes with the character; on the surface everything is as it was.
        [Test]
        public void TheEnvironmentFollowsThePlaceOfThePresenter()
        {
            var manifest = DevelopmentWorldBuilder.LoadManifest(DevelopmentWorld2Builder.WorldId);
            var places = Create<WorldPlacesAuthoring>("Places");
            places.Configure(
                manifest.places,
                manifest.transitions,
                new[] { TransitionOpeningKind.StairsDown, TransitionOpeningKind.StairsUp },
                System.Array.Empty<Bounds>());
            var instance = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(LocalPlayerPrefabPath));
            objects.Add(instance);
            var player = instance.GetComponent<LocalPlayerController>();
            player.transform.position = new Vector3(-16.6f, 0f, 19.4f);
            var playerCamera = player.PlayerCamera.Camera;
            playerCamera.clearFlags = CameraClearFlags.Skybox;
            playerCamera.backgroundColor = Color.blue;
            var localPlayers = new LocalPlayerSource();
            localPlayers.Set(player);
            var presenter = Create<PlaceTransitionPresenter>("PlaceTransitionPresenter");
            presenter.Initialize(places, localPlayers, null, null);
            var environment = Create<WorldPlaceEnvironment>("WorldPlaceEnvironment");
            Send(environment, "Awake");
            environment.Initialize(presenter, localPlayers);
            Send(environment, "OnEnable");
            try
            {
                Send(presenter, "LateUpdate");
                Send(environment, "LateUpdate");
                Assert.That(environment.IsUnderground, Is.False);
                Assert.That(environment.OwnLight, Is.Not.Null);
                Assert.That(environment.OwnLight.enabled, Is.False);
                Assert.That(playerCamera.clearFlags, Is.EqualTo(CameraClearFlags.Skybox));
                Assert.That(RenderSettings.fog, Is.False);

                player.transform.position = new Vector3(3f, 0f, 1011f);
                Send(presenter, "LateUpdate");
                Send(environment, "LateUpdate");
                Assert.That(environment.IsUnderground, Is.True);
                Assert.That(RenderSettings.fog, Is.True);
                Assert.That(RenderSettings.fogMode, Is.EqualTo(FogMode.Linear));
                Assert.That(playerCamera.clearFlags, Is.EqualTo(CameraClearFlags.SolidColor));
                Assert.That(playerCamera.backgroundColor, Is.EqualTo(Color.black));
                var ownLight = environment.OwnLight;
                Assert.That(ownLight.enabled, Is.True);
                Assert.That(ownLight.type, Is.EqualTo(LightType.Point));
                Assert.That(ownLight.shadows, Is.EqualTo(LightShadows.None));
                Assert.That(ownLight.range, Is.EqualTo(UndergroundEnvironment.OwnLightRange));
                Assert.That(ownLight.intensity, Is.EqualTo(UndergroundEnvironment.OwnLightIntensity));
                Assert.That(ownLight.color, Is.EqualTo(new Color(1f, 0.86f, 0.68f)));
                Assert.That(ownLight.transform.position, Is.EqualTo(player.transform.position + (Vector3.up * UndergroundEnvironment.OwnLightHeight)));
                Assert.That(RenderSettings.sun, Is.SameAs(sun));
                Assert.That(sun.shadows, Is.EqualTo(LightShadows.Soft));

                player.transform.position = new Vector3(-16.6f, 0f, 19.4f);
                Send(presenter, "LateUpdate");
                Send(environment, "LateUpdate");
                Assert.That(environment.IsUnderground, Is.False);
                Assert.That(ownLight.enabled, Is.False);
                Assert.That(playerCamera.clearFlags, Is.EqualTo(CameraClearFlags.Skybox));
                Assert.That(playerCamera.backgroundColor, Is.EqualTo(Color.blue));
                Assert.That(RenderSettings.fog, Is.False);
                Assert.That(RenderSettings.ambientMode, Is.EqualTo(AmbientMode.Trilight));
                Assert.That(sun.transform.rotation, Is.EqualTo(surfaceSunRotation), "the rotation as the scene held it");
                Assert.That(sun.intensity, Is.EqualTo(1.2f));
            }
            finally
            {
                Send(environment, "OnDisable");
            }
        }

        // The underground fog is linear, so a player build must keep the linear fog variants;
        // the other fog modes are not used and are stripped.
        [Test]
        public void PlayerBuildsKeepTheLinearFogVariants()
        {
            var settings = new SerializedObject(GraphicsSettings.GetGraphicsSettings());
            Assert.That(settings.FindProperty("m_FogStripping").intValue, Is.EqualTo(1), "custom fog stripping");
            Assert.That(settings.FindProperty("m_FogKeepLinear").boolValue, Is.True);
        }

        private T Create<T>(string name)
            where T : Component
        {
            var gameObject = new GameObject(name);
            objects.Add(gameObject);
            return gameObject.AddComponent<T>();
        }

        private static void Send(Component component, string message)
        {
            component.GetType()
                .GetMethod(message, BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(component, null);
        }
    }
}
