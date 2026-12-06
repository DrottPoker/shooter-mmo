using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mmorpg.Client.Gameplay
{
    // Lets a body cast the sun's shadow only while that shadow can reach the picture of a view, so
    // a body that no camera sees and whose shadow no camera sees is drawn into no shadow cascade,
    // and its Animator and skinning rest as those of a body out of view do. A body registers its
    // renderers while it is enabled in play: a player's combined renderer, measured by the cube of
    // ClothChainScheduler.ViewBounds, and a Mob's renderers, measured by a box around them made with
    // its view. Once a frame, after the camera moved, a renderer casts with the mode it registered
    // with while ShadowReachesView holds for one view, and casts nothing otherwise; a renderer that
    // registered without a shadow is never touched. The views are those the cloth is laid for and,
    // in the Editor, the Scene views that draw. The sun is the active scene's Sun Source
    // (RenderSettings.sun), which every World scene sets; the rule follows that light only, so a
    // local light that cast shadows would need a reach of its own. Without a view, without a Sun
    // Source that casts shadows, or while Active is false, every renderer casts as it registered.
    // The scheduler puts itself in play with the first body. See docs/UNITY_CLIENT_ARCHITECTURE.md,
    // Crowd Performance.
    [DefaultExecutionOrder(PresentationExecutionOrder.BodyShadows)]
    public sealed class BodyShadowScheduler : MonoBehaviour
    {
        // How far below a body's head the ground its shadow falls on may lie, in meters: a body of
        // 2 m that stands up to 6 m above that ground.
        public const float ShadowDrop = 8f;

        // The longest shadow the rule follows, in meters, for a low sun or a light that does not
        // point down.
        public const float LongestReach = 40f;

        // A Mob's box reaches this far beyond its renderers on every side, in meters, so its clips
        // stay inside it.
        public const float CreaturePadding = 1f;

#if UNITY_EDITOR
        // A Scene view counts this long after it last drew, in seconds.
        public const float SceneViewMemory = 1f;
#endif

        private static readonly ProfilerMarker StepMarker = new ProfilerMarker("BodyShadowScheduler.Step");
        private static BodyShadowScheduler runner;

        private readonly List<Entry> entries = new List<Entry>();
        private readonly Dictionary<Renderer, int> indexOf = new Dictionary<Renderer, int>(new SameRenderer());
        // The cameras of this frame and the planes of each one's view, reusing the plane arrays.
        private readonly List<Camera> views = new List<Camera>();
        private readonly List<Plane[]> planePool = new List<Plane[]>();
        private readonly List<Plane[]> planes = new List<Plane[]>();
        private Action<List<Camera>> collectViews;
        private Func<Light> findSun;
        private int unseen;
#if UNITY_EDITOR
        private readonly List<Camera> sceneCameras = new List<Camera>();
        private readonly List<float> sceneCameraTimes = new List<float>();
#endif

        // A registered renderer: the body that measures it, a creature's box relative to that body,
        // the mode it registered with, and whether it casts nothing now.
        private struct Entry
        {
            public Renderer Renderer;
            public Transform Body;
            public bool Creature;
            public Bounds Box;
            public ShadowCastingMode Mode;
            public bool Off;
        }

        // Whether the rule decides; false gives every renderer its own mode back from the next
        // frame, as for a measurement.
        public static bool Active { get; set; } = true;

        // How many renderers are registered, and how many of them cast nothing now.
        public static int Count
        {
            get { return runner != null ? runner.entries.Count : 0; }
        }

        public static int Unseen
        {
            get { return runner != null ? runner.unseen : 0; }
        }

        // The scheduler in play, or null before the first body.
        internal static BodyShadowScheduler Running
        {
            get { return runner; }
        }

        // The cameras whose views count this frame: the views the cloth is laid for and, in the
        // Editor, the Scene views that drew within SceneViewMemory; the tests give their own.
        internal Action<List<Camera>> CollectViews
        {
            get { return collectViews ??= CollectPlayViews; }
            set { collectViews = value; }
        }

        // The light whose shadow the rule follows, or null; the tests give their own.
        internal Func<Light> FindSun
        {
            get { return findSun ??= CurrentSun; }
            set { findSun = value; }
        }

        // A player's body in play: its renderer is measured by the body's view cube.
        public static void Add(Transform body, Renderer renderer)
        {
            InPlay()?.Enter(body, renderer);
        }

        // A creature in play, such as a Mob: each of its renderers is measured by one box around all
        // of them as they are now, relative to the root, padded by CreaturePadding.
        public static void AddCreature(Transform root)
        {
            InPlay()?.EnterCreature(root);
        }

        // The renderer goes, or its body is disabled: it gets its own mode back.
        public static void Remove(Renderer renderer)
        {
            if (runner != null)
            {
                runner.Leave(renderer);
            }
        }

        // Every renderer of the body goes, as with a creature's view.
        public static void Remove(Transform body)
        {
            if (runner != null)
            {
                runner.LeaveBody(body);
            }
        }

        // Whether the body's shadow can reach one of the views: whether one view's planes meet the
        // box that encloses the body and the body moved along the light by its Reach.
        public static bool ShadowReachesView(Bounds body, Vector3 lightDirection, IReadOnlyList<Plane[]> views)
        {
            var direction = lightDirection.normalized;
            var swept = body;
            swept.Encapsulate(new Bounds(body.center + direction * Reach(direction), body.size));
            for (var index = 0; index < views.Count; index++)
            {
                if (GeometryUtility.TestPlanesAABB(views[index], swept))
                {
                    return true;
                }
            }

            return false;
        }

        // How far a shadow reaches from its body along the light: as far as the light takes to fall
        // ShadowDrop, at most LongestReach, and LongestReach when the light does not point down.
        public static float Reach(Vector3 lightDirection)
        {
            var down = -lightDirection.normalized.y;
            return down > ShadowDrop / LongestReach ? ShadowDrop / down : LongestReach;
        }

        // The box around the renderers as they are now, padded by CreaturePadding, relative to the
        // root; false when none of them has a size, as under an inactive root.
        public static bool CreatureBox(Transform root, IReadOnlyList<Renderer> renderers, out Bounds box)
        {
            box = default;
            var found = false;
            var around = default(Bounds);
            for (var index = 0; index < renderers.Count; index++)
            {
                var renderer = renderers[index];
                if (renderer == null)
                {
                    continue;
                }

                var bounds = renderer.bounds;
                if (bounds.size == Vector3.zero)
                {
                    continue;
                }

                if (found)
                {
                    around.Encapsulate(bounds);
                }
                else
                {
                    around = bounds;
                    found = true;
                }
            }

            if (!found)
            {
                return false;
            }

            around.Expand(2f * CreaturePadding);
            box = Transformed(root.worldToLocalMatrix, around);
            return true;
        }

        // The renderer comes into this scheduler with its current mode, once; one that casts no
        // shadow is never touched.
        internal void Enter(Transform body, Renderer renderer)
        {
            Enter(body, renderer, false, default);
        }

        internal void EnterCreature(Transform root)
        {
            if (root == null)
            {
                return;
            }

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var creature = CreatureBox(root, renderers, out var box);
            foreach (var renderer in renderers)
            {
                Enter(root, renderer, creature, box);
            }
        }

        internal void Leave(Renderer renderer)
        {
            if (renderer is object && indexOf.TryGetValue(renderer, out var index))
            {
                RemoveAt(index);
            }
        }

        internal void LeaveBody(Transform body)
        {
            for (var index = entries.Count - 1; index >= 0; index--)
            {
                if (ReferenceEquals(entries[index].Body, body))
                {
                    RemoveAt(index);
                }
            }
        }

        // One decision for every renderer, which changes a renderer's mode only when its decision
        // changed; allocates nothing.
        internal void Step()
        {
            var light = Active ? FindSun() : null;
            if (light != null)
            {
                CollectViews(views);
            }

            if (light == null || views.Count == 0)
            {
                RestoreAll();
                return;
            }

            planes.Clear();
            for (var index = 0; index < views.Count; index++)
            {
                if (planePool.Count <= index)
                {
                    planePool.Add(new Plane[6]);
                }

                GeometryUtility.CalculateFrustumPlanes(views[index], planePool[index]);
                planes.Add(planePool[index]);
            }

            var direction = light.transform.forward;
            for (var index = entries.Count - 1; index >= 0; index--)
            {
                var entry = entries[index];
                if (entry.Renderer == null || entry.Body == null)
                {
                    // Gone without leaving, as with its scene.
                    RemoveAt(index);
                    continue;
                }

                var box = entry.Creature ? Transformed(entry.Body.localToWorldMatrix, entry.Box)
                    : ClothChainScheduler.ViewBounds(entry.Body);
                var cast = ShadowReachesView(box, direction, planes);
                if (cast != entry.Off)
                {
                    continue;
                }

                entry.Off = !cast;
                entry.Renderer.shadowCastingMode = cast ? entry.Mode : ShadowCastingMode.Off;
                unseen += cast ? -1 : 1;
                entries[index] = entry;
            }
        }

        private static BodyShadowScheduler InPlay()
        {
            if (!Application.isPlaying)
            {
                return null;
            }

            if (runner == null)
            {
                var host = new GameObject(nameof(BodyShadowScheduler));
                DontDestroyOnLoad(host);
                runner = host.AddComponent<BodyShadowScheduler>();
            }

            return runner;
        }

        private void Enter(Transform body, Renderer renderer, bool creature, Bounds box)
        {
            if (body == null || renderer == null || indexOf.ContainsKey(renderer)
                || renderer.shadowCastingMode == ShadowCastingMode.Off)
            {
                return;
            }

            indexOf.Add(renderer, entries.Count);
            entries.Add(new Entry
            {
                Renderer = renderer,
                Body = body,
                Creature = creature,
                Box = box,
                Mode = renderer.shadowCastingMode,
            });
        }

        // Gives the renderer its own mode back and moves the last entry into its place.
        private void RemoveAt(int index)
        {
            var entry = entries[index];
            if (entry.Off)
            {
                unseen--;
                if (entry.Renderer != null)
                {
                    entry.Renderer.shadowCastingMode = entry.Mode;
                }
            }

            indexOf.Remove(entry.Renderer);
            var last = entries.Count - 1;
            if (index < last)
            {
                var moved = entries[last];
                entries[index] = moved;
                indexOf[moved.Renderer] = index;
            }

            entries.RemoveAt(last);
        }

        private void RestoreAll()
        {
            if (unseen == 0)
            {
                return;
            }

            for (var index = 0; index < entries.Count; index++)
            {
                var entry = entries[index];
                if (!entry.Off)
                {
                    continue;
                }

                if (entry.Renderer != null)
                {
                    entry.Renderer.shadowCastingMode = entry.Mode;
                }

                entry.Off = false;
                entries[index] = entry;
            }

            unseen = 0;
        }

        // The axis-aligned box that encloses the box moved by the matrix.
        private static Bounds Transformed(Matrix4x4 matrix, Bounds box)
        {
            var extents = box.extents;
            var size = new Vector3(
                Mathf.Abs(matrix.m00) * extents.x + Mathf.Abs(matrix.m01) * extents.y + Mathf.Abs(matrix.m02) * extents.z,
                Mathf.Abs(matrix.m10) * extents.x + Mathf.Abs(matrix.m11) * extents.y + Mathf.Abs(matrix.m12) * extents.z,
                Mathf.Abs(matrix.m20) * extents.x + Mathf.Abs(matrix.m21) * extents.y + Mathf.Abs(matrix.m22) * extents.z);
            return new Bounds(matrix.MultiplyPoint3x4(box.center), 2f * size);
        }

        private void CollectPlayViews(List<Camera> into)
        {
            ClothChainScheduler.CollectViews(into);
#if UNITY_EDITOR
            var now = Time.realtimeSinceStartup;
            for (var index = sceneCameras.Count - 1; index >= 0; index--)
            {
                var camera = sceneCameras[index];
                if (camera == null || now - sceneCameraTimes[index] > SceneViewMemory)
                {
                    sceneCameras.RemoveAt(index);
                    sceneCameraTimes.RemoveAt(index);
                }
                else
                {
                    into.Add(camera);
                }
            }
#endif
        }

        // The active scene's Sun Source while it is an enabled directional light that casts shadows,
        // otherwise null.
        private static Light CurrentSun()
        {
            var sun = RenderSettings.sun;
            return IsSun(sun) ? sun : null;
        }

        private static bool IsSun(Light light)
        {
            return light != null && light.isActiveAndEnabled && light.type == LightType.Directional
                && light.shadows != LightShadows.None;
        }

        // Play without a domain reload keeps statics; the runner of the last play is gone.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            runner = null;
            Active = true;
        }

        private void OnEnable()
        {
#if UNITY_EDITOR
            RenderPipelineManager.beginCameraRendering += NoteSceneView;
#endif
        }

        private void OnDisable()
        {
#if UNITY_EDITOR
            RenderPipelineManager.beginCameraRendering -= NoteSceneView;
#endif
            RestoreAll();
        }

        private void LateUpdate()
        {
            if (entries.Count == 0)
            {
                return;
            }

            using (StepMarker.Auto())
            {
                Step();
            }
        }

        private void OnDestroy()
        {
            if (runner == this)
            {
                runner = null;
            }
        }

#if UNITY_EDITOR
        // A Scene view that draws counts as a view, so a developer who looks around in it sees
        // every shadow; one that does not draw, such as behind the Game view's tab, does not.
        private void NoteSceneView(ScriptableRenderContext context, Camera camera)
        {
            if (camera == null || camera.cameraType != CameraType.SceneView)
            {
                return;
            }

            var now = Time.realtimeSinceStartup;
            var at = sceneCameras.IndexOf(camera);
            if (at < 0)
            {
                sceneCameras.Add(camera);
                sceneCameraTimes.Add(now);
            }
            else
            {
                sceneCameraTimes[at] = now;
            }
        }
#endif

        // Renderers by reference, so a destroyed one is still found.
        private sealed class SameRenderer : IEqualityComparer<Renderer>
        {
            public bool Equals(Renderer left, Renderer right)
            {
                return ReferenceEquals(left, right);
            }

            public int GetHashCode(Renderer renderer)
            {
                return RuntimeHelpers.GetHashCode(renderer);
            }
        }
    }
}
