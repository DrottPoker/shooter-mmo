using System.Collections.Generic;
using Mmorpg.Client.Cloth;
using Unity.Profiling;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // Lays the cloth of every body in play once a frame, after the camera moved, from its view: one
    // ClothWorld holds every dressed body, and its Burst jobs lay every body the camera sees within
    // ClothChainSolver.FarDistance in its target pose, and swing the cloth of the bodies largest on
    // the screen on it with springs, as many as the budget holds. A body beyond rests, and a body
    // the camera does not see keeps its pose, so a crowd costs no more than the bodies in view. The
    // camera is the main view, the local player's camera that the World scene gives it; the
    // enabled views besides it, such as the Equipment window's character preview, count too: a
    // body is measured from the camera it looks largest in. The scheduler puts itself in play with
    // the first solver and owns the world. See docs/EQUIPMENT_VISUALS_DESIGN.md.
    [DefaultExecutionOrder(PresentationExecutionOrder.Cloth)]
    public sealed class ClothChainScheduler : MonoBehaviour
    {
        // The camera sees a body while this cube around it, centred ViewCentreHeight above its feet,
        // lies in its view: wide enough for a cloak swinging and for a body lying dead.
        public const float ViewHalfSize = 2f;
        public const float ViewCentreHeight = 1f;

        // About this many bodies have springs, a robe and a cloak counting two.
        public const int SpringBudget = 48;

        // A body with springs keeps them against a body up to this much larger on the screen, so no
        // body flickers between the levels.
        public const float SpringHysteresis = 1.25f;

        // The height of a body of scale 1 that its size on the screen is measured by, in meters.
        public const float BodyHeight = 2f;

        private static readonly List<ClothChainSolver> Solvers = new List<ClothChainSolver>();
        private static readonly List<Camera> Views = new List<Camera>();
        private static readonly ProfilerMarker StepMarker = new ProfilerMarker("ClothChainScheduler.Step");
        private static ClothChainScheduler runner;
        private static Camera mainView;

        // The cameras of this frame, the main camera first, and the planes of each one's view.
        private readonly List<Camera> cameras = new List<Camera>();
        private readonly List<Plane[]> cameraPlanes = new List<Plane[]>();
        private readonly List<View> views = new List<View>();
        private readonly List<Body> bodies = new List<Body>();
        private readonly List<int> order = new List<int>();
        private ClothWorld world;

        // How many bodies' springs a frame gives, a robe and a cloak counting two: SpringBudget,
        // unless changed, as for a measurement.
        public static int Budget { get; set; } = SpringBudget;

        // The world of every body in play.
        internal static ClothWorld World
        {
            get
            {
                if (runner == null)
                {
                    var host = new GameObject(nameof(ClothChainScheduler));
                    DontDestroyOnLoad(host);
                    runner = host.AddComponent<ClothChainScheduler>();
                }

                return runner.world ??= new ClothWorld(ClothChainSolver.Layout);
            }
        }

        // Grows the world at once for this many bodies with cloth more than it holds, as before the
        // bodies of the players in view at an entry come; true when it grew.
        internal static bool Reserve(int moreBodies)
        {
            var world = World;
            return world.Reserve(world.Count + moreBodies);
        }

        // A body in the plan of a frame: how far it is from the camera, whether the camera sees it,
        // its share of the screen's height, what its springs cost of the budget, whether it had them
        // last frame, and the detail it moves with.
        public struct Body
        {
            public Body(float distance, bool inView, float screenSize = 0f, int cost = 1, bool springing = false)
            {
                Distance = distance;
                InView = inView;
                ScreenSize = screenSize;
                Cost = cost;
                Springing = springing;
                Detail = ClothDetail.Rest;
            }

            public float Distance { get; }

            public bool InView { get; }

            public float ScreenSize { get; }

            public int Cost { get; }

            public bool Springing { get; }

            public ClothDetail Detail { get; internal set; }

            // How the body ranks for springs: by its size on the screen, larger while it has them.
            public float Rank => ScreenSize * (Springing ? SpringHysteresis : 1f);
        }

        // Gives every body its detail for this frame: out of view it keeps its pose, beyond the far
        // distance it rests, the largest on the screen have springs as far as the budget holds, and
        // every other body is laid in its target pose.
        public static void Plan(List<Body> plan, int budget = SpringBudget)
        {
            Plan(plan, budget, new List<int>());
        }

        // The same, ordering in a list it is given, so a frame allocates nothing.
        public static void Plan(List<Body> plan, int budget, List<int> order)
        {
            order.Clear();
            for (var index = 0; index < plan.Count; index++)
            {
                var body = plan[index];
                body.Detail = !body.InView ? ClothDetail.Hidden : ClothChainSolver.DetailAt(body.Distance);
                if (body.Detail == ClothDetail.Spring && body.Cost > 0)
                {
                    body.Detail = ClothDetail.Pose;
                    if (body.Cost <= budget)
                    {
                        order.Add(index);
                    }
                }

                plan[index] = body;
            }

            // Heapify once. Only rank enough bodies to fill the spring budget.
            for (var parent = order.Count / 2 - 1; parent >= 0; parent--)
            {
                SiftDown(plan, order, parent);
            }

            while (budget > 0 && order.Count > 0)
            {
                var index = order[0];
                var body = plan[index];
                if (body.Cost <= budget)
                {
                    budget -= body.Cost;
                    body.Detail = ClothDetail.Spring;
                    plan[index] = body;
                }

                order[0] = order[order.Count - 1];
                order.RemoveAt(order.Count - 1);
                if (order.Count > 0)
                {
                    SiftDown(plan, order, 0);
                }
            }
        }

        private static void SiftDown(List<Body> plan, List<int> order, int parent)
        {
            var index = order[parent];
            for (var child = parent * 2 + 1; child < order.Count; child = parent * 2 + 1)
            {
                if (child + 1 < order.Count && Higher(plan, order[child + 1], order[child]))
                {
                    child++;
                }

                if (!Higher(plan, order[child], index))
                {
                    break;
                }

                order[parent] = order[child];
                parent = child;
            }

            order[parent] = index;
        }

        private static bool Higher(List<Body> plan, int left, int right)
        {
            var a = plan[left].Rank;
            var b = plan[right].Rank;
            return a > b || (a == b && left < right);
        }

        internal static void Register(ClothChainSolver solver)
        {
            if (!Solvers.Contains(solver))
            {
                Solvers.Add(solver);
            }
        }

        internal static void Unregister(ClothChainSolver solver)
        {
            Solvers.Remove(solver);
        }

        // The camera that renders the game, which measures first, as long as it is enabled; null
        // until the World scene gives the player camera.
        public static Camera MainView
        {
            get { return mainView; }
        }

        // The World scene gives the camera of its local player, which renders the game.
        public static void UseMainView(Camera camera)
        {
            mainView = camera;
        }

        // The camera is gone, such as with its local player; another main view stays.
        public static void ForgetMainView(Camera camera)
        {
            if (mainView == camera)
            {
                mainView = null;
            }
        }

        // A camera besides the main view whose view counts while it is enabled.
        public static void AddView(Camera camera)
        {
            if (camera != null && !Views.Contains(camera))
            {
                Views.Add(camera);
            }
        }

        public static void RemoveView(Camera camera)
        {
            Views.Remove(camera);
        }

        // Play without a domain reload keeps statics; the solvers and views of the last play are
        // gone.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Solvers.Clear();
            Views.Clear();
            runner = null;
            mainView = null;
            Budget = SpringBudget;
        }

        private void LateUpdate()
        {
            if (world == null)
            {
                return;
            }

            using (StepMarker.Auto())
            {
                Step();
            }
        }

        private void Step()
        {
            var main = mainView != null && mainView.isActiveAndEnabled ? mainView : null;
            CollectCameras();
            var eye = main != null ? main.transform.position : Vector3.zero;
            bodies.Clear();
            foreach (var solver in Solvers)
            {
                var ours = solver != null && solver.IsActive && solver.World == world;
                var inView = false;
                var size = 0f;
                var distance = 0f;
                if (ours)
                {
                    Measure(solver.transform, eye, views, out inView, out distance, out size);
                }

                bodies.Add(new Body(distance, inView, size, ours ? solver.SpringCost : 0,
                    ours && solver.CurrentDetail == ClothDetail.Spring));
            }

            Plan(bodies, Budget, order);
            for (var index = 0; index < Solvers.Count; index++)
            {
                var solver = Solvers[index];
                if (solver != null && solver.IsActive && solver.World == world)
                {
                    solver.ChooseDetail(bodies[index].Detail);
                }
            }

            world.Step(Time.deltaTime);
        }

        // Capture the camera once per frame, outside the body loop.
        public readonly struct View
        {
            public readonly Vector3 Position;
            public readonly Plane[] Planes;
            private readonly bool orthographic;
            private readonly float halfHeight;

            public View(Camera camera, Plane[] planes)
            {
                Position = camera.transform.position;
                Planes = planes;
                orthographic = camera.orthographic;
                halfHeight = orthographic ? camera.orthographicSize : Mathf.Tan(0.5f * camera.fieldOfView * Mathf.Deg2Rad);
            }

            public float HeightAt(float distance)
            {
                return orthographic ? 2f * halfHeight : 2f * Mathf.Max(distance, 0.1f) * halfHeight;
            }
        }

        // Whether any of the cameras sees the body, and its distance from and share of the view
        // height of the camera it looks largest in; a body no camera sees is measured from the eye.
        public static void Measure(
            Transform body,
            Vector3 eye,
            List<View> views,
            out bool inView,
            out float distance,
            out float screenSize)
        {
            inView = false;
            screenSize = 0f;
            var position = body.position;
            distance = Vector3.Distance(position, eye);
            var scale = ClothChainSolver.LargestScale(body.lossyScale);
            var bounds = ViewBounds(position, body.up, scale);
            foreach (var view in views)
            {
                if (!GeometryUtility.TestPlanesAABB(view.Planes, bounds))
                {
                    continue;
                }

                var cameraDistance = Vector3.Distance(position, view.Position);
                var size = BodyHeight * scale / view.HeightAt(cameraDistance);
                if (!inView || size > screenSize)
                {
                    inView = true;
                    screenSize = size;
                    distance = cameraDistance;
                }
            }
        }

        // The cameras the cloth is laid for in this frame: the main view first, as long as it is
        // enabled, and the enabled views besides it. The eyelids blink for the same cameras.
        internal static void CollectViews(List<Camera> into)
        {
            into.Clear();
            var main = mainView != null && mainView.isActiveAndEnabled ? mainView : null;
            if (main != null)
            {
                into.Add(main);
            }

            for (var index = Views.Count - 1; index >= 0; index--)
            {
                var view = Views[index];
                if (view == null)
                {
                    Views.RemoveAt(index);
                }
                else if (view != main && view.isActiveAndEnabled)
                {
                    into.Add(view);
                }
            }
        }

        // The cameras of this frame, each with the planes of its view, reusing the plane arrays, so
        // a frame allocates nothing.
        private void CollectCameras()
        {
            CollectViews(cameras);
            views.Clear();
            while (cameraPlanes.Count < cameras.Count)
            {
                cameraPlanes.Add(new Plane[6]);
            }

            for (var index = 0; index < cameras.Count; index++)
            {
                GeometryUtility.CalculateFrustumPlanes(cameras[index], cameraPlanes[index]);
                views.Add(new View(cameras[index], cameraPlanes[index]));
            }
        }

        private void OnDestroy()
        {
            world?.Dispose();
            world = null;
            if (runner == this)
            {
                runner = null;
            }
        }

        // The cube the camera must see for a body, scaled with it.
        public static Bounds ViewBounds(Transform body)
        {
            var scale = ClothChainSolver.LargestScale(body.lossyScale);
            return ViewBounds(body.position, body.up, scale);
        }

        private static Bounds ViewBounds(Vector3 position, Vector3 up, float scale)
        {
            return new Bounds(position + up * (ViewCentreHeight * scale), Vector3.one * (2f * ViewHalfSize * scale));
        }
    }
}
