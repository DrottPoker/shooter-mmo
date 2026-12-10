using System;
using System.Reflection;
using Mmorpg.Client.Items;
using Mmorpg.Client.WorldActors;
using Mmorpg.Client.Worlds;
using Mmorpg.GameProtocol;
using NUnit.Framework;
using UnityEngine;
using static Mmorpg.Client.Tests.EditMode.CorpseProtocolFixtures;

namespace Mmorpg.Client.Tests.EditMode
{
    // The orbit camera passes a corpse: its presentation carries CameraPassable over the collider
    // that still takes the pointer's clicks. The Editor sends no Unity messages outside Play
    // Mode, so the test sends Awake and Start.
    public sealed class CorpseCameraPassTests
    {
        private GameObject host;

        [TearDown]
        public void TearDown()
        {
            if (host != null)
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void TheCameraPassesACorpseThatStillTakesClicks()
        {
            host = new GameObject(nameof(CorpseCameraPassTests));
            var corpses = host.AddComponent<CorpseClientController>();
            corpses.State.UseTexts(FixtureTexts.Corpses());
            var presentation = host.AddComponent<CorpsePresentationController>();
            presentation.Initialize(corpses, null);
            Send(presentation, "Awake");
            Send(presentation, "Start");

            var corpseId = Guid.NewGuid();
            Assert.That(
                corpses.State.ApplyPresenceChunk(new RealtimeCorpsePresenceSnapshotChunk(
                    1, 0, 1, new[] { CreatePresence(corpseId, "Fallen Hero") })),
                Is.EqualTo(CorpseStateApplyResult.Applied));

            var target = host.GetComponentInChildren<CorpseInteractionTarget>();
            Assert.That(target, Is.Not.Null, "the corpse has a presentation");
            var collider = target.GetComponentInChildren<Collider>();
            Assert.That(collider, Is.Not.Null);
            Assert.That(collider.enabled, Is.True);
            Assert.That(collider.isTrigger, Is.False, "a pointer ray hits it");
            Assert.That(collider.GetComponentInParent<CameraPassable>(), Is.Not.Null);
            Assert.That(collider.GetComponentInParent<CorpseInteractionTarget>(), Is.SameAs(target));
        }

        private static void Send(Component component, string message)
        {
            component.GetType()
                .GetMethod(message, BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(component, null);
        }
    }
}
