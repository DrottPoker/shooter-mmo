using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Mmorpg.Client.Api;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Core;
using Mmorpg.Client.Editor.Ui;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.Client.Networking;
using Mmorpg.Client.Ui;
using Mmorpg.Client.WorldActors;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Tests.EditMode
{
    // A joined World as the combat HUD sees it, built by hand since Edit Mode runs no Start,
    // OnEnable, or Update: the character with its authoritative position and navigator, a living
    // Feral Wolf and a living friend with their views, a sword in the main hand and healing
    // potions in the inventory, the ability bar Heavy Strike, Fire Bolt, Mend, the action bar
    // with the potion, the world menu with the targeting controller as its provider and the
    // abilities as that controller's cast source, the inventory windows, and the HUD on a clock of
    // the test's own. A test runs the frames it needs: the targeting controller's Update and the
    // HUD's LateUpdate and Update.
    internal sealed class JoinedCombatWorld : IDisposable
    {
        public const ulong MobId = 41;
        public const ulong FriendId = RealtimeHubMessages.OtherPlayerEntityId;
        public const string HeavyStrike = "ability.heavy_strike";
        public const string FireBolt = "ability.fire_bolt";
        public const string Mend = "ability.mend";
        public const string Healing = "potion.minor_healing";
        public const string FriendName = "Ada";

        // Where the join puts the character, which the worker measures from.
        public static readonly Vector3 CharacterPosition = new Vector3(0f, 0f, -1f);

        private readonly List<Object> created = new List<Object>();
        private readonly Dictionary<ulong, long> combatantRevisions = new Dictionary<ulong, long>();
        private readonly Sprite[] sweepSprites;
        private readonly Guid characterId = Guid.NewGuid();
        private long ownerRevision;

        // actions gives the character a PlayerInput with these actions, which a test enables.
        public JoinedCombatWorld(InputActionAsset actions = null, bool playerVersusPlayer = false)
        {
            Texts = FixtureTexts.CombatHud();
            Catalog = AbilityBarTests.Load(Texts);
            var theme = AssetDatabase.LoadAssetAtPath<UiTheme>(UiThemeBuilder.ThemePath);
            Assert.That(theme, Is.Not.Null, UiThemeBuilder.ThemePath);
            EventSystem = Track(new GameObject("EventSystem", typeof(EventSystem))).GetComponent<EventSystem>();
            Harness = new RealtimeHubHarness();
            Api = new ApiClient(5);

            var root = Track(new GameObject("World"));
            Combat = root.AddComponent<CombatClientController>();
            Combat.Initialize(Harness.Hub.Combat, Harness.Hub.Session, Harness.Hub.Movement, Harness.Hub.Players, Harness.Hub.WorldActors);
            Actors = root.AddComponent<WorldActorClientController>();
            Actors.Initialize(Harness.Hub.WorldActors, Harness.Hub.Session, FixtureTexts.DevelopmentActors());
            Abilities = root.AddComponent<AbilityClientController>();
            Abilities.Initialize(Harness.Hub.Combat, Harness.Hub.Session, Harness.Hub.Movement, Catalog, () => Harness.Now);
            ActionBar = root.AddComponent<ActionBarClientController>();
            ActionBar.Initialize(Harness.Hub.Combat, Harness.Hub.Session);
            Harness.JoinSession(RealtimeHubHarness.JoinAccepted(playerVersusPlayer: playerVersusPlayer));

            var clientSession = new ClientSession(RealtimeHubHarness.Settings);
            clientSession.SignIn(new AuthResponse { accountId = Guid.NewGuid().ToString() });
            clientSession.Select(new CharacterResponse { id = characterId.ToString(), name = "Bar Holder" }, null);
            var recovery = new ClientSessionRecovery(clientSession, Harness.Hub.Session, new ClientNotices(() => 0f));
            Inventory = root.AddComponent<InventoryClientController>();
            Inventory.Initialize(Api, Harness.Hub.Items, Harness.Hub.Session, clientSession, recovery, null, Texts);
            Inventory.State.SetCatalog(FixtureItemCatalog.Load());
            Inventory.State.PrepareCharacter(characterId);
            HealingId = Guid.NewGuid();
            Assert.That(Inventory.State.ApplyFull(Snapshot()), Is.EqualTo(InventorySnapshotApplyResult.Applied));

            Scene = Track(new GameObject("WorldSceneContext")).AddComponent<WorldSceneContext>();
            ActorPresentation = Track(new GameObject("WorldActorPresentations")).AddComponent<WorldActorPresentationController>();
            var playerObject = Track(new GameObject("LocalPlayer"));
            if (actions != null)
            {
                var playerInput = playerObject.AddComponent<PlayerInput>();
                playerInput.actions = actions;
                playerInput.defaultActionMap = "Player";
                playerInput.notificationBehavior = PlayerNotifications.InvokeCSharpEvents;
            }

            Player = playerObject.AddComponent<LocalPlayerController>();
            Assert.That(Player.EnableServerAuthoritativeMovement(Harness.Hub.Session, Harness.Hub.Movement, Harness.Hub.Admin), Is.True);
            Assert.That(Player.TryGetAuthoritativePosition(out var position), Is.True);
            Assert.That(position, Is.EqualTo(CharacterPosition));
            SetField(Scene, "localPlayer", Player);

            Assert.That(Actors.State.TryApplySpawn(MobSpawn(), out var error), Is.True, error);
            Assert.That(Actors.State.TryGet(MobId, out var mobEntry), Is.True);
            Mob = Track(new GameObject("Mob")).AddComponent<MobView>();
            Mob.Initialize(mobEntry);
            Field<Dictionary<ulong, WorldActorView>>(ActorPresentation, "presentations").Add(MobId, Mob);
            Friend = Track(new GameObject("Friend")).AddComponent<RemotePlayerView>();
            Friend.Initialize(
                FriendId,
                "character-" + FriendId,
                FriendName,
                RealtimePlayerArchetypeIds.Player,
                30,
                15,
                null,
                new CharacterCollisionSettings(0.4f, 1.8f, 0.35f, 45f, 0.2f, 0.25f, 4));
            Field<Dictionary<ulong, RemotePlayerView>>(Scene, "remotePlayers").Add(FriendId, Friend);
            PlaceMob(new Vector3(0f, 0f, 14f));
            PlaceFriend(new Vector3(0f, 0f, 19f));

            ApplyOwner(RealtimeCombatLifeState.Alive);
            ApplyCombatant(MobId, RealtimeCombatLifeState.Alive);
            ApplyCombatant(FriendId, RealtimeCombatLifeState.Alive);

            Views = new CombatantViewLocator(Harness.Hub.Movement, Scene, ActorPresentation);
            Focus = new WorldInputFocus();
            var players = new LocalPlayerSource();
            players.Set(Player);
            Menu = root.AddComponent<WorldMenuController>();
            Menu.Initialize(Actors, players, new GameMessageLog(), Texts);
            Targeting = root.AddComponent<CombatTargetingController>();
            Targeting.Initialize(Combat, Harness.Hub.Session, Harness.Hub.Movement, Actors, Inventory, Views, Menu, Focus, Texts, Harness.Hub.Party);
            Targeting.SetCastSource(Abilities);
            Invoke(Targeting, "OnEnable");
            UpdateTargeting();

            var ui = Track(new GameObject("Interface", typeof(RectTransform)));
            var manager = ui.AddComponent<UiWindowManager>();
            manager.Initialize(theme, Texts, null);
            Windows = ui.AddComponent<InventoryWindows>();
            Windows.Initialize(
                theme,
                manager,
                Inventory,
                null,
                null,
                null,
                new GameMessageLog(),
                null,
                Texts,
                consumableSource: new ClientConsumables(Catalog, Abilities, null, null));
            Windows.Begin();

            Harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(
                new[] { HeavyStrike, FireBolt, Mend, "", "", "", "", "", "", "" })));
            Harness.Deliver(RealtimeProtocol.EncodeOwnerActionBar(new RealtimeOwnerActionBar(
                new[] { Healing, "", "", "", "", "", "", "", "", "" })));
            Hud = ui.AddComponent<CombatHud>();
            Hud.Initialize(
                theme,
                Combat,
                Targeting,
                Abilities,
                Catalog,
                Inventory,
                null,
                null,
                clientSession,
                Harness.Hub.Movement,
                null,
                Views,
                Focus,
                Windows,
                Texts,
                ActionBar);
            Hud.SetRealtimeClock(() => Harness.Now);
            Hud.Begin();
            sweepSprites = new[] { Hud.Bar.SweepSprite, Hud.ActionBarRow.SweepSprite };
            Harness.Clear();
        }

        public TextCatalog Texts { get; }

        public ClientAbilityCatalog Catalog { get; }

        public RealtimeHubHarness Harness { get; }

        public ApiClient Api { get; }

        public EventSystem EventSystem { get; }

        public CombatClientController Combat { get; }

        public WorldActorClientController Actors { get; }

        public AbilityClientController Abilities { get; }

        public ActionBarClientController ActionBar { get; }

        public InventoryClientController Inventory { get; }

        // The stack of healing potions in the Permanent Inventory.
        public Guid HealingId { get; }

        public WorldSceneContext Scene { get; }

        public WorldActorPresentationController ActorPresentation { get; }

        public LocalPlayerController Player { get; }

        public MobView Mob { get; }

        public RemotePlayerView Friend { get; }

        public CombatantViewLocator Views { get; }

        public WorldInputFocus Focus { get; }

        public WorldMenuController Menu { get; }

        public CombatTargetingController Targeting { get; }

        public InventoryWindows Windows { get; }

        public CombatHud Hud { get; }

        public void PlaceMob(Vector3 position)
        {
            Mob.transform.position = position;
        }

        // The Mob's view is gone, as after its death.
        public void RemoveMob()
        {
            Assert.That(
                Field<Dictionary<ulong, WorldActorView>>(ActorPresentation, "presentations").Remove(MobId),
                Is.True);
        }

        public void PlaceFriend(Vector3 position)
        {
            Friend.transform.position = position;
        }

        // A new owner state with the next revision.
        public void ApplyOwner(
            RealtimeCombatLifeState lifeState,
            ulong attackTarget = 0,
            RealtimeCombatAttackStatus attackStatus = RealtimeCombatAttackStatus.Attacking)
        {
            var dead = lifeState == RealtimeCombatLifeState.Dead;
            var owner = new RealtimeOwnerCombatState(
                ++ownerRevision,
                100,
                dead ? 0 : 100,
                100,
                100,
                100,
                lifeState,
                1,
                dead ? 250u : 0u,
                false,
                dead ? 0 : attackTarget,
                dead
                    ? RealtimeCombatAttackStatus.Dead
                    : attackTarget == 0 ? RealtimeCombatAttackStatus.Idle : attackStatus,
                0,
                0,
                Guid.Empty,
                0,
                fallsForward: false);
            Assert.That(Combat.State.TryApplyOwner(owner, out var error), Is.True, error);
        }

        // A new state of a Mob or a player with its next revision.
        public void ApplyCombatant(ulong entityId, RealtimeCombatLifeState lifeState)
        {
            combatantRevisions.TryGetValue(entityId, out var revision);
            combatantRevisions[entityId] = ++revision;
            var dead = lifeState == RealtimeCombatLifeState.Dead;
            var state = new RealtimeCombatantState(entityId, revision, dead ? 0 : 40, 50, lifeState, false, 0, 0, 0, 0, false, fallsForward: false);
            Assert.That(Combat.State.TryApplyCombatant(state, out var error), Is.True, error);
        }

        // Picks the view from the world menu by its option, such as "Select Ada"; true when it ran.
        public bool RunMenuOption(Component view, string label)
        {
            var candidate = view is MobView mob
                ? new WorldPointerCandidate(mob, 3f)
                : new WorldPointerCandidate((RemotePlayerView)view, 3f);
            var builder = new WorldMenuBuilder();
            builder.Begin(new Ray(Vector3.zero, Vector3.forward), new[] { candidate });
            Targeting.AddWorldMenuOptions(builder);
            builder.Finish();
            var option = builder.Options.SingleOrDefault(entry => entry.Label == label);
            return option.Provider != null && Targeting.ExecuteWorldMenuOption(option);
        }

        // A left click on bare ground beside the character, which walks there. Returns the walk's
        // navigation intent.
        public int ClickGround()
        {
            var before = Player.NavigationIntentId;
            Invoke(Menu, "ReadLocalPlayer");
            Menu.RunDefault(new Ray(CharacterPosition + new Vector3(-6f, 30f, -4f), Vector3.down));
            Assert.That(Player.NavigationIntentId, Is.Not.EqualTo(before), "The click walks.");
            return Player.NavigationIntentId;
        }

        // The targeting controller's frame: the approach and the walk toward a friend.
        public void UpdateTargeting()
        {
            Invoke(Targeting, "Update");
        }

        // The HUD's frame after the camera moved: the slots, the waiting use, and the frames.
        public void UpdateHud()
        {
            Invoke(Hud, "LateUpdate");
        }

        // The HUD's frame that reads the keys of both bars.
        public void ReadSlotKeys()
        {
            Invoke(Hud, "Update");
        }

        // The worker accepted a use of the ability.
        public void Accept(string abilityId)
        {
            Harness.Deliver(RealtimeProtocol.EncodeAbilityIntentResult(new RealtimeAbilityIntentResult(Guid.NewGuid(), abilityId, true, null)));
        }

        // The worker refused a use that the client sent.
        public void Refuse(RealtimeAbilityIntent intent, string code)
        {
            Harness.Deliver(RealtimeProtocol.EncodeAbilityIntentResult(new RealtimeAbilityIntentResult(
                intent.OperationId,
                intent.AbilityId,
                false,
                new RealtimeError(code, "Refused."))));
        }

        // The character's own ability event, which starts, releases, or cancels a cast.
        public void DeliverOwnEvent(RealtimeCombatEventKind kind, string abilityId, uint batchTick)
        {
            var tick = kind == RealtimeCombatEventKind.AbilityStarted
                ? batchTick + 60
                : kind == RealtimeCombatEventKind.AbilityReleased ? batchTick : 0u;
            Harness.Deliver(RealtimeProtocol.EncodeCombatEventBatch(new RealtimeCombatEventBatch(
                batchTick,
                new[]
                {
                    new RealtimeCombatEvent(
                        kind, RealtimeHubMessages.ControlledEntityId, MobId, tick, 0, RealtimeCombatDamageType.Normal, 0,
                        RealtimeCombatAttackStyle.Magic, RealtimeCombatAttackHand.MainHand, false, false, false, abilityId)
                })));
        }

        public PointerEventData Pointer()
        {
            return new PointerEventData(EventSystem) { button = PointerEventData.InputButton.Left };
        }

        public List<RealtimeAbilityIntent> SentAbilityIntents()
        {
            return Sent(RealtimeMessageType.AbilityIntent, packet =>
            {
                Assert.That(RealtimeProtocol.TryDecodeAbilityIntent(packet, out var intent, out var error), Is.True, error);
                return intent;
            });
        }

        public List<RealtimeCombatIntent> SentCombatIntents()
        {
            return Sent(RealtimeMessageType.CombatIntent, packet =>
            {
                Assert.That(RealtimeProtocol.TryDecodeCombatIntent(packet, out var intent, out var error), Is.True, error);
                return intent;
            });
        }

        public List<RealtimeItemOperationIntent> SentItemIntents()
        {
            return Sent(RealtimeMessageType.ItemOperationIntent, packet =>
            {
                Assert.That(RealtimeProtocol.TryDecodeItemOperationIntent(packet, out var intent, out var error), Is.True, error);
                return intent;
            });
        }

        public void Dispose()
        {
            Player.DisableServerAuthoritativeMovement();
            for (var index = created.Count - 1; index >= 0; index--)
            {
                Object.DestroyImmediate(created[index]);
            }

            created.Clear();
            foreach (var sprite in sweepSprites.Where(sprite => sprite != null))
            {
                Object.DestroyImmediate(sprite);
            }

            Api.Dispose();
            Harness.Dispose();
        }

        private List<T> Sent<T>(RealtimeMessageType messageType, Func<byte[], T> decode)
        {
            var sent = new List<T>();
            foreach (var packet in Harness.Transport.Sent)
            {
                if (RealtimeProtocol.TryReadMessageType(packet.Packet, out var type) && type == messageType)
                {
                    sent.Add(decode(packet.Packet));
                }
            }

            return sent;
        }

        private GameObject Track(GameObject gameObject)
        {
            created.Add(gameObject);
            return gameObject;
        }

        private static void Invoke(object owner, string method)
        {
            owner.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(owner, null);
        }

        private static T Field<T>(object owner, string name)
        {
            return (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);
        }

        private static void SetField(object owner, string name, object value)
        {
            owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(owner, value);
        }

        private CharacterInventorySnapshot Snapshot()
        {
            var bagItem = new InventoryItem(Guid.NewGuid(), "fixture.pack", 1, 1, Array.Empty<InventoryPolicy>());
            var sword = new InventoryItem(Guid.NewGuid(), "fixture.sword", 1, 1, Array.Empty<InventoryPolicy>());
            return new CharacterInventorySnapshot(
                characterId,
                Inventory.State.Catalog.Revision,
                5,
                Container("permanent_inventory", (0, new InventoryItem(HealingId, Healing, 3, 1, Array.Empty<InventoryPolicy>()))),
                new[]
                {
                    new InventoryEquipmentSlot(ItemEquipmentSlotIds.MainHand, 2, sword),
                    new InventoryEquipmentSlot(ItemEquipmentSlotIds.Bag, 9, bagItem)
                },
                new EquippedBagInventory(bagItem, Container("bag_contents")),
                Container("bank"),
                new RecoveryStorageInventory(Guid.NewGuid(), 1, Array.Empty<RecoveryDelivery>()),
                100,
                200,
                InventorySnapshotMapper.CalculateLoadRatioBasisPoints(100, 200),
                EncumbranceRules.CalculateMovementMultiplierBasisPoints(100, 200),
                75);
        }

        private static InventoryContainer Container(string type, params (int SlotIndex, InventoryItem Item)[] items)
        {
            return new InventoryContainer(
                Guid.NewGuid(),
                type,
                1,
                8,
                Enumerable.Range(0, 8)
                    .Select(index => new InventorySlot(
                        index,
                        "general",
                        Array.Empty<string>(),
                        items.FirstOrDefault(entry => entry.SlotIndex == index).Item))
                    .ToArray());
        }

        private static RealtimeWorldActorSpawn MobSpawn()
        {
            return new RealtimeWorldActorSpawn(
                MobId,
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
                0f,
                0f,
                14f,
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
