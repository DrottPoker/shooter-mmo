using UnityEngine;
using UnityEngine.SceneManagement;

namespace Mmorpg.Client.Gameplay
{
    // The light of the local player's place. When it starts it remembers the scene's own lighting
    // as the surface's: the ambient light, the reflection intensity, the fog, the sun's rotation,
    // color, and intensity, and the clear of the local player's camera. In an underground place it
    // applies UndergroundEnvironment and turns on a light of its own that goes with the character;
    // on the surface it restores the remembered values exactly. The sun stays the one enabled,
    // shadow-casting directional light and RenderSettings.sun, which the body shadows follow. A new
    // local player's camera gets the values of the place again. Destroyed, it restores the surface,
    // so a test or the next scene finds RenderSettings as it found them.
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
        public void Initialize(PlaceTransitionPresenter placePresenter, LocalPlayerSource localPlayerSource)
        {
            Unsubscribe();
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
            if (underground && IsOwnSceneActive())
            {
                Apply(false);
            }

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
                UndergroundEnvironment.Apply();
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
