using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // A RuneScape-style camera that orbits the player. Dragging with the middle mouse
    // button or holding the arrow keys turns and tilts it, and the scroll wheel zooms. The
    // cursor always stays free for click-to-move.
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    [DefaultExecutionOrder(PresentationExecutionOrder.Camera)]
    public sealed class OrbitCameraController : MonoBehaviour
    {
        private const int InitialCollisionHitCapacity = 16;

        [SerializeField] private Transform target;

        // From the neck-high pivot, 0.6 meters keeps the camera about 30 centimeters
        // from the body at every tilt.
        [SerializeField, Min(0.5f)] private float minimumDistance = 0.6f;
        [SerializeField, Min(0.5f)] private float maximumDistance = 15f;
        [SerializeField, Min(0.5f)] private float initialDistance = 12f;
        [SerializeField, Range(0f, 89f)] private float minimumPitch = 10f;
        [SerializeField, Range(0f, 89f)] private float maximumPitch = 80f;
        [SerializeField, Range(0f, 89f)] private float initialPitch = 40f;
        [SerializeField, Min(0f)] private float dragDegreesPerPixel = 0.25f;
        [SerializeField, Min(0f)] private float keyYawDegreesPerSecond = 120f;
        [SerializeField, Min(0f)] private float keyPitchDegreesPerSecond = 60f;
        [SerializeField, Range(0.01f, 0.9f)] private float zoomStepFraction = 0.15f;
        [SerializeField, Min(0.01f)] private float zoomSharpness = 12f;
        [SerializeField, Min(0.01f)] private float obstructionReleaseSharpness = 6f;
        [SerializeField, Range(1f, 179f)] private float fieldOfView = 55f;
        [SerializeField, Min(0.01f)] private float collisionRadius = 0.25f;
        [SerializeField, Min(0f)] private float collisionPadding = 0.1f;
        [SerializeField] private LayerMask collisionLayers = ~0;

        // Grows when a cast fills it, so a cast never loses a hit.
        private RaycastHit[] collisionHits = new RaycastHit[InitialCollisionHitCapacity];
        private Camera controlledCamera;
        private LocalPlayerInput playerInput;
        private WorldInputFocus inputFocus;
        private Transform collisionIgnoreRoot;
        private float yaw;
        private float pitch;
        private float zoomDistance;
        private float smoothedZoomDistance;
        private float appliedDistance;
        private bool poseInitialized;
        private Vector3 focusPosition;
        private Vector3 desiredPosition;
        private Quaternion desiredRotation = Quaternion.identity;
        private bool hasDesiredPosition;
        private int posedFrame = -1;

        public Camera Camera
        {
            get
            {
                if (controlledCamera == null)
                {
                    controlledCamera = GetComponent<Camera>();
                }

                return controlledCamera;
            }
        }

        public float Yaw
        {
            get { return yaw; }
        }

        public float Pitch
        {
            get { return pitch; }
        }

        public float ZoomDistance
        {
            get { return zoomDistance; }
        }

        // Whether geometry pulls the camera in. Off, the camera stands at its wanted distance and
        // passes through everything, as underground, where the walls stay whole.
        public bool CollisionEnabled { get; set; } = true;

        // Where the camera wants to be this frame, before geometry pulls it in: the building
        // cutaway decides from it what to open. The camera's position before its first pose.
        public Vector3 DesiredPosition
        {
            get { return hasDesiredPosition ? desiredPosition : transform.position; }
        }

        // The point the camera orbits this frame, where its collision cast starts. The camera's
        // position before its first pose.
        public Vector3 FocusPosition
        {
            get { return hasDesiredPosition ? focusPosition : transform.position; }
        }

        private void Awake()
        {
            InitializePose();
        }

        private void OnEnable()
        {
            InitializePose();
            ReleaseCursor();
        }

        private void LateUpdate()
        {
            if (target == null)
            {
                return;
            }

            DecidePose();
            ResolveCollision(Time.unscaledDeltaTime);
        }

        // Decides this frame's pose, once a frame: applies the input and places the focus and
        // the position the camera wants. The building cutaway asks for it before the camera's
        // own LateUpdate, so what it opens is out of the way when the camera resolves its
        // collision later in the same frame.
        public void DecidePose()
        {
            if (target == null || posedFrame == Time.frameCount)
            {
                return;
            }

            posedFrame = Time.frameCount;
            if (playerInput == null)
            {
                playerInput = target.GetComponentInParent<LocalPlayerInput>();
                if (playerInput != null)
                {
                    collisionIgnoreRoot = playerInput.transform;
                    playerInput.Initialize();
                }
            }

            if (playerInput != null)
            {
                // Scrolling a panel must not zoom the camera behind it.
                var overInterface = inputFocus != null
                    && inputFocus.IsPointerOverInterface(playerInput.PointerPosition);
                // The arrow keys move the caret of a text field, not the camera behind it.
                var typing = inputFocus != null && inputFocus.IsKeyboardHeldByInterface;
                ApplyInput(
                    playerInput.CameraOrbitHeld ? playerInput.CameraOrbitDelta : Vector2.zero,
                    typing ? Vector2.zero : playerInput.CameraRotate,
                    overInterface ? 0f : playerInput.CameraZoom,
                    Time.unscaledDeltaTime);
            }

            PlacePose(Time.unscaledDeltaTime);
        }

        public void SetTarget(Transform followTarget, LocalPlayerInput input)
        {
            target = followTarget;
            playerInput = input;
            collisionIgnoreRoot = input != null ? input.transform : followTarget;
            if (followTarget != null)
            {
                // Start behind the player, looking where it faces.
                yaw = followTarget.eulerAngles.y;
                appliedDistance = smoothedZoomDistance;
            }
        }

        public void SetInputFocus(WorldInputFocus focus)
        {
            inputFocus = focus;
        }

        // Turns the camera around the player by the degrees, as after a transition, so it keeps
        // its angle to the direction of travel.
        public void RotateYaw(float degrees)
        {
            InitializePose();
            yaw = Mathf.Repeat(yaw + degrees, 360f);
        }

        public Ray ScreenPointToRay(Vector2 screenPosition)
        {
            return Camera.ScreenPointToRay(new Vector3(screenPosition.x, screenPosition.y, 0f));
        }

        // Turns, tilts, and zooms the camera. The orbit delta is in pixels, the rotate
        // input in -1..1 per axis, and the zoom in scroll notches, positive toward the player.
        public void ApplyInput(Vector2 orbitDelta, Vector2 rotate, float zoom, float deltaTime)
        {
            InitializePose();
            var clampedDeltaTime = Mathf.Max(0f, deltaTime);
            yaw = Mathf.Repeat(
                yaw
                + (orbitDelta.x * dragDegreesPerPixel)
                - (rotate.x * keyYawDegreesPerSecond * clampedDeltaTime),
                360f);
            pitch = Mathf.Clamp(
                pitch
                - (orbitDelta.y * dragDegreesPerPixel)
                + (rotate.y * keyPitchDegreesPerSecond * clampedDeltaTime),
                minimumPitch,
                maximumPitch);

            // One notch zooms by a fixed share of the distance, which feels even at every
            // zoom level. Platform scroll ranges differ, so a frame counts as one notch.
            var notches = Mathf.Clamp(zoom, -1f, 1f);
            if (!Mathf.Approximately(notches, 0f))
            {
                zoomDistance = Mathf.Clamp(
                    zoomDistance * Mathf.Pow(1f - zoomStepFraction, notches),
                    minimumDistance,
                    maximumDistance);
            }
        }

        private void InitializePose()
        {
            if (poseInitialized)
            {
                return;
            }

            Camera.fieldOfView = fieldOfView;
            pitch = Mathf.Clamp(initialPitch, minimumPitch, maximumPitch);
            zoomDistance = Mathf.Clamp(initialDistance, minimumDistance, maximumDistance);
            smoothedZoomDistance = zoomDistance;
            appliedDistance = zoomDistance;
            poseInitialized = true;
        }

        private void PlacePose(float deltaTime)
        {
            var zoomBlend = 1f - Mathf.Exp(-zoomSharpness * deltaTime);
            smoothedZoomDistance = Mathf.Lerp(smoothedZoomDistance, zoomDistance, zoomBlend);

            focusPosition = target.position;
            desiredRotation = Quaternion.Euler(pitch, yaw, 0f);
            desiredPosition = focusPosition + (desiredRotation * Vector3.back * smoothedZoomDistance);
            hasDesiredPosition = true;
        }

        private void ResolveCollision(float deltaTime)
        {
            var direction = desiredRotation * Vector3.back;
            var allowedDistance = ResolveCollisionDistance(focusPosition, direction, smoothedZoomDistance);

            // Geometry pulls the camera in at once and lets it out smoothly, so walking past
            // a wall never makes the view jump back and forth.
            if (allowedDistance < appliedDistance)
            {
                appliedDistance = allowedDistance;
            }
            else
            {
                var releaseBlend = 1f - Mathf.Exp(-obstructionReleaseSharpness * deltaTime);
                appliedDistance = Mathf.Lerp(appliedDistance, allowedDistance, releaseBlend);
            }

            transform.SetPositionAndRotation(focusPosition + (direction * appliedDistance), desiredRotation);
        }

        private float ResolveCollisionDistance(Vector3 focus, Vector3 direction, float desiredDistance)
        {
            if (!CollisionEnabled)
            {
                return desiredDistance;
            }

            var hitCount = CastForCollisions(focus, direction, desiredDistance);

            // A full buffer may lack the nearest hits, and the hits it holds may all be passable
            // things, such as a pile of corpses in front of a wall. Cast again with more room
            // until every hit fits.
            while (hitCount == collisionHits.Length)
            {
                collisionHits = new RaycastHit[collisionHits.Length * 2];
                hitCount = CastForCollisions(focus, direction, desiredDistance);
            }

            var resolvedDistance = desiredDistance;
            for (var index = 0; index < hitCount; index++)
            {
                var hit = collisionHits[index];
                if (hit.collider == null
                    || (collisionIgnoreRoot != null
                        && hit.collider.transform.IsChildOf(collisionIgnoreRoot)))
                {
                    continue;
                }

                // A small single thing marked CameraPassable stands in front of the character
                // instead, where the silhouette shows it. The mark is looked up only for a hit
                // that would pull the camera in.
                var hitDistance = Mathf.Max(0.1f, hit.distance - collisionPadding);
                if (hitDistance >= resolvedDistance
                    || hit.collider.GetComponentInParent<CameraPassable>() != null)
                {
                    continue;
                }

                resolvedDistance = hitDistance;
            }

            return resolvedDistance;
        }

        private int CastForCollisions(Vector3 focus, Vector3 direction, float distance)
        {
            return Physics.SphereCastNonAlloc(
                focus,
                collisionRadius,
                direction,
                collisionHits,
                distance,
                collisionLayers,
                QueryTriggerInteraction.Ignore);
        }

        private static void ReleaseCursor()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}
