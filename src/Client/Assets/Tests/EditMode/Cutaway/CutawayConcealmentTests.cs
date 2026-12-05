using System;
using System.Collections.Generic;
using System.Reflection;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.WorldActors;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Tests.EditMode
{
    // The characters on a storey that the building cutaway hides: a concealed view draws nothing,
    // also a renderer that arrives later, takes no click, and has no view for the combat
    // presentation, while it stays active; revealed, all of it comes back.
    public sealed class CutawayConcealmentTests
    {
        private const ulong UpperPlayerId = 7;
        private const ulong GroundPlayerId = 8;
        private const ulong MobId = 41;

        private static readonly Vector3 OnTheUpperStorey = new Vector3(1f, CutawayTestBuilding.UpperFloor, 1f);

        private readonly List<Object> created = new List<Object>();
        private CutawayTestBuilding building;
        private WorldCutaway cutaway;
        private WorldSceneContext sceneContext;
        private WorldActorPresentationController actorPresentation;
        private CorpsePresentationController corpsePresentation;
        private CutawayConcealment concealment;
        private CombatantViewLocator locator;
        private RemotePlayerView upperPlayer;
        private RemotePlayerView groundPlayer;
        private MobView mob;
        private WorldActorClientEntry mobEntry;
        private CorpseInteractionTarget corpse;

        [SetUp]
        public void SetUp()
        {
            building = new CutawayTestBuilding();
            cutaway = new WorldCutaway();
            sceneContext = Host("WorldSceneContext").AddComponent<WorldSceneContext>();
            actorPresentation = Host("WorldActorPresentations").AddComponent<WorldActorPresentationController>();
            corpsePresentation = Host("CorpsePresentations").AddComponent<CorpsePresentationController>();
            concealment = Host("CutawayConcealment").AddComponent<CutawayConcealment>();
            concealment.Initialize(cutaway, sceneContext, actorPresentation, corpsePresentation);
            locator = new CombatantViewLocator(null, sceneContext, actorPresentation);

            upperPlayer = RemotePlayer(UpperPlayerId, OnTheUpperStorey);
            groundPlayer = RemotePlayer(GroundPlayerId, new Vector3(1f, 0f, 1f));

            var actors = FixtureTexts.ActorState();
            Assert.That(actors.TryApplySpawn(MobSpawn(MobId), out var error), Is.True, error);
            Assert.That(actors.TryGet(MobId, out mobEntry), Is.True);
            var mobObject = Host("Mob");
            AddBody(mobObject.transform);
            mob = mobObject.AddComponent<MobView>();
            mob.Initialize(mobEntry);
            mob.transform.position = new Vector3(-1f, CutawayTestBuilding.UpperFloor, -1f);
            Field<Dictionary<ulong, WorldActorView>>(actorPresentation, "presentations").Add(MobId, mob);

            var corpseObject = Track(GameObject.CreatePrimitive(PrimitiveType.Capsule));
            corpseObject.transform.position = new Vector3(2f, CutawayTestBuilding.UpperFloor, 0f);
            corpse = corpseObject.AddComponent<CorpseInteractionTarget>();
            Field<Dictionary<Guid, CorpseInteractionTarget>>(corpsePresentation, "targets").Add(Guid.NewGuid(), corpse);
        }

        [TearDown]
        public void TearDown()
        {
            for (var index = created.Count - 1; index >= 0; index--)
            {
                Object.DestroyImmediate(created[index]);
            }

            created.Clear();
            building.Dispose();
        }

        [Test]
        public void ACharacterOnAHiddenStoreyIsConcealedAndComesBackWhenRevealed()
        {
            Assert.That(locator.TryGetView(UpperPlayerId, out _), Is.True);
            Assert.That(locator.TryGetMob(MobId, out _), Is.True);

            HideTheUpperStorey();
            concealment.Advance(0f);

            Assert.That(concealment.ConcealedCount, Is.EqualTo(3));
            AssertConcealed(upperPlayer.transform, true);
            AssertConcealed(mob.transform, true);
            AssertConcealed(corpse.transform, true);
            Assert.That(upperPlayer.IsConcealed && mob.IsConcealed && corpse.IsConcealed, Is.True);
            Assert.That(upperPlayer.gameObject.activeSelf && mob.gameObject.activeSelf, Is.True, "the views stay active");
            Assert.That(locator.TryGetView(UpperPlayerId, out _), Is.False);
            Assert.That(locator.TryGetView(MobId, out _), Is.False);
            Assert.That(locator.TryGetMob(MobId, out _), Is.False);
            Assert.That(locator.IsMob(MobId), Is.True);

            Assert.That(groundPlayer.IsConcealed, Is.False, "on the open storey");
            AssertConcealed(groundPlayer.transform, false);
            Assert.That(locator.TryGetView(GroundPlayerId, out var ground), Is.True);
            Assert.That(ground.Root, Is.SameAs(groundPlayer.transform));

            cutaway.Set(null, false, null);
            concealment.Advance(0f);

            Assert.That(concealment.ConcealedCount, Is.Zero);
            foreach (var root in new[] { upperPlayer.transform, mob.transform, corpse.transform, groundPlayer.transform })
            {
                AssertConcealed(root, false);
            }

            Assert.That(upperPlayer.IsConcealed || mob.IsConcealed || corpse.IsConcealed, Is.False);
            Assert.That(locator.TryGetView(UpperPlayerId, out var upper), Is.True);
            Assert.That(upper.Root, Is.SameAs(upperPlayer.transform));
            Assert.That(locator.TryGetMob(MobId, out var located), Is.True);
            Assert.That(located, Is.SameAs(mob));
        }

        // An attack that starts while its body is concealed must still animate, so the body is
        // right when it shows again.
        [Test]
        public void AConcealedCharacterStillGivesItsBodyRoot()
        {
            HideTheUpperStorey();
            concealment.Advance(0f);

            Assert.That(locator.TryGetView(UpperPlayerId, out _), Is.False);
            Assert.That(locator.TryGetBodyRoot(UpperPlayerId, out var player), Is.True);
            Assert.That(player, Is.SameAs(upperPlayer.transform));
            Assert.That(locator.TryGetBodyRoot(MobId, out var body), Is.True);
            Assert.That(body, Is.SameAs(mob.transform));

            mob.gameObject.SetActive(false);

            Assert.That(locator.TryGetBodyRoot(MobId, out var gone), Is.False, "an inactive view has no body");
            Assert.That(gone, Is.Null);
        }

        [Test]
        public void ARendererThatArrivesLaterWithANewObjectIsConcealedAtTheNextAdvance()
        {
            HideTheUpperStorey();
            concealment.Advance(0f);

            var garment = AddBody(upperPlayer.transform);
            concealment.Advance(0f);
            Assert.That(garment.forceRenderingOff, Is.True);

            cutaway.Set(null, false, null);
            concealment.Advance(0f);
            Assert.That(garment.forceRenderingOff, Is.False);
        }

        // A renderer added to an object the view already had leaves the hierarchy count as it
        // was, so only the timed collect finds it.
        [Test]
        public void ARendererThatArrivesWithoutANewObjectIsConcealedWithinTheCollectInterval()
        {
            var slot = new GameObject("Slot");
            slot.transform.SetParent(upperPlayer.transform, false);
            HideTheUpperStorey();
            concealment.Advance(0f);

            var count = upperPlayer.transform.hierarchyCount;
            var garment = slot.AddComponent<MeshRenderer>();
            Assert.That(upperPlayer.transform.hierarchyCount, Is.EqualTo(count));
            concealment.Advance(RendererConcealment.RecollectSeconds * 0.6f);
            Assert.That(garment.forceRenderingOff, Is.False, "before the interval passed");

            concealment.Advance(RendererConcealment.RecollectSeconds * 0.6f);
            Assert.That(garment.forceRenderingOff, Is.True);
        }

        [Test]
        public void AViewOnAHiddenStoreyIsConcealedAtTheNextAdvance()
        {
            HideTheUpperStorey();
            concealment.Advance(0f);

            groundPlayer.transform.position = OnTheUpperStorey;
            var arrived = RemotePlayer(9, OnTheUpperStorey);
            concealment.Advance(0f);
            Assert.That(groundPlayer.IsConcealed, Is.True, "walked up");
            Assert.That(arrived.IsConcealed, Is.True, "made on the hidden storey");
            AssertConcealed(arrived.transform, true);
            Assert.That(concealment.ConcealedCount, Is.EqualTo(5));

            upperPlayer.transform.position = Vector3.zero;
            concealment.Advance(0f);
            Assert.That(upperPlayer.IsConcealed, Is.False, "down on the open storey");
            AssertConcealed(upperPlayer.transform, false);
        }

        [Test]
        public void AConcealedActorKeepsItsClickOffThroughAnUpdate()
        {
            HideTheUpperStorey();
            concealment.Advance(0f);

            var bounds = mob.transform.Find("InteractionTargetBounds").GetComponent<BoxCollider>();
            Assert.That(bounds.enabled, Is.False);
            mob.Apply(mobEntry);
            Assert.That(bounds.enabled, Is.False);

            mob.SetConcealed(false);
            Assert.That(bounds.enabled, Is.True);
        }

        [Test]
        public void ACorpseRevealsOnlyTheCollidersItsConcealmentSwitchedOff()
        {
            var switchedOff = AddBody(corpse.transform).gameObject.AddComponent<BoxCollider>();
            switchedOff.enabled = false;

            corpse.SetConcealed(true);
            var later = AddBody(corpse.transform).gameObject.AddComponent<SphereCollider>();
            corpse.SetConcealed(true);
            Assert.That(corpse.GetComponent<Collider>().enabled, Is.False);
            Assert.That(later.enabled, Is.False);
            Assert.That(later.GetComponent<Renderer>().forceRenderingOff, Is.True);

            corpse.SetConcealed(false);
            Assert.That(corpse.GetComponent<Collider>().enabled, Is.True);
            Assert.That(later.enabled, Is.True);
            Assert.That(switchedOff.enabled, Is.False, "its own switch");
            foreach (var renderer in corpse.GetComponentsInChildren<Renderer>(true))
            {
                Assert.That(renderer.forceRenderingOff, Is.False, renderer.name);
            }
        }

        [Test]
        public void WhileNothingIsHiddenTheViewsAreNotWalked()
        {
            groundPlayer.SetConcealed(true);
            concealment.Advance(1f);
            Assert.That(groundPlayer.IsConcealed, Is.True, "a view the component did not conceal is left alone");

            HideTheUpperStorey();
            concealment.Advance(0f);
            Assert.That(groundPlayer.IsConcealed, Is.False, "the first walk reveals what is not on a hidden storey");
        }

        [Test]
        public void WalkingTheViewsAllocatesNothing()
        {
            HideTheUpperStorey();
            concealment.Advance(0f);

            Assert.That(
                ManagedAllocations.Of(() =>
                {
                    for (var walk = 0; walk < 10; walk++)
                    {
                        concealment.Advance(RendererConcealment.RecollectSeconds * 0.3f);
                    }
                }),
                Is.Zero,
                "between collects");
            Assert.That(
                ManagedAllocations.Of(() =>
                {
                    for (var walk = 0; walk < 10; walk++)
                    {
                        concealment.Advance(RendererConcealment.RecollectSeconds);
                    }
                }),
                Is.Zero,
                "collecting every walk");
            Assert.That(concealment.ConcealedCount, Is.EqualTo(3));
        }

        // The local player's character stands on the ground floor with the camera overhead.
        private void HideTheUpperStorey()
        {
            var decision = new BuildingCutawayDecision(new[] { building.Building });
            var character = new Vector3(2f, 0f, 0f);
            decision.Decide(character, CutawayTestBuilding.Focus(character), new Vector3(2f, 12f, 0f));
            cutaway.Set(decision, true, new[] { CutawayBox.FromCollider(building.ColliderOf("UpperFloor")) });
        }

        private GameObject Host(string name)
        {
            return Track(new GameObject(name));
        }

        private GameObject Track(GameObject gameObject)
        {
            created.Add(gameObject);
            return gameObject;
        }

        private RemotePlayerView RemotePlayer(ulong entityId, Vector3 position)
        {
            var playerObject = Host("RemotePlayer");
            playerObject.transform.position = position;
            AddBody(playerObject.transform);
            var view = playerObject.AddComponent<RemotePlayerView>();
            view.Initialize(
                entityId,
                "character-" + entityId,
                "Ada",
                RealtimePlayerArchetypeIds.Player,
                30,
                15,
                null,
                new CharacterCollisionSettings(0.4f, 1.8f, 0.35f, 45f, 0.2f, 0.25f, 4));
            Field<Dictionary<ulong, RemotePlayerView>>(sceneContext, "remotePlayers").Add(entityId, view);
            return view;
        }

        // A cube below the root that draws, without a collider of its own.
        private static Renderer AddBody(Transform root)
        {
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(root, false);
            return body.GetComponent<Renderer>();
        }

        private static void AssertConcealed(Transform root, bool concealed)
        {
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                Assert.That(renderer.forceRenderingOff, Is.EqualTo(concealed), renderer.name);
            }

            foreach (var collider in root.GetComponentsInChildren<Collider>(true))
            {
                Assert.That(collider.enabled, Is.EqualTo(!concealed), collider.name);
            }
        }

        private static T Field<T>(object owner, string name)
        {
            return (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);
        }

        private static RealtimeWorldActorSpawn MobSpawn(ulong entityId)
        {
            return new RealtimeWorldActorSpawn(
                entityId,
                Guid.NewGuid(),
                "mob.feral_wolf",
                "local.feral_wolf",
                RealtimeWorldActorKind.Mob,
                "wild",
                RealtimeWorldActorDisposition.Hostile,
                2,
                RealtimeWorldActorAggression.Aggressive,
                "mob.feral_wolf",
                1,
                1,
                true,
                2.5f,
                0f,
                -1f,
                270f,
                RealtimeWorldActorActivityTier.EventDriven,
                0,
                false,
                0f,
                0.5f,
                0f,
                0.8f,
                1f,
                1.4f,
                new RealtimeWorldActorMenuOption[0]);
        }
    }
}
