using System.Collections.Generic;
using Mmorpg.Client.Gameplay;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mmorpg.Client.Tests.EditMode
{
    // How BodyShadowScheduler lets a body cast the sun's shadow only while that shadow can reach a
    // view; see docs/UNITY_CLIENT_ARCHITECTURE.md, Crowd Performance.
    public sealed class BodyShadowSchedulerTests
    {
        // A light from the side of +x that falls at 45 degrees, so a shadow reaches 8 m toward -x.
        private static readonly Vector3 FromTheRight = new Vector3(-1f, -1f, 0f).normalized;

        private readonly List<GameObject> objects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            BodyShadowScheduler.Active = true;
            foreach (var created in objects)
            {
                if (created != null)
                {
                    Object.DestroyImmediate(created);
                }
            }

            objects.Clear();
        }

        [Test]
        public void ABodyInViewCasts()
        {
            var planes = PlanesOf(CameraAt(Vector3.up * 1.6f, Vector3.forward));

            Assert.That(BodyShadowScheduler.ShadowReachesView(BodyAt(0f, 20f), FromTheRight, planes), Is.True);
        }

        // At 20 m the view's edge lies 11.5 m to the side; a body 17 m to the side is out of view,
        // and its shadow, 8 m toward the view, falls into it.
        [Test]
        public void ABodyJustOutsideOnTheSideTheLightComesFromCasts()
        {
            var planes = PlanesOf(CameraAt(Vector3.up * 1.6f, Vector3.forward));
            var body = BodyAt(19f, 20f);

            Assert.That(GeometryUtility.TestPlanesAABB(planes[0], body), Is.False, "the body itself is out of view");
            Assert.That(BodyShadowScheduler.ShadowReachesView(body, FromTheRight, planes), Is.True);
        }

        [Test]
        public void ABodyOutsideOnTheSideTheLightGoesToDoesNotCast()
        {
            var planes = PlanesOf(CameraAt(Vector3.up * 1.6f, Vector3.forward));

            Assert.That(BodyShadowScheduler.ShadowReachesView(BodyAt(-19f, 20f), FromTheRight, planes), Is.False);
        }

        [Test]
        public void ABodyFarBehindTheCameraDoesNotCast()
        {
            var planes = PlanesOf(CameraAt(Vector3.up * 1.6f, Vector3.forward));

            // Even a light along the view reaches no farther than LongestReach.
            var along = new Vector3(0f, -0.1f, 1f).normalized;
            Assert.That(BodyShadowScheduler.ShadowReachesView(BodyAt(0f, -60f), FromTheRight, planes), Is.False);
            Assert.That(BodyShadowScheduler.ShadowReachesView(BodyAt(0f, -60f), along, planes), Is.False);
            Assert.That(BodyShadowScheduler.ShadowReachesView(BodyAt(0f, -30f), along, planes), Is.True,
                "a low light along the view brings a shadow 30 m behind into it");
        }

        [Test]
        public void WithoutAViewNoShadowReachesOne()
        {
            Assert.That(BodyShadowScheduler.ShadowReachesView(BodyAt(0f, 0f), FromTheRight, new List<Plane[]>()), Is.False);
        }

        [Test]
        public void AHigherSunGivesAShorterReachAndNoReachExceedsTheLongest()
        {
            var high = BodyShadowScheduler.Reach(Quaternion.Euler(70f, 0f, 0f) * Vector3.forward);
            var low = BodyShadowScheduler.Reach(Quaternion.Euler(30f, 0f, 0f) * Vector3.forward);

            Assert.That(BodyShadowScheduler.ShadowDrop, Is.EqualTo(8f));
            Assert.That(BodyShadowScheduler.LongestReach, Is.EqualTo(40f));
            Assert.That(BodyShadowScheduler.Reach(Vector3.down), Is.EqualTo(BodyShadowScheduler.ShadowDrop).Within(1e-4f));
            Assert.That(high, Is.LessThan(low));
            Assert.That(low, Is.EqualTo(16f).Within(1e-3f), "8 m down at 30 degrees");
            Assert.That(BodyShadowScheduler.Reach(Quaternion.Euler(5f, 0f, 0f) * Vector3.forward),
                Is.EqualTo(BodyShadowScheduler.LongestReach), "a low sun");
            Assert.That(BodyShadowScheduler.Reach(Vector3.forward), Is.EqualTo(BodyShadowScheduler.LongestReach),
                "a level light");
            Assert.That(BodyShadowScheduler.Reach(Vector3.up), Is.EqualTo(BodyShadowScheduler.LongestReach),
                "a light that points up");
            for (var angle = -90f; angle <= 90f; angle += 1f)
            {
                Assert.That(BodyShadowScheduler.Reach(Quaternion.Euler(angle, 0f, 0f) * Vector3.forward),
                    Is.LessThanOrEqualTo(BodyShadowScheduler.LongestReach));
            }
        }

        // A large creature's box encloses all of its renderers, padded, relative to its root.
        [Test]
        public void ACreaturesBoxEnclosesItsRenderersPadded()
        {
            var root = Hidden("Creature");
            root.transform.position = new Vector3(10f, 0f, 5f);
            var body = Primitive(PrimitiveType.Cube, root);
            body.transform.localPosition = new Vector3(0f, 1f, 0f);
            body.transform.localScale = new Vector3(6f, 2f, 6f);

            var found = BodyShadowScheduler.CreatureBox(root.transform, new[] { body.GetComponent<Renderer>() }, out var box);

            Assert.That(found, Is.True);
            Assert.That(Vector3.Distance(box.center, new Vector3(0f, 1f, 0f)), Is.LessThan(1e-4f));
            var padded = 2f * BodyShadowScheduler.CreaturePadding;
            Assert.That(Vector3.Distance(box.size, new Vector3(6f + padded, 2f + padded, 6f + padded)), Is.LessThan(1e-4f));
        }

        [Test]
        public void TheSchedulerTurnsTheShadowOffWhenTheCameraTurnsAwayAndBackWhenItTurnsBack()
        {
            var scheduler = SchedulerWith(out var views, out _);
            var camera = CameraAt(Vector3.up * 1.6f, Vector3.forward);
            views.Add(camera);
            var renderer = RendererAt(new Vector3(0f, 0f, 20f), ShadowCastingMode.TwoSided);
            scheduler.Enter(renderer.transform.parent, renderer);

            scheduler.Step();
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.TwoSided));

            camera.transform.rotation = Quaternion.LookRotation(Vector3.back);
            scheduler.Step();
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));

            camera.transform.rotation = Quaternion.LookRotation(Vector3.forward);
            scheduler.Step();
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.TwoSided), "its own mode again");
        }

        [Test]
        public void RemovingARendererGivesItsModeBack()
        {
            var scheduler = SchedulerWith(out var views, out _);
            views.Add(CameraAt(Vector3.up * 1.6f, Vector3.back));
            var renderer = RendererAt(new Vector3(0f, 0f, 20f), ShadowCastingMode.On);
            scheduler.Enter(renderer.transform.parent, renderer);
            scheduler.Step();
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));

            scheduler.Leave(renderer);

            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On));
            scheduler.Step();
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On), "no longer touched");
        }

        [Test]
        public void RemovingABodyGivesEachOfItsRenderersItsModeBack()
        {
            var scheduler = SchedulerWith(out var views, out _);
            views.Add(CameraAt(Vector3.up * 1.6f, Vector3.back));
            var root = Hidden("Creature");
            root.transform.position = new Vector3(0f, 0f, 20f);
            var first = Primitive(PrimitiveType.Cube, root).GetComponent<Renderer>();
            var second = Primitive(PrimitiveType.Sphere, root).GetComponent<Renderer>();
            scheduler.EnterCreature(root.transform);
            scheduler.Step();
            Assert.That(first.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));
            Assert.That(second.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));

            scheduler.LeaveBody(root.transform);

            Assert.That(first.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On));
            Assert.That(second.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On));
        }

        [Test]
        public void SwitchingTheRuleOffGivesEveryModeBack()
        {
            var scheduler = SchedulerWith(out var views, out _);
            views.Add(CameraAt(Vector3.up * 1.6f, Vector3.back));
            var renderer = RendererAt(new Vector3(0f, 0f, 20f), ShadowCastingMode.On);
            scheduler.Enter(renderer.transform.parent, renderer);
            scheduler.Step();
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));

            BodyShadowScheduler.Active = false;
            scheduler.Step();
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On));

            BodyShadowScheduler.Active = true;
            scheduler.Step();
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));
        }

        [Test]
        public void WithoutASunOrAViewEveryBodyCastsAsItRegistered()
        {
            var scheduler = SchedulerWith(out var views, out var sun);
            views.Add(CameraAt(Vector3.up * 1.6f, Vector3.back));
            var renderer = RendererAt(new Vector3(0f, 0f, 20f), ShadowCastingMode.On);
            scheduler.Enter(renderer.transform.parent, renderer);
            scheduler.Step();
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));

            scheduler.FindSun = () => null;
            scheduler.Step();
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On), "without a sun");

            scheduler.FindSun = () => sun;
            scheduler.Step();
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));

            views.Clear();
            scheduler.Step();
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On), "without a view");
        }

        [Test]
        public void ARendererThatRegisteredWithoutAShadowIsNeverTouched()
        {
            var scheduler = SchedulerWith(out var views, out _);
            var camera = CameraAt(Vector3.up * 1.6f, Vector3.forward);
            views.Add(camera);
            var renderer = RendererAt(new Vector3(0f, 0f, 20f), ShadowCastingMode.Off);
            scheduler.Enter(renderer.transform.parent, renderer);
            scheduler.Step();
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));

            // Given a shadow by someone else, it keeps it also out of view.
            renderer.shadowCastingMode = ShadowCastingMode.On;
            camera.transform.rotation = Quaternion.LookRotation(Vector3.back);
            scheduler.Step();
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On));
        }

        // A scheduler that follows the given views and a sun that falls from the side of +x.
        private BodyShadowScheduler SchedulerWith(out List<Camera> views, out Light sun)
        {
            var scheduler = Hidden("BodyShadowScheduler").AddComponent<BodyShadowScheduler>();
            var cameras = new List<Camera>();
            views = cameras;
            var light = Hidden("Sun").AddComponent<Light>();
            light.type = LightType.Directional;
            light.shadows = LightShadows.Soft;
            light.transform.rotation = Quaternion.LookRotation(FromTheRight);
            sun = light;
            scheduler.CollectViews = into =>
            {
                into.Clear();
                into.AddRange(cameras);
            };
            scheduler.FindSun = () => light;
            return scheduler;
        }

        private Camera CameraAt(Vector3 position, Vector3 forward)
        {
            var camera = Hidden("View").AddComponent<Camera>();
            camera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(forward));
            camera.fieldOfView = 60f;
            camera.aspect = 1f;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 500f;
            return camera;
        }

        // A renderer below a body at the position, which casts with the mode.
        private Renderer RendererAt(Vector3 position, ShadowCastingMode mode)
        {
            var body = Hidden("Body");
            body.transform.position = position;
            var drawn = Primitive(PrimitiveType.Capsule, body);
            var renderer = drawn.GetComponent<Renderer>();
            renderer.shadowCastingMode = mode;
            return renderer;
        }

        // The view cube of a body standing at x and z.
        private Bounds BodyAt(float x, float z)
        {
            var body = Hidden("Body");
            body.transform.position = new Vector3(x, 0f, z);
            return ClothChainScheduler.ViewBounds(body.transform);
        }

        private static List<Plane[]> PlanesOf(Camera camera)
        {
            return new List<Plane[]> { GeometryUtility.CalculateFrustumPlanes(camera) };
        }

        private static GameObject Primitive(PrimitiveType type, GameObject parent)
        {
            var created = GameObject.CreatePrimitive(type);
            created.hideFlags = HideFlags.HideAndDontSave;
            created.transform.SetParent(parent.transform, false);
            return created;
        }

        private GameObject Hidden(string name)
        {
            var created = new GameObject("BodyShadowSchedulerTests " + name) { hideFlags = HideFlags.HideAndDontSave };
            objects.Add(created);
            return created;
        }
    }
}
