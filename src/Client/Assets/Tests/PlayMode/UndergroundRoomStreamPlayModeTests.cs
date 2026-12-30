using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Mmorpg.Client.Core;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Mmorpg.Client.Tests.PlayMode
{
    public sealed class UndergroundRoomStreamPlayModeTests
    {
        [UnityTest]
        [Timeout(60000)]
        public IEnumerator OnlyTheRequestedRoomIsActiveUntilThePlayerReturnsToTheSurface()
        {
            var owner = new GameObject("Room stream test");
            RoomCutaway current = null;
            var bindings = new List<string>();
            var failure = string.Empty;
            using var stream = new UndergroundRoomStream(owner.transform, room =>
            {
                current = room;
                bindings.Add(room == null ? "surface" : room.name);
            }, error => failure = error);

            try
            {
                stream.Show(null, null, 0f);
                Assert.That(stream.IsReady, Is.True);
                Assert.That(owner.transform.childCount, Is.Zero);
                foreach (var name in new[] { "MeadowRift", "KeepCellarUpper" })
                {
                    var previous = current;
                    var address = "UndergroundRooms/DevelopmentWorld2/" + name;
                    do
                    {
                        stream.Show(address, null, Time.unscaledDeltaTime);
                        Assert.That(failure, Is.Empty);
                        Assert.That(previous == null || !previous.gameObject.activeInHierarchy, Is.True);
                        yield return null;
                    }
                    while (!stream.IsReady);

                    Assert.That(current, Is.Not.Null);
                    Assert.That(current.name, Does.StartWith(name));
                    Assert.That(current.GetComponentsInChildren<WaterBody>().Length, Is.EqualTo(name == "MeadowRift" ? 5 : 0));
                    Assert.That(owner.GetComponentsInChildren<RoomCutaway>(true), Is.EqualTo(new[] { current }));
                    stream.Show(address, null, 0f);
                    Assert.That(stream.IsReady, Is.True);
                }

                stream.Show(null, null, 0f);
                Assert.That(current, Is.Null);
                Assert.That(owner.GetComponentsInChildren<RoomCutaway>(), Is.Empty);
                yield return null;
                Assert.That(owner.transform.childCount, Is.Zero);
                Assert.That(bindings, Has.Count.EqualTo(4));
            }
            finally
            {
                Object.Destroy(owner);
            }
        }

        [Test]
        public void ANewRequestReleasesTheOldLoadAndATimeoutFailsOnce()
        {
            var loads = new List<Pending>();
            var failures = new List<string>();
            bool Start(string address, out IAssetLoad load, out string error)
            {
                var pending = new Pending();
                loads.Add(pending);
                load = pending;
                error = null;
                return true;
            }

            using var stream = new UndergroundRoomStream(null, _ => Assert.Fail("bound before ready"), failures.Add, Start);
            stream.Show("first", null, 1f);
            stream.Show("first", null, 1f);
            Assert.That(loads, Has.Count.EqualTo(1));
            Assert.That(stream.IsReady, Is.False);
            stream.Show("second", null, 1f);
            Assert.That(loads[0].Releases, Is.EqualTo(1));
            Assert.That(loads[1].Releases, Is.Zero);
            stream.Show("second", null, 31f);
            stream.Show("second", null, 31f);
            Assert.That(failures, Has.Count.EqualTo(1));
            Assert.That(failures[0], Does.Contain("second"));
            Assert.That(loads[1].Releases, Is.EqualTo(1));
            Assert.That(stream.IsReady, Is.False);
        }

        [UnityTest]
        [Timeout(10000)]
        public IEnumerator ReturningToTheSurfaceDiscardsAnUnfinishedClone()
        {
            var owner = new GameObject("Room stream test");
            var source = new GameObject("Pending room");
            source.AddComponent<RoomCutaway>().Configure(new[] { Vector2.zero, Vector2.up, Vector2.right }, null);
            var pending = new Pending { Result = source };
            bool Start(string address, out IAssetLoad load, out string error)
            {
                load = pending;
                error = null;
                return true;
            }

            var failure = string.Empty;
            RoomCutaway current = null;
            using var stream = new UndergroundRoomStream(owner.transform, room => current = room, error => failure = error, Start);
            try
            {
                stream.Show("first", null, 0f);
                stream.Show(null, null, 0f);
                Assert.That(stream.IsReady, Is.True);
                while (pending.Releases == 0 || owner.transform.childCount > 0)
                {
                    yield return null;
                }

                Assert.That(current, Is.Null);
                Assert.That(failure, Is.Empty);
                Assert.That(pending.Releases, Is.EqualTo(1));
            }
            finally
            {
                Object.Destroy(owner);
                Object.Destroy(source);
            }
        }

        [UnityTest]
        [Timeout(10000)]
        public IEnumerator TheRoomAheadWaitsInactiveAndOpensInTheSameFrame()
        {
            var owner = new GameObject("Room stream test");
            var sources = new Dictionary<string, Pending>();
            foreach (var name in new[] { "upper", "lower" })
            {
                var source = new GameObject(name);
                source.AddComponent<RoomCutaway>().Configure(new[] { Vector2.zero, Vector2.up, Vector2.right }, null);
                sources[name] = new Pending { Result = source };
            }

            var starts = new List<string>();
            bool Start(string address, out IAssetLoad load, out string error)
            {
                starts.Add(address);
                load = sources[address];
                error = null;
                return true;
            }

            var failure = string.Empty;
            RoomCutaway current = null;
            using var stream = new UndergroundRoomStream(owner.transform, room => current = room, error => failure = error, Start);
            RoomCutaway[] Clones() => owner.GetComponentsInChildren<RoomCutaway>(true);
            try
            {
                while (Clones().Length == 0)
                {
                    stream.Show(null, "upper", 0f);
                    Assert.That(stream.IsReady, Is.True, "nobody waits for a room that is only near");
                    yield return null;
                }

                stream.Show(null, "upper", 0f);
                Assert.That(stream.Ahead, Is.EqualTo("upper"));
                Assert.That(current, Is.Null);
                Assert.That(Clones()[0].gameObject.activeInHierarchy, Is.False);

                stream.Show("upper", "lower", 0f);
                Assert.That(stream.IsReady, Is.True, "the room was ready before it was entered");
                Assert.That(current.gameObject.activeInHierarchy, Is.True);
                Assert.That(stream.Ahead, Is.EqualTo("lower"));
                while (Clones().Length == 1)
                {
                    yield return null;
                    stream.Show("upper", "lower", 0f);
                }

                var upper = current;
                stream.Show("upper", "lower", 0f);
                stream.Show("lower", "upper", 0f);
                Assert.That(stream.IsReady, Is.True);
                Assert.That(current, Is.Not.SameAs(upper));
                Assert.That(upper.gameObject.activeInHierarchy, Is.False, "the room left behind waits in its turn");
                stream.Show("upper", "lower", 0f);
                Assert.That(current, Is.SameAs(upper));
                Assert.That(starts, Is.EqualTo(new[] { "upper", "lower" }));
                Assert.That(sources["upper"].Releases + sources["lower"].Releases, Is.Zero);

                stream.Show(null, "upper", 0f);
                Assert.That(current, Is.Null);
                Assert.That(sources["lower"].Releases, Is.EqualTo(1));
                stream.Show(null, null, 0f);
                Assert.That(sources["upper"].Releases, Is.EqualTo(1));
                yield return null;
                Assert.That(owner.transform.childCount, Is.Zero);
                Assert.That(failure, Is.Empty);
            }
            finally
            {
                Object.Destroy(owner);
                foreach (var source in sources.Values)
                {
                    Object.Destroy(source.Result);
                }
            }
        }

        [Test]
        public void ARoomAheadComesAfterTheEnteredOneAndMayFail()
        {
            var starts = new List<string>();
            var failures = new List<string>();
            var entered = new Pending();
            bool Start(string address, out IAssetLoad load, out string error)
            {
                starts.Add(address);
                load = address == "entered" ? entered : null;
                error = address + " is missing";
                return load != null;
            }

            using (var stream = new UndergroundRoomStream(null, _ => { }, failures.Add, Start))
            {
                stream.Show("entered", "broken", 1f);
                stream.Show("entered", "broken", 1f);
                Assert.That(starts, Is.EqualTo(new[] { "entered" }), "the room the player stands in comes first");
            }

            starts.Clear();
            using (var stream = new UndergroundRoomStream(null, _ => { }, failures.Add, Start))
            {
                LogAssert.Expect(LogType.Warning, new Regex("Could not prepare underground room 'broken'"));
                stream.Show(null, "broken", 1f);
                stream.Show(null, "broken", 40f);
                Assert.That(starts, Is.EqualTo(new[] { "broken" }), "it is not tried every frame");
                Assert.That(stream.IsReady, Is.True);
                Assert.That(failures, Is.Empty);

                stream.Show("broken", null, 1f);
                Assert.That(starts, Has.Count.EqualTo(2), "walking in tries again");
                Assert.That(failures, Has.Count.EqualTo(1));
                Assert.That(stream.IsReady, Is.False);
            }
        }

        private sealed class Pending : IAssetLoad
        {
            public int Releases { get; private set; }

            public bool IsDone => Result != null;

            public Object Result { get; set; }

            public string Error => null;

            public void Release()
            {
                Releases++;
            }
        }
    }
}
