using System;
using System.Collections;
using System.Linq;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static Mmorpg.Client.Tests.PlayMode.ScriptedWorld;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Tests.PlayMode
{
    // Only the local player's character is marked for the silhouette that shows it where something
    // hides it: its combined body when it enters the World and when it changes its body model,
    // which puts in another body, and no other player's. See docs/UNITY_CLIENT_ARCHITECTURE.md,
    // Occluded Character Silhouette.
    public sealed class OccludedSilhouettePlayModeTests
    {
        private WorldSceneContext context;

        // The World scene stays loaded after the test, so its context goes, with the local player
        // and its camera, which would stay the cloth's main view in the tests that follow.
        [UnityTearDown]
        public IEnumerator DestroyTheContext()
        {
            if (context != null)
            {
                Object.Destroy(context.gameObject);
                context = null;
                yield return null;
            }
        }

        [UnityTest]
        [Timeout(60000)]
        public IEnumerator OnlyTheLocalPlayersCombinedBodyIsMarkedAlsoAfterItsModelChanges()
        {
            var looks = new PlayerBodyLookSetting();
            var world = new ScriptedWorld();
            yield return world.Load(null, looks);
            context = world.Context;
            try
            {
                yield return world.Enter();
                var slot = world.Context.LocalPlayer.GetComponentInChildren<PlayerBodySlot>(true);
                Assert.That(slot, Is.Not.Null);
                AssertMarked(slot.Body, true, "the local body at the entry");

                RemotePlayerView remote = null;
                world.Spawn(77, Appearance());
                yield return world.UntilBody(77, view => remote = view);
                var remoteBody = remote.GetComponentInChildren<PlayerBodyAppearance>(true);
                yield return Until(() => remoteBody.CombinedRenderer != null, "the remote body was never combined");
                AssertMarked(remoteBody, false, "a remote body");

                var before = slot.Body;
                var other = slot.Models.Models.First(model => !string.Equals(model.Name, slot.Model.Name, StringComparison.Ordinal));
                looks.Receive(other.Name, looks.Look, false);
                yield return Until(() => slot.Body != before && slot.Body != null && slot.Body.CombinedRenderer != null,
                    "the local body never changed its model");
                Assert.That(slot.Model.Name, Is.EqualTo(other.Name));
                AssertMarked(slot.Body, true, "the local body after its model changed");
                AssertMarked(remoteBody, false, "a remote body after the local model changed");
            }
            finally
            {
                world.Dispose();
            }
        }

        private static void AssertMarked(PlayerBodyAppearance body, bool marked, string what)
        {
            Assert.That(body, Is.Not.Null, what);
            Assert.That(body.CombinedRenderer, Is.Not.Null, what);
            Assert.That(OccludedSilhouette.IsMarked(body.CombinedRenderer), Is.EqualTo(marked), what);
        }
    }
}
