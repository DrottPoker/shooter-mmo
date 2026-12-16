using System.Collections;
using System.Collections.Generic;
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
                stream.Show(null, 0f);
                Assert.That(stream.IsReady, Is.True);
                Assert.That(owner.transform.childCount, Is.Zero);
                foreach (var name in new[] { "MeadowRift", "KeepCellarUpper" })
                {
                    var previous = current;
                    var address = "UndergroundRooms/DevelopmentWorld2/" + name;
                    do
                    {
                        stream.Show(address, Time.unscaledDeltaTime);
                        Assert.That(failure, Is.Empty);
                        Assert.That(previous == null || !previous.gameObject.activeInHierarchy, Is.True);
                        yield return null;
                    }
                    while (!stream.IsReady);

                    Assert.That(current, Is.Not.Null);
                    Assert.That(current.name, Does.StartWith(name));
                    Assert.That(current.GetComponentsInChildren<WaterBody>().Length, Is.EqualTo(name == "MeadowRift" ? 5 : 0));
                    Assert.That(owner.GetComponentsInChildren<RoomCutaway>(true), Is.EqualTo(new[] { current }));
                    stream.Show(address, 0f);
                    Assert.That(stream.IsReady, Is.True);
                }

                stream.Show(null, 0f);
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
            stream.Show("first", 1f);
            stream.Show("first", 1f);
            Assert.That(loads, Has.Count.EqualTo(1));
            Assert.That(stream.IsReady, Is.False);
            stream.Show("second", 1f);
            Assert.That(loads[0].Releases, Is.EqualTo(1));
            Assert.That(loads[1].Releases, Is.Zero);
            stream.Show("second", 31f);
            stream.Show("second", 31f);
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
                stream.Show("first", 0f);
                stream.Show(null, 0f);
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
