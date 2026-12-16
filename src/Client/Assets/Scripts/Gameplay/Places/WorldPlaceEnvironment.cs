using Mmorpg.Client.Core;
using Mmorpg.Client.Worlds;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Mmorpg.Client.Gameplay
{
    public enum TimePreviewSource
    {
        None,
        Admin,
        Editor
    }

    // The surface follows the World clock. Underground, the place owns all the light until
    // the player returns. Both use the same shadow-casting directional light as the bodies.
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(PresentationExecutionOrder.Place)]
    public sealed class WorldPlaceEnvironment : MonoBehaviour
    {
        public const string OwnLightName = "PlaceOwnLight";

        private PlaceTransitionPresenter presenter;
        private LocalPlayerSource localPlayers;
        private bool subscribed;
        private bool remembered;
        private SceneLighting surface;
        private Light ownLight;
        private WorldSky sky;
        private IClientSession session;
        private float cloudTurns;

        public float CycleSeconds { get; private set; }

        public TimePreviewSource PreviewSource { get; private set; }
        public float PreviewSpeed { get; private set; }

        public void PreviewTime(TimePreviewSource source, float seconds, float speed)
        {
            if (session != null && !session.Settings.Build.HasDevelopmentTools)
            {
                return;
            }

            PreviewSource = source;
            PreviewSpeed = speed;
            CycleSeconds = Mathf.Repeat(seconds, WorldTime.Period);
        }

        public void ResumeWorldTime()
        {
            PreviewSource = TimePreviewSource.None;
            PreviewSpeed = 0f;
            UpdateClock(0f);
        }

        // Whether the underground values are applied now.
        private bool underground;

        // The camera of the local player, with its own clear, which the surface restores.
        private Camera playerCamera;
        private CameraClearFlags cameraClearFlags;
        private Color cameraBackground;

        public bool IsUnderground
        {
            get { return underground; }
        }

        // The light that goes with the character underground.
        public Light OwnLight
        {
            get { return ownLight; }
        }

        // Called by the composition root before the component is activated.
        public void Initialize(
            PlaceTransitionPresenter placePresenter,
            LocalPlayerSource localPlayerSource,
            TimeOfDayProfile profile = null,
            IClientSession clientSession = null)
        {
            Unsubscribe();
            sky?.Release();
            session = clientSession;
            sky = profile != null && profile.skyShader != null && profile.keys != null && profile.keys.Length > 0
                ? new WorldSky(profile, gameObject)
                : null;
            presenter = placePresenter;
            localPlayers = localPlayerSource;
            if (isActiveAndEnabled)
            {
                Subscribe();
            }
        }

        private void Awake()
        {
            Remember();
            EnsureOwnLight();
        }

        private void OnEnable()
        {
            Subscribe();
        }

        private void OnDisable()
        {
            Unsubscribe();
        }

        private void OnDestroy()
        {
            Unsubscribe();

            // The lighting belongs to the scene: once another scene is active, this one's goes
            // with it, and restoring would write into the other's.
            if ((underground || sky != null) && IsOwnSceneActive())
            {
                surface.Restore();
                underground = false;
                ApplyToCamera();
            }

            sky?.Release();

            if (ownLight != null)
            {
                Destroy(ownLight.gameObject);
                ownLight = null;
            }
        }

        private void LateUpdate()
        {
            var player = localPlayers != null ? localPlayers.Controller : null;
            FollowCamera(player);
            PlaceOwnLight(player);
            if (sky != null && player != null && IsOwnSceneActive())
            {
                UpdateClock(Time.unscaledDeltaTime);
                if (!underground)
                {
                    LightSurface();
                }
            }
        }

        private void UpdateClock(float elapsed)
        {
            // Only the lighting clock follows the time slider.
            var sample = session?.ActiveSimulationSession;
            var synchronized = sample != null && sample.serverTimeUnixMilliseconds > 0;
            var timestamp = synchronized ? sample.serverTimeUnixMilliseconds : System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var sinceSample = synchronized ? Time.realtimeSinceStartupAsDouble - sample.sampledAtRealtime : 0d;
            cloudTurns = WorldTime.CloudTurns(timestamp, sinceSample);
            if (PreviewSource != TimePreviewSource.None)
            {
                CycleSeconds = Mathf.Repeat(CycleSeconds + elapsed * PreviewSpeed, WorldTime.Period);
                return;
            }
            CycleSeconds = (float)WorldTime.CycleSeconds(timestamp, sinceSample);
        }

        private void LightSurface()
        {
            float hour = WorldTime.Hour(CycleSeconds);
            var sun = WorldTime.SunDirection(hour);
            sky.Apply(hour, sun, WorldTime.MoonDirection(sun), cloudTurns);
        }

        // Applies the place the presenter reports now.
        private void OnPlaceChanged()
        {
            Apply(presenter != null && presenter.IsUnderground);
        }

        private void Apply(bool toUnderground)
        {
            Remember();
            var player = localPlayers != null ? localPlayers.Controller : null;
            FollowCamera(player);
            underground = toUnderground;
            if (toUnderground)
            {
                sky?.Hide();
                UndergroundEnvironment.Apply(presenter != null && presenter.Places != null
                    ? presenter.Places.Atmosphere(presenter.PlaceIndex)
                    : UndergroundAtmosphere.Default);
            }
            else if (sky != null)
            {
                UpdateClock(0f);
                LightSurface();
            }
            else
            {
                surface.Restore();
            }

            ApplyToCamera();
            PlaceOwnLight(player);
        }

        // A new camera remembers its own clear and gets the place's.
        private void FollowCamera(LocalPlayerController player)
        {
            var orbit = player != null ? player.PlayerCamera : null;
            var current = orbit != null ? orbit.Camera : null;
            if (ReferenceEquals(current, playerCamera))
            {
                return;
            }

            // A camera that stays, as when the local player changes, gets its own clear back.
            if (underground && playerCamera != null)
            {
                playerCamera.clearFlags = cameraClearFlags;
                playerCamera.backgroundColor = cameraBackground;
            }

            playerCamera = current;
            if (playerCamera == null)
            {
                return;
            }

            cameraClearFlags = playerCamera.clearFlags;
            cameraBackground = playerCamera.backgroundColor;
            ApplyToCamera();
        }

        private void ApplyToCamera()
        {
            if (playerCamera == null)
            {
                return;
            }

            playerCamera.clearFlags = underground ? CameraClearFlags.SolidColor : cameraClearFlags;
            playerCamera.backgroundColor = underground ? UndergroundEnvironment.Background : cameraBackground;
        }

        private void PlaceOwnLight(LocalPlayerController player)
        {
            if (ownLight == null)
            {
                return;
            }

            var on = underground && player != null;
            if (on)
            {
                ownLight.transform.position = player.transform.position + (Vector3.up * UndergroundEnvironment.OwnLightHeight);
            }

            if (ownLight.enabled != on)
            {
                ownLight.enabled = on;
            }
        }

        private void Remember()
        {
            if (remembered)
            {
                return;
            }

            surface = SceneLighting.Capture();
            remembered = true;
        }

        private void EnsureOwnLight()
        {
            if (ownLight != null)
            {
                return;
            }

            var lightObject = new GameObject(OwnLightName);
            lightObject.transform.SetParent(transform, false);
            ownLight = lightObject.AddComponent<Light>();
            ownLight.type = LightType.Point;
            ownLight.color = UndergroundEnvironment.OwnLightColor;
            ownLight.range = UndergroundEnvironment.OwnLightRange;
            ownLight.intensity = UndergroundEnvironment.OwnLightIntensity;
            ownLight.shadows = LightShadows.None;
            ownLight.enabled = false;
        }

        private bool IsOwnSceneActive()
        {
            var scene = gameObject.scene;
            return scene.IsValid() && scene == SceneManager.GetActiveScene();
        }

        private void Subscribe()
        {
            if (subscribed || presenter == null)
            {
                return;
            }

            presenter.PlaceChanged += OnPlaceChanged;
            subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!subscribed)
            {
                return;
            }

            if (presenter != null)
            {
                presenter.PlaceChanged -= OnPlaceChanged;
            }

            subscribed = false;
        }
    }
}
