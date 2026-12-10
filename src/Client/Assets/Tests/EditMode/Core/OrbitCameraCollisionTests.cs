using System.Collections.Generic;
using System.Reflection;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The orbit camera's collision: a world barrier between the character and the camera pulls
    // the camera in front of it, and a small thing marked CameraPassable does not. The Editor
    // sends no Unity messages outside Play Mode, so the tests send Awake and LateUpdate, the
    // camera's real update path. Everything stands far from the origin, away from any open scene.
    public sealed class OrbitCameraCollisionTests
    {
        private const float WantedDistance = 12f;

        private static readonly Vector3 Focus = new Vector3(5000f, 5000f, 5000f);

        private readonly List<GameObject> objects = new List<GameObject>();
        private OrbitCameraController orbit;
        private Vector3 direction;

        [SetUp]
        public void SetUp()
        {
            var focus = Create("OrbitFocus");
            focus.transform.position = Focus;
            var cameraObject = Create("OrbitCamera", typeof(Camera));
            orbit = cameraObject.AddComponent<OrbitCameraController>();
            Send(orbit, "Awake");
            orbit.SetTarget(focus.transform, null);
            direction = Quaternion.Euler(orbit.Pitch, orbit.Yaw, 0f) * Vector3.back;
            Assert.That(orbit.ZoomDistance, Is.EqualTo(WantedDistance));
        }

        [TearDown]
        public void TearDown()
        {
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
        public void AnUnmarkedBoxPullsTheCameraInFrontOfIt()
        {
            Box("Barrier", 6f);

            Assert.That(CameraDistance(), Is.InRange(4.5f, 5.6f));
        }

        [Test]
        public void TheCameraPassesAMarkedBox()
        {
            Box("Thing", 6f).AddComponent<CameraPassable>();

            Assert.That(CameraDistance(), Is.EqualTo(WantedDistance).Within(0.001f));
        }

        [Test]
        public void TheCameraPassesABoxBelowAMarkedThing()
        {
            var thing = Create("MarkedThing");
            thing.AddComponent<CameraPassable>();
            Box("Part", 6f).transform.SetParent(thing.transform, true);

            Assert.That(CameraDistance(), Is.EqualTo(WantedDistance).Within(0.001f));
        }

        [Test]
        public void TheCameraStopsAtABarrierBehindAMarkedThing()
        {
            Box("Thing", 4f).AddComponent<CameraPassable>();
            Box("Barrier", 8f);

            Assert.That(CameraDistance(), Is.InRange(6.5f, 7.6f));
        }

        // More marked things than the camera's first hit buffer holds must not hide the barrier
        // behind them from the cast.
        [Test]
        public void TheCameraStopsAtABarrierBehindMoreMarkedThingsThanItsHitBufferHolds()
        {
            for (var index = 0; index < 40; index++)
            {
                Box("Thing" + index, 2f + (index * 0.1f)).AddComponent<CameraPassable>();
            }

            Box("Barrier", 8f);

            Assert.That(CameraDistance(), Is.InRange(6.5f, 7.6f));
        }

        [Test]
        public void WithoutCollisionTheCameraPassesEverything()
        {
            Box("Barrier", 6f);
            orbit.CollisionEnabled = false;

            Assert.That(CameraDistance(), Is.EqualTo(WantedDistance).Within(0.001f));
        }

        // Runs one camera frame and returns the camera's distance from the focus.
        private float CameraDistance()
        {
            Physics.SyncTransforms();
            Send(orbit, "LateUpdate");
            return Vector3.Distance(orbit.transform.position, Focus);
        }

        // A 1 m cube with a box collider on the camera's line, its center at the distance from the
        // focus.
        private GameObject Box(string name, float distance)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.position = Focus + (direction * distance);
            objects.Add(box);
            return box;
        }

        private GameObject Create(string name, params System.Type[] components)
        {
            var created = new GameObject(name, components);
            objects.Add(created);
            return created;
        }

        private static void Send(Component component, string message)
        {
            component.GetType()
                .GetMethod(message, BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(component, null);
        }
    }
}
