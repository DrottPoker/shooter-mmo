using System;
using System.Linq;
using System.Reflection;
using Mmorpg.Client.Api;
using Mmorpg.Client.Core;
using Mmorpg.Client.Editor.Ui;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.Client.Networking;
using Mmorpg.Client.Ui;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Tests.EditMode
{
    // The inventory windows cover nothing of the HUD's centre column on any screen: a window that
    // stands above the column grows down at most to InventoryWindows.Bottom, one beside it to
    // InventoryWindows.SideBottom, in the room that the canvas size of the moment leaves below the
    // top at which the windows start, and its body scrolls beyond that. A window that is open
    // while the screen changes its size fits the new room.
    public sealed class InventoryWindowFitTests
    {
        private const int BankSlots = 96;

        private TextCatalog texts;
        private RealtimeHubHarness harness;
        private ApiClient api;
        private GameObject host;
        private GameObject eventSystemObject;
        private UiTheme theme;
        private InventoryClientController inventory;
        private InventoryWindows windows;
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
            var clientSession = new ClientSession(RealtimeHubHarness.Settings);
            clientSession.SignIn(new AuthResponse { accountId = Guid.NewGuid().ToString() });
            clientSession.Select(new CharacterResponse { id = characterId.ToString(), name = "Bank Holder" }, null);
            var recovery = new ClientSessionRecovery(clientSession, harness.Hub.Session, new ClientNotices(() => 0f));
            inventory = host.AddComponent<InventoryClientController>();
            inventory.Initialize(api, harness.Hub.Items, harness.Hub.Session, clientSession, recovery, null, texts);
            inventory.State.SetCatalog(FixtureItemCatalog.Load());
            inventory.State.PrepareCharacter(characterId);
            Assert.That(inventory.State.ApplyFull(Snapshot()), Is.EqualTo(InventorySnapshotApplyResult.Applied));

            windows = host.AddComponent<InventoryWindows>();
            windows.Initialize(theme, manager, inventory, null, null, null, new GameMessageLog(), null, texts);
            windows.Begin();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(eventSystemObject);
            api.Dispose();
            harness.Dispose();
        }

        // A Bank too large for any screen opens on a tall canvas; on each screen after that, every
        // open window stands inside the screen below the top at which the windows start, above
        // the experience bar's row, and above the HUD's column where it stands over it. Equipment
        // and Inventory stand beside the column at the screen's edges and keep the lower bottom;
        // the Bank stands over the column except on the widest screen, reaches the bottom it
        // keeps, and scrolls the rest of its slots.
        [TestCase(1920, 1080, true)]
        [TestCase(1920, 1200, true)]
        [TestCase(2560, 1080, false)]
        [TestCase(1024, 768, true)]
        public void AFullStorageWindowEndsAboveTheBarsAt(int screenWidth, int screenHeight, bool storageOverColumn)
        {
            Assert.That(InventoryWindows.Bottom, Is.GreaterThan(CombatHud.ReservedBottom));
            Assert.That(InventoryWindows.SideBottom, Is.GreaterThan(ExperienceBar.ReservedBottom));
            Resize(new Vector2(2000f, 1800f));
            windows.OpenStorage(InventoryContextKind.Bank, InventoryStorageSource.Development);
            windows.SetEquipmentOpen(true);
            Assert.That((windows.IsStorageOpen, windows.IsInventoryOpen, windows.IsEquipmentOpen), Is.EqualTo((true, true, true)));
            var storage = Window(InventoryWindows.StorageWindowName);
            var inventoryWindow = Window(InventoryWindows.InventoryWindowName);
            var tall = CanvasRect(storage.Rect);

            var canvasSize = Resize(CanvasSize(screenWidth, screenHeight));
            Invoke(windows, "Update");
            var screen = new Rect(Vector2.zero, canvasSize);
            var columnLeft = (canvasSize.x * 0.5f) - CombatHud.ColumnHalfWidth(theme);
            var columnRight = (canvasSize.x * 0.5f) + CombatHud.ColumnHalfWidth(theme);
            foreach (var window in new[] { storage, inventoryWindow, windows.Equipment })
            {
                var shown = CanvasRect(window.Rect);
                Assert.That(Inside(screen, shown), Is.True, window.name + " " + shown + " leaves the canvas " + canvasSize);
                Assert.That(shown.yMax, Is.EqualTo(canvasSize.y - theme.WindowTop).Within(0.5f), window.name + " starts at the windows' top.");
                Assert.That(shown.yMin, Is.GreaterThanOrEqualTo(InventoryWindows.SideBottom - 0.5f), window.name + " " + shown + " reaches the experience bar.");
                if (shown.xMax > columnLeft && shown.xMin < columnRight)
                {
                    Assert.That(shown.yMin, Is.GreaterThanOrEqualTo(InventoryWindows.Bottom - 0.5f), window.name + " " + shown + " reaches the bars.");
                }
            }

            Assert.That(InventoryWindows.BottomOf(windows.Equipment.Rect, canvasSize.x, theme), Is.EqualTo(InventoryWindows.SideBottom), "Equipment stands beside the column.");
            Assert.That(InventoryWindows.BottomOf(inventoryWindow.Rect, canvasSize.x, theme), Is.EqualTo(InventoryWindows.SideBottom), "Inventory stands beside the column.");
            var kept = storageOverColumn ? InventoryWindows.Bottom : InventoryWindows.SideBottom;
            var fitted = CanvasRect(storage.Rect);
            Assert.That(fitted.yMin, Is.EqualTo(kept).Within(0.5f), "The full Bank reaches the bottom it keeps.");
            Assert.That(fitted.height, Is.LessThan(tall.height), "The window shrank with the screen.");
            var viewport = storage.Body.parent as RectTransform;
            Assert.That(LayoutUtility.GetPreferredHeight(storage.Body), Is.GreaterThan(viewport.rect.height + 1f), "The rest of the Bank scrolls.");
        }

        private UiWindow Window(string name)
        {
            return windows.GetComponentsInChildren<UiWindow>(true).Single(window => window.name == name);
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

        private CharacterInventorySnapshot Snapshot()
        {
            var bagItem = new InventoryItem(Guid.NewGuid(), "fixture.pack", 1, 1, Array.Empty<InventoryPolicy>());
            return new CharacterInventorySnapshot(
                characterId,
                inventory.State.Catalog.Revision,
                5,
                Container("permanent_inventory", 8),
                new[]
                {
                    new InventoryEquipmentSlot(ItemEquipmentSlotIds.MainHand, 2, null),
                    new InventoryEquipmentSlot(ItemEquipmentSlotIds.Bag, 9, bagItem)
                },
                new EquippedBagInventory(bagItem, Container("bag_contents", 8)),
                Container("bank", BankSlots, filled: true),
                new RecoveryStorageInventory(Guid.NewGuid(), 1, Array.Empty<RecoveryDelivery>()),
                100,
                200,
                InventorySnapshotMapper.CalculateLoadRatioBasisPoints(100, 200),
                EncumbranceRules.CalculateMovementMultiplierBasisPoints(100, 200),
                75);
        }

        private static InventoryContainer Container(string type, int slots, bool filled = false)
        {
            return new InventoryContainer(
                Guid.NewGuid(),
                type,
                1,
                slots,
                Enumerable.Range(0, slots)
                    .Select(index => new InventorySlot(
                        index,
                        "general",
                        Array.Empty<string>(),
                        filled ? new InventoryItem(Guid.NewGuid(), "fixture.ore", 3, 1, Array.Empty<InventoryPolicy>()) : null))
                    .ToArray());
        }
    }
}
