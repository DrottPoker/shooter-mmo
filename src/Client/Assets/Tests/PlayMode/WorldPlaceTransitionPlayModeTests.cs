using System.Collections;
using LiteNetLib;
using Mmorpg.Client.Api;
using Mmorpg.Client.Core;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Ui;
using Mmorpg.Client.Worlds;
using Mmorpg.GameProtocol;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static Mmorpg.Client.Tests.PlayMode.ScriptedWorld;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Tests.PlayMode
{
    // A change of place in Development World 2 on a scripted worker: the player goes down the keep's
    // cellar stair with the worker's message before its snapshot, and comes back up with the
    // snapshot before the message. In the frame the character first shows in the other place the
    // cover is black, and it clears afterwards; underground the fog is on, the camera clears black
    // and passes walls, and the sun is still the shadow-casting Sun Source; back on the surface
    // a later time of day lights the same place.
    public sealed class WorldPlaceTransitionPlayModeTests
    {
        private const string TransitionId = "keep-cellar-entry";
        private const uint DownTick = 1000;
        private const uint UpTick = 1100;

        private static readonly Vector3 EntryArrival = new Vector3(-16.6f, 0f, 19.4f);
        private static readonly Vector3 StairArrival = new Vector3(3f, 0f, 1011f);

        [UnityTest]
        [Timeout(60000)]
        public IEnumerator ThePlayerGoesDownTheCellarStairAndBackUnderTheCover()
        {
            var world = new ScriptedWorld(
                "development-world-2",
                DevelopmentWorld2Scene,
                Rect.MinMaxRect(-190f, -190f, 190f, 1018f),
                new RealtimePlayerState(EntryArrival.x, EntryArrival.y, EntryArrival.z, 0f, 0f, 0f, 0f, true));
            yield return world.Load(null);
            var config = ClientConfig.Load(out var configHandle);
            GameObject root = null;
            try
            {
                yield return world.Enter();
                var player = world.Context.LocalPlayer;
                Assert.That(player, Is.Not.Null);
                Assert.That(player.IsServerAuthoritative, Is.True);
                var places = Object.FindAnyObjectByType<WorldPlacesAuthoring>(FindObjectsInactive.Include);
                Assert.That(places, Is.Not.Null);

                root = new GameObject("Place transition test");
                root.SetActive(false);
                var presenter = root.AddComponent<PlaceTransitionPresenter>();
                presenter.Initialize(places, world.LocalPlayers, world.Movement, new WorldInputFocus());
                var environment = root.AddComponent<WorldPlaceEnvironment>();
                var clock = new ClientSession(PlayModeClient.Session.Settings);
                clock.EnterWorld(ClockSample(WorldTime.Period / 2));
                environment.Initialize(presenter, world.LocalPlayers, config.TimeOfDay, clock);
                var cover = root.AddComponent<WorldCover>();
                cover.Initialize(presenter);
                var probe = root.AddComponent<PlaceFrameProbe>();
                probe.Initialize(player, cover, environment);
                root.SetActive(true);

                yield return Until(() => presenter.PlaceIndex >= 0, "the presenter never took the first place");
                var orbit = player.PlayerCamera;
                var playerCamera = orbit.Camera;
                var sun = RenderSettings.sun;
                Assert.That(sun, Is.Not.Null);
                Assert.That(sun.shadows, Is.Not.EqualTo(LightShadows.None));
                var surfaceFog = RenderSettings.fog;
                var surfaceClear = playerCamera.clearFlags;
                Assert.That(RenderSettings.skybox.shader, Is.EqualTo(config.TimeOfDay.skyShader));
                Assert.That(Vector3.Dot(-sun.transform.forward, WorldTime.SunDirection(12f)), Is.GreaterThan(0.99f));
                var surfaceSunIntensity = sun.intensity;
                Assert.That(presenter.IsUnderground, Is.False);
                Assert.That(presenter.IsCovered, Is.False, "the first place shows without a cover");
                Assert.That(cover.IsShown, Is.False);
                Assert.That(orbit.CollisionEnabled, Is.True);

                // Down: the message first, then the snapshot of its tick.
                world.Transport.Deliver(
                    RealtimeProtocol.EncodeOwnerPlaceTransition(new RealtimeOwnerPlaceTransition(TransitionId, 1, DownTick)),
                    RealtimeProtocol.OwnerChannel);
                yield return Until(() => presenter.IsCovered, "the message never covered the World");
                Assert.That(presenter.CoverAlpha, Is.EqualTo(1f));
                Assert.That(presenter.IsUnderground, Is.False, "the character still stands at the stair");
                probe.Watch(underground: true);
                world.Transport.Deliver(
                    RealtimeProtocol.EncodeOwnerSimulationSnapshot(Snapshot(1000, DownTick, StairArrival, 180f)),
                    RealtimeProtocol.UnreliableReceiveChannel,
                    DeliveryMethod.Unreliable);
                yield return Until(() => probe.Seen, "the character never showed in the cellar");
                Assert.That(probe.CoverShown, Is.True, "the cover draws in the first frame in the cellar");
                Assert.That(probe.CoverAlpha, Is.EqualTo(1f), "the cover is black in the first frame in the cellar");
                Assert.That(probe.EnvironmentUnderground, Is.True, "the cellar's light is on in its first frame");
                Assert.That(presenter.IsUnderground, Is.True);
                Assert.That(RenderSettings.fog, Is.True);
                Assert.That(RenderSettings.fogMode, Is.EqualTo(FogMode.Linear));
                Assert.That(playerCamera.clearFlags, Is.EqualTo(CameraClearFlags.SolidColor));
                Assert.That(playerCamera.backgroundColor, Is.EqualTo(Color.black));
                Assert.That(orbit.CollisionEnabled, Is.False);
                Assert.That(RenderSettings.sun, Is.SameAs(sun));
                Assert.That(sun.enabled, Is.True);
                Assert.That(sun.shadows, Is.Not.EqualTo(LightShadows.None));
                Assert.That(environment.OwnLight.enabled, Is.True);
                var midnight = ClockSample(0);
                clock.EnterWorld(midnight);
                yield return Until(() => !presenter.IsCovered, "the cover never cleared in the cellar");
                Assert.That(sun.intensity, Is.EqualTo(UndergroundEnvironment.SunIntensity));
                Assert.That(Shader.GetGlobalFloat("_WorldSkyActive"), Is.Zero);
                Assert.That(cover.IsShown, Is.False);

                // Up: the snapshot first, then the message of its tick.
                probe.Watch(underground: false);
                world.Transport.Deliver(
                    RealtimeProtocol.EncodeOwnerSimulationSnapshot(Snapshot(1001, UpTick, EntryArrival, 180f)),
                    RealtimeProtocol.UnreliableReceiveChannel,
                    DeliveryMethod.Unreliable);
                yield return Until(() => probe.Seen, "the character never showed on the surface again");
                Assert.That(probe.CoverShown, Is.True, "the cover draws in the first frame on the surface");
                Assert.That(probe.CoverAlpha, Is.EqualTo(1f), "the cover is black in the first frame on the surface");
                Assert.That(probe.EnvironmentUnderground, Is.False);
                world.Transport.Deliver(
                    RealtimeProtocol.EncodeOwnerPlaceTransition(new RealtimeOwnerPlaceTransition(TransitionId, 0, UpTick)),
                    RealtimeProtocol.OwnerChannel);
                yield return null;
                yield return null;
                yield return Until(() => !presenter.IsCovered, "the cover never cleared on the surface");
                Assert.That(presenter.IsUnderground, Is.False);
                Assert.That(RenderSettings.fog, Is.EqualTo(surfaceFog));
                Assert.That(playerCamera.clearFlags, Is.EqualTo(surfaceClear));
                Assert.That(orbit.CollisionEnabled, Is.True);
                Assert.That(RenderSettings.sun, Is.SameAs(sun));
                var moon = WorldTime.MoonDirection(WorldTime.SunDirection(0f));
                Assert.That(Vector3.Dot(-sun.transform.forward, moon), Is.GreaterThan(0.99f));
                Assert.That(sun.intensity, Is.InRange(0.1f, surfaceSunIntensity * 0.6f));
                Assert.That(Shader.GetGlobalFloat("_WorldSkyActive"), Is.EqualTo(1f));
                Assert.That(environment.OwnLight.enabled, Is.False);

                // Previewing the sun must not replace the session's midnight sample.
                environment.PreviewTime(TimePreviewSource.Admin, WorldTime.Period / 2f, 0f);
                yield return null;
                Assert.That(Vector3.Dot(-sun.transform.forward, WorldTime.SunDirection(12f)), Is.GreaterThan(0.99f));
                environment.PreviewTime(TimePreviewSource.Admin, WorldTime.Sunset, 60f);
                yield return null;
                Assert.That(environment.CycleSeconds, Is.GreaterThan(WorldTime.Sunset));
                var elapsed = Time.realtimeSinceStartupAsDouble - midnight.sampledAtRealtime;
                Assert.That(Shader.GetGlobalVector("_WorldSun").w,
                    Is.EqualTo(WorldTime.CloudTurns(midnight.serverTimeUnixMilliseconds, elapsed)).Within(0.0001f));
                environment.ResumeWorldTime();
                yield return null;
                Assert.That(Vector3.Dot(-sun.transform.forward, moon), Is.GreaterThan(0.99f));
            }
            finally
            {
                if (root != null)
                {
                    Object.Destroy(root);
                }

                world.Dispose();
                ClientAssets.Release(configHandle);
            }
        }

        private static ActiveSimulationSessionResponse ClockSample(int seconds)
        {
            return new ActiveSimulationSessionResponse
            {
                serverTimeUnixMilliseconds = (WorldTime.Period + seconds) * 1000L,
                sampledAtRealtime = Time.realtimeSinceStartupAsDouble
            };
        }

        private static RealtimeOwnerSimulationSnapshot Snapshot(uint sequence, uint tick, Vector3 position, float yaw)
        {
            return new RealtimeOwnerSimulationSnapshot(
                sequence,
                tick,
                0,
                new RealtimePlayerState(position.x, position.y, position.z, 0f, 0f, 0f, yaw, true),
                new RealtimeMovementPathProgress(0, 0, 0));
        }

        // Records what the frame drew when the character first stands in the watched kind of place:
        // it runs after the presenter, the environment, and the cover.
        [DefaultExecutionOrder(PresentationExecutionOrder.Measurements + 100)]
        private sealed class PlaceFrameProbe : MonoBehaviour
        {
            private LocalPlayerController player;
            private WorldCover cover;
            private WorldPlaceEnvironment environment;
            private bool watching;
            private bool underground;

            public bool Seen { get; private set; }

            public bool CoverShown { get; private set; }

            public float CoverAlpha { get; private set; }

            public bool EnvironmentUnderground { get; private set; }

            public void Initialize(LocalPlayerController localPlayer, WorldCover worldCover, WorldPlaceEnvironment placeEnvironment)
            {
                player = localPlayer;
                cover = worldCover;
                environment = placeEnvironment;
            }

            public void Watch(bool underground)
            {
                this.underground = underground;
                watching = true;
                Seen = false;
            }

            private void LateUpdate()
            {
                if (!watching || player == null)
                {
                    return;
                }

                var inCellar = player.transform.position.z > 1000f;
                if (inCellar != underground)
                {
                    return;
                }

                watching = false;
                Seen = true;
                CoverShown = cover.IsShown;
                CoverAlpha = cover.Alpha;
                EnvironmentUnderground = environment.IsUnderground;
            }
        }
    }
}
