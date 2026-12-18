using System;
using System.Linq;
using System.Reflection;
using Mmorpg.Client.Api;
using Mmorpg.Client.Core;
using Mmorpg.Client.Editor.Ui;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.Client.Networking;
using Mmorpg.Client.Quests;
using Mmorpg.Client.Ui;
using Mmorpg.Client.WorldActors;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static Mmorpg.Client.Tests.EditMode.RealtimeHubMessages;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Tests.EditMode
{
    // The quest dialog and the quest log cover nothing of the HUD's centre column on any screen:
    // each grows down at most to the bottom that HudWindowRoom gives its place, in the room that
    // the canvas size of the moment leaves below the top at which the windows start, and its body
    // scrolls beyond that. A window that is open while the screen changes its size fits the new
    // room, and a window that moves beside the Equipment window keeps the bottom of its new place.
    public sealed class QuestWindowFitTests
    {
        // The fixture catalog holds four quests, so a long text of the Wolves hunt makes the
        // windows longer than any screen.
        private static readonly string LongText = string.Join(
            " ",
            Enumerable.Repeat("The wolves gather at the gate again every night, and the guards count them.", 80));

        private TextCatalog texts;
        private RealtimeHubHarness harness;
        private ApiClient api;
        private GameObject host;
        private GameObject eventSystemObject;
        private UiTheme theme;
        private WorldInteractionClientController interactions;
        private InventoryWindows inventoryWindows;
        private QuestWindows questWindows;
        private Guid characterId;

        [SetUp]
        public void SetUp()
        {
            texts = FixtureTexts.CombatHud();
            theme = AssetDatabase.LoadAssetAtPath<UiTheme>(UiThemeBuilder.ThemePath);
            Assert.That(theme, Is.Not.Null, UiThemeBuilder.ThemePath);
            eventSystemObject = new GameObject("EventSystem", typeof(EventSystem));
            harness = new RealtimeHubHarness();
            api = new ApiClient(5);
            harness.JoinSession();
            host = new GameObject("Interface", typeof(RectTransform));
            var manager = host.AddComponent<UiWindowManager>();
            manager.Initialize(theme, texts, null);

            characterId = Guid.NewGuid();
            var session = harness.Hub.Session;
            var clientSession = new ClientSession(RealtimeHubHarness.Settings);
            clientSession.SignIn(new AuthResponse { accountId = Guid.NewGuid().ToString() });
            clientSession.Select(new CharacterResponse { id = characterId.ToString(), name = "Quest Holder" }, null);
            var recovery = new ClientSessionRecovery(clientSession, session, new ClientNotices(() => 0f));
            var inventory = host.AddComponent<InventoryClientController>();
            inventory.Initialize(api, harness.Hub.Items, session, clientSession, recovery, null, texts);
            inventory.State.SetCatalog(FixtureItemCatalog.Load());
            inventory.State.PrepareCharacter(characterId);
            Assert.That(inventory.State.ApplyFull(Snapshot(inventory.State.Catalog.Revision)), Is.EqualTo(InventorySnapshotApplyResult.Applied));

            var corpses = host.AddComponent<CorpseClientController>();
            corpses.Initialize(harness.Hub.Corpses, session, inventory, texts);
            var actors = host.AddComponent<WorldActorClientController>();
            actors.Initialize(harness.Hub.WorldActors, session, texts);
            interactions = host.AddComponent<WorldInteractionClientController>();
            interactions.Initialize(harness.Hub.WorldInteractions, session, actors, corpses, inventory, texts);

            inventoryWindows = host.AddComponent<InventoryWindows>();
            inventoryWindows.Initialize(theme, manager, inventory, null, null, null, new GameMessageLog(), null, texts);
            inventoryWindows.Begin();

            // The Wolves hunt is active and not ready, with a text longer than any screen, and the
            // test's NPC, the harness's blacksmith, completes it, so its dialog lists it.
            var quests = host.AddComponent<QuestClientController>();
            var catalog = FixtureQuestCatalog.Load();
            Assert.That(catalog.TryGet(FixtureQuestCatalog.Wolves, out var wolves), Is.True);
            wolves.OfferText = LongText;
            wolves.ProgressText = LongText;
            wolves.TurnInActorId = WorldActorSpawn().ActorDefinitionId;
            quests.State.SetCatalog(catalog);
            quests.State.PrepareCharacter(characterId, 1);
            Assert.That(quests.State.TryApplyLog(Log(catalog.Revision), out var error), Is.True, error);

            questWindows = host.AddComponent<QuestWindows>();
            questWindows.Initialize(theme, manager, quests, inventory, interactions, new GameMessageLog(), texts, inventoryWindows);
            questWindows.Begin();
        }

        [Test]
        public void OnlyChangesToCarriedObjectivesRebuildTheOpenLog()
        {
            questWindows.SetLogOpen(true);
            var first = questWindows.Log.Body.GetChild(0);
            var state = host.GetComponent<InventoryClientController>().State;
            Assert.That(state.ApplyFull(Snapshot(state.Catalog.Revision, 6)), Is.EqualTo(InventorySnapshotApplyResult.Applied));
            Assert.That(questWindows.Log.Body.GetChild(0), Is.SameAs(first));
            Assert.That(questWindows.TrackerText, Does.Contain("0/2"));

            Assert.That(state.ApplyFull(Snapshot(state.Catalog.Revision, 7, true)), Is.EqualTo(InventorySnapshotApplyResult.Applied));
            Assert.That(questWindows.Log.Body.GetChild(0), Is.Not.SameAs(first));
            Assert.That(questWindows.TrackerText, Does.Contain("1/2"));
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(eventSystemObject);
            api.Dispose();
            harness.Dispose();
        }

        // A quest log longer than any screen opens on a tall canvas; on each screen after that it
        // stands inside the screen below the top at which the windows start, ends at the bottom
        // that its place keeps, above the HUD's column where it stands over it, and scrolls the
        // rest.
        [TestCase(1920, 1080)]
        [TestCase(1920, 1200)]
        [TestCase(2560, 1080)]
        [TestCase(1024, 768)]
        public void ALongQuestLogEndsAboveTheBarsAt(int screenWidth, int screenHeight)
        {
            Resize(new Vector2(2000f, 1800f));
            questWindows.SetLogOpen(true);
            Assert.That(questWindows.IsLogOpen, Is.True);
            Choose(questWindows.Log, "Fixture Wolves");
            var tall = CanvasRect(questWindows.Log.Rect);

            var canvasSize = Resize(CanvasSize(screenWidth, screenHeight));
            Invoke(questWindows, "Update");

            AssertFitted(questWindows.Log, canvasSize, tall);
        }

        // The same for a quest dialog whose text is longer than any screen.
        [TestCase(1920, 1080)]
        [TestCase(1920, 1200)]
        [TestCase(2560, 1080)]
        [TestCase(1024, 768)]
        public void ALongQuestDialogEndsAboveTheBarsAt(int screenWidth, int screenHeight)
        {
            Resize(new Vector2(2000f, 1800f));
            OpenDialog();
            var tall = CanvasRect(questWindows.Dialog.Rect);

            var canvasSize = Resize(CanvasSize(screenWidth, screenHeight));
            Invoke(questWindows, "Update");

            AssertFitted(questWindows.Dialog, canvasSize, tall);
        }

        // At the left screen edge the dialog stands beside the HUD's column and grows down to
        // just above chat. The Equipment window moves it and the log over
        // the column, where they end above the bars at once, and back again when it closes.
        [Test]
        public void TheDialogKeepsTheBottomOfItsPlaceBesideTheEquipmentWindow()
        {
            var canvasSize = Resize(CanvasSize(1920, 1080));
            OpenDialog();
            questWindows.SetLogOpen(true);
            Choose(questWindows.Log, "Fixture Wolves");
            var dialog = questWindows.Dialog;
            Assert.That(HudWindowRoom.BottomOf(dialog.Rect, canvasSize.x, theme), Is.EqualTo(HudWindowRoom.ChatBottom), "At the edge the dialog stands over chat.");
            Assert.That(CanvasRect(dialog.Rect).yMin, Is.EqualTo(HudWindowRoom.ChatBottom).Within(0.5f));

            inventoryWindows.SetEquipmentOpen(true);
            Invoke(questWindows, "Update");
            var beside = CanvasRect(dialog.Rect);
            Assert.That(beside.xMin, Is.EqualTo(theme.ScreenMargin + inventoryWindows.Equipment.Rect.sizeDelta.x + theme.WindowGap).Within(0.5f), "The dialog moved beside the Equipment window.");
            Assert.That(HudWindowRoom.BottomOf(dialog.Rect, canvasSize.x, theme), Is.EqualTo(HudWindowRoom.Bottom), "Beside the Equipment window the dialog stands over the column.");
            Assert.That(beside.yMin, Is.EqualTo(HudWindowRoom.Bottom).Within(0.5f), "The dialog " + beside + " ends above the bars.");
            Assert.That(beside.yMax, Is.EqualTo(canvasSize.y - theme.WindowTop).Within(0.5f));
            var log = CanvasRect(questWindows.Log.Rect);
            Assert.That(log.yMin, Is.EqualTo(HudWindowRoom.BottomOf(questWindows.Log.Rect, canvasSize.x, theme)).Within(0.5f), "The log " + log + " keeps the bottom of its new place.");

            inventoryWindows.SetEquipmentOpen(false);
            Invoke(questWindows, "Update");
            Assert.That(CanvasRect(dialog.Rect).yMin, Is.EqualTo(HudWindowRoom.ChatBottom).Within(0.5f), "Back at the edge.");
        }

        // The window stands inside the canvas from the windows' top down to the bottom that its
        // place keeps, never below the experience bar's row and above the bars over the column,
        // shorter than on the tall canvas, and its body scrolls the rest.
        private void AssertFitted(UiWindow window, Vector2 canvasSize, Rect tall)
        {
            var screen = new Rect(Vector2.zero, canvasSize);
            var shown = CanvasRect(window.Rect);
            Assert.That(Inside(screen, shown), Is.True, window.name + " " + shown + " leaves the canvas " + canvasSize);
            Assert.That(shown.yMax, Is.EqualTo(canvasSize.y - theme.WindowTop).Within(0.5f), window.name + " starts at the windows' top.");
            Assert.That(shown.yMin, Is.EqualTo(HudWindowRoom.BottomOf(window.Rect, canvasSize.x, theme)).Within(0.5f), window.name + " " + shown + " reaches the bottom of its place.");
            Assert.That(shown.yMin, Is.GreaterThanOrEqualTo(HudWindowRoom.SideBottom - 0.5f), window.name + " " + shown + " reaches the experience bar.");
            var columnLeft = (canvasSize.x * 0.5f) - CombatHud.ColumnHalfWidth(theme);
            var columnRight = (canvasSize.x * 0.5f) + CombatHud.ColumnHalfWidth(theme);
            if (shown.xMax > columnLeft && shown.xMin < columnRight)
            {
                Assert.That(shown.yMin, Is.GreaterThanOrEqualTo(HudWindowRoom.Bottom - 0.5f), window.name + " " + shown + " reaches the bars.");
            }

            Assert.That(shown.height, Is.LessThan(tall.height), "The window shrank with the screen.");
            var viewport = window.Body.parent as RectTransform;
            Assert.That(LayoutUtility.GetPreferredHeight(window.Body), Is.GreaterThan(viewport.rect.height + 1f), "The rest scrolls.");
        }

        // Opens the interaction with the harness's NPC, then its quest dialog on the Wolves hunt.
        private void OpenDialog()
        {
            harness.Deliver(RealtimeProtocol.EncodeWorldActorSpawn(WorldActorSpawn()));
            interactions.State.Begin(InteractionOpened().OperationId);
            harness.Deliver(RealtimeProtocol.EncodeWorldInteractionOpened(InteractionOpened()));
            Assert.That(interactions.State.ActiveInteraction, Is.Not.Null);
            questWindows.OpenDialog();
            Assert.That(questWindows.IsDialogOpen, Is.True);
            Choose(questWindows.Dialog, "Fixture Wolves");
        }

        // Presses the button in the window's body whose label names the text.
        private static void Choose(UiWindow window, string text)
        {
            var button = window.Body.GetComponentsInChildren<Button>(true)
                .Single(candidate => candidate.name.Contains(text));
            button.onClick.Invoke();
        }

        // Lays every root canvas out on the size in its own world-space frame, which all share,
        // as overlay canvases share the screen's.
        private Vector2 Resize(Vector2 canvasSize)
        {
            foreach (var canvas in RootCanvases())
            {
                canvas.renderMode = RenderMode.WorldSpace;
                var rect = (RectTransform)canvas.transform;
                rect.localScale = Vector3.one;
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition3D = new Vector3(canvasSize.x * 0.5f, canvasSize.y * 0.5f, 0f);
                rect.sizeDelta = canvasSize;
            }

            Canvas.ForceUpdateCanvases();
            return canvasSize;
        }

        private Canvas[] RootCanvases()
        {
            return host.GetComponentsInChildren<Canvas>(true)
                .Where(canvas => canvas.transform.parent == null || canvas.transform.parent.GetComponentInParent<Canvas>(true) == null)
                .ToArray();
        }

        // The canvas size of a screen as the windows' own CanvasScaler computes it.
        private Vector2 CanvasSize(int screenWidth, int screenHeight)
        {
            var scaler = RootCanvases()
                .Select(canvas => canvas.GetComponent<CanvasScaler>())
                .First(candidate => candidate != null);
            Assert.That(scaler.uiScaleMode, Is.EqualTo(CanvasScaler.ScaleMode.ScaleWithScreenSize));
            var reference = scaler.referenceResolution;
            var logWidth = Mathf.Log(screenWidth / reference.x, 2f);
            var logHeight = Mathf.Log(screenHeight / reference.y, 2f);
            var scale = Mathf.Pow(2f, Mathf.Lerp(logWidth, logHeight, scaler.matchWidthOrHeight));
            return new Vector2(screenWidth / scale, screenHeight / scale);
        }

        private static bool Inside(Rect outer, Rect inner)
        {
            const float Tolerance = 0.5f;
            return inner.xMin >= outer.xMin - Tolerance
                && inner.yMin >= outer.yMin - Tolerance
                && inner.xMax <= outer.xMax + Tolerance
                && inner.yMax <= outer.yMax + Tolerance;
        }

        // The rectangle on its root canvas, whose lower left corner is the origin.
        private static Rect CanvasRect(RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            var canvas = (RectTransform)rect.GetComponentInParent<Canvas>(true).rootCanvas.transform;
            var origin = canvas.rect.min;
            var min = (Vector2)canvas.InverseTransformPoint(corners[0]) - origin;
            var max = (Vector2)canvas.InverseTransformPoint(corners[2]) - origin;
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static void Invoke(object owner, string method)
        {
            owner.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(owner, null);
        }

        // The Wolves hunt halfway and the trophies active, and the ore run completed twice.
        private CharacterQuestLogResponse Log(string catalogRevision)
        {
            return new CharacterQuestLogResponse
            {
                characterId = characterId.ToString(),
                questCatalogRevision = catalogRevision,
                questLogRevision = 3,
                activeQuests = new[]
                {
                    new ActiveQuestResponse
                    {
                        questId = FixtureQuestCatalog.Wolves,
                        stepId = "hunt",
                        objectives = new[] { new QuestObjectiveProgressResponse { objectiveId = "wolves", progress = 1 } }
                    },
                    new ActiveQuestResponse
                    {
                        questId = FixtureQuestCatalog.Trophies,
                        stepId = "collect",
                        objectives = Array.Empty<QuestObjectiveProgressResponse>()
                    }
                },
                completedQuests = new[]
                {
                    new CompletedQuestResponse { questId = FixtureQuestCatalog.OreRun, completionCount = 2 }
                }
            };
        }

        private CharacterInventorySnapshot Snapshot(string catalogRevision, long revision = 5, bool trophy = false)
        {
            return new CharacterInventorySnapshot(
                characterId,
                catalogRevision,
                revision,
                Container("permanent_inventory", 8, trophy),
                new[] { new InventoryEquipmentSlot(ItemEquipmentSlotIds.MainHand, 2, null) },
                null,
                Container("bank", 8),
                new RecoveryStorageInventory(Guid.NewGuid(), 1, Array.Empty<RecoveryDelivery>()),
                0,
                200,
                InventorySnapshotMapper.CalculateLoadRatioBasisPoints(0, 200),
                EncumbranceRules.CalculateMovementMultiplierBasisPoints(0, 200),
                75);
        }

        private static InventoryContainer Container(string type, int slots, bool trophy = false)
        {
            return new InventoryContainer(
                Guid.NewGuid(),
                type,
                1,
                slots,
                Enumerable.Range(0, slots)
                    .Select(index => new InventorySlot(index, "general", Array.Empty<string>(), trophy && index == 0
                        ? new InventoryItem(Guid.NewGuid(), "fixture.trophy", 1, 1, new[]
                        {
                            new InventoryPolicy(ItemPolicyIds.ProtectedOnDeath, ItemPolicyRules.ActiveStatus, QuestCarriedItems.QuestGrantProtection)
                        })
                        : null))
                    .ToArray());
        }
    }
}
