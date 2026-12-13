using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Editor.Ui;
using Mmorpg.Client.Ui;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Mmorpg.Client.Tests.EditMode
{
    // The Abilities window and the drag and drop of the ability bar. The window lists every ability
    // of the catalog with its cost, cast time, and cooldown, and opens and closes with K, Escape,
    // and its close button on the window manager's stack. An ability dragged from the window onto
    // a slot goes there and replaces what was there; a slot dragged onto another trades places
    // with it, and one dropped beside the bar empties. Every drop is one intent with the whole
    // bar, the bar changes only when the worker sends it, and a drop while a change waits, or a
    // refused change, says why on the message line. The bar's slots drag only while the window is
    // open; a press without a drag still uses the slot, and a drag never does. Escape and closing
    // the window cancel a drag. The layout test checks the window at the five supported screen
    // sizes: inside the screen, below the frames, above the bar and its message line, with
    // readable rows, and with the tooltip of a row beside it.
    public sealed class AbilitiesWindowTests
    {
        private const string FireBolt = "ability.fire_bolt";
        private const string HeavyStrike = "ability.heavy_strike";
        private const string Mend = "ability.mend";

        // The smallest pixel size at which the HUD's labels stay readable.
        private const float MinimumTextPixels = 12f;

        private TextCatalog texts;
        private ClientAbilityCatalog catalog;
        private RealtimeHubHarness harness;
        private GameObject eventSystemObject;
        private GameObject host;
        private UiTheme theme;
        private UiWindowManager manager;
        private AbilityClientController abilities;
        private CombatHud hud;
        private AbilitiesWindow window;
        private Sprite sweepSprite;

        [OneTimeSetUp]
        public void LoadCatalog()
        {
            texts = FixtureTexts.CombatHud();
            catalog = AbilityBarTests.Load(texts);
        }

        [SetUp]
        public void SetUp()
        {
            theme = AssetDatabase.LoadAssetAtPath<UiTheme>(UiThemeBuilder.ThemePath);
            Assert.That(theme, Is.Not.Null, UiThemeBuilder.ThemePath);
            harness = new RealtimeHubHarness();
            eventSystemObject = new GameObject("EventSystem", typeof(EventSystem));
            host = new GameObject("Abilities");
            manager = host.AddComponent<UiWindowManager>();
            manager.Initialize(theme, texts, null);
            abilities = host.AddComponent<AbilityClientController>();
            abilities.Initialize(harness.Hub.Combat, harness.Hub.Session, harness.Hub.Movement);
            hud = host.AddComponent<CombatHud>();
            hud.Initialize(theme, null, null, abilities, catalog, null, null, null, null, null, null, null, null, null, texts);
            hud.Begin();
            sweepSprite = hud.Bar.SweepSprite;
            var windowObject = new GameObject("AbilitiesWindow");
            windowObject.transform.SetParent(host.transform, false);
            window = windowObject.AddComponent<AbilitiesWindow>();
            window.Initialize(theme, manager, catalog, hud, null, texts);
            window.Begin();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(eventSystemObject);
            harness.Dispose();
            if (sweepSprite != null)
            {
                Object.DestroyImmediate(sweepSprite);
            }
        }

        // Every ability of the catalog in ordinal id order, each with its initials on its tile, its
        // name, and its cost, cast time, and cooldown; a catalog that is missing lists nothing and
        // says so.
        [Test]
        public void TheWindowListsEveryAbilityWithItsCostCastAndCooldown()
        {
            manager.Press(UiCommand.ToggleAbilities, null);

            Assert.That(window.Rows.Select(row => row.Ability.Id), Is.EqualTo(new[] { FireBolt, HeavyStrike, Mend }));
            Assert.That(window.Rows.Select(row => row.NameText.text), Is.EqualTo(new[] { "Fire Bolt", "Heavy Strike", "Mend" }));
            Assert.That(window.Rows.Select(row => row.Initials), Is.EqualTo(new[] { "FB", "HS", "ME" }));
            Assert.That(
                window.Rows.Select(row => row.DetailText.text),
                Is.EqualTo(new[]
                {
                    "12 Mana, 2 s cast, 8 s cooldown",
                    "No cost, Instant, 12 s cooldown",
                    "15 Mana, 2 s cast, 10 s cooldown"
                }));
            Assert.That(window.Window.Title.text, Is.EqualTo("ABILITIES"));
            Assert.That(BodyTexts(window), Does.Contain(texts.Get("ui/abilities/window-hint")));

            var empty = new GameObject("EmptyWindow").AddComponent<AbilitiesWindow>();
            try
            {
                empty.Initialize(theme, null, null, null, null, texts);
                empty.Begin();
                empty.SetOpen(true);
                Assert.That(empty.Rows, Is.Empty);
                Assert.That(BodyTexts(empty), Does.Contain(texts.Get("ui/abilities/window-empty")));
            }
            finally
            {
                Object.DestroyImmediate(empty.gameObject);
            }
        }

        // K opens and closes the window on the window manager's stack; Escape and the close
        // button close it, and only while it is open can the bar's slots be dragged.
        [Test]
        public void KEscapeAndTheCloseButtonOpenAndCloseTheWindow()
        {
            Assert.That(window.IsOpen, Is.False);
            Assert.That(hud.CanRearrangeBar, Is.False);

            manager.Press(UiCommand.ToggleAbilities, null);
            Assert.That(window.IsOpen, Is.True);
            Assert.That(hud.CanRearrangeBar, Is.True);
            Assert.That(manager.Top, Is.Not.Null);
            Assert.That(manager.Top.Name, Is.EqualTo(AbilitiesWindow.WindowName));
            Assert.That(manager.Top.Layer, Is.EqualTo(UiLayer.Windows));

            manager.Press(UiCommand.ToggleAbilities, null);
            Assert.That(window.IsOpen, Is.False);
            Assert.That(manager.OpenEntries, Is.Empty);
            Assert.That(hud.CanRearrangeBar, Is.False);

            manager.Press(UiCommand.ToggleAbilities, null);
            manager.Press(UiCommand.Cancel, null);
            Assert.That(window.IsOpen, Is.False, "Escape closes it.");

            manager.Press(UiCommand.ToggleAbilities, null);
            var close = window.Window.GetComponentsInChildren<Button>(true).Single(button => button.name == "Close");
            close.onClick.Invoke();
            Assert.That(window.IsOpen, Is.False, "The close button closes it.");
            Assert.That(hud.CanRearrangeBar, Is.False);
        }

        // An ability dragged from the window onto an empty slot goes there, and onto a slot with
        // an ability replaces it. While it is dragged, its tile follows the pointer and every slot
        // glows, the one under the pointer more. Each drop is one intent with the whole bar, and
        // the slots change only when the worker sends the stored bar.
        [Test]
        public void AnAbilityFromTheWindowGoesIntoTheSlotItLandsOn()
        {
            JoinWithBar(HeavyStrike, "", "", "", "", "", "", "", "", "");
            manager.Press(UiCommand.ToggleAbilities, null);
            var row = window.Rows.Single(candidate => candidate.Ability.Id == FireBolt);
            var source = row.Tile.GetComponent<AbilityDragSource>();
            var pointer = Pointer();
            pointer.pointerDrag = source.gameObject;

            source.OnInitializePotentialDrag(pointer);
            Assert.That(pointer.pointerDrag, Is.Not.Null, "A row's tile always drags.");
            source.OnBeginDrag(pointer);
            Assert.That(hud.AbilityDrag.IsDragging, Is.True);
            Assert.That(hud.AbilityDrag.ActivePayload.AbilityId, Is.EqualTo(FireBolt));
            Assert.That(hud.AbilityDrag.GhostRect, Is.Not.Null, "The tile follows the pointer.");
            Assert.That(hud.AbilityDrag.GhostRect.GetComponentInChildren<TMPro.TextMeshProUGUI>().text, Is.EqualTo("FB"));
            Assert.That(Highlights(), Has.All.EqualTo(AbilityDropHighlight.Target), "Every slot takes an ability from the window.");

            var target = Target(3);
            target.OnPointerEnter(pointer);
            Assert.That(hud.Bar[3].DropHighlight, Is.EqualTo(AbilityDropHighlight.Hovered));
            Assert.That(hud.Bar[2].DropHighlight, Is.EqualTo(AbilityDropHighlight.Target));
            target.OnDrop(pointer);
            source.OnEndDrag(pointer);

            Assert.That(hud.AbilityDrag.IsDragging, Is.False);
            Assert.That(hud.AbilityDrag.GhostRect, Is.Null);
            Assert.That(Highlights(), Has.All.EqualTo(AbilityDropHighlight.None));
            Assert.That(SentBars().Single(), Is.EqualTo(new[] { HeavyStrike, "", "", FireBolt, "", "", "", "", "", "" }));
            Assert.That(hud.Bar[3].Initials, Is.Empty, "Nothing changes before the worker sends the bar.");

            AnswerLastChange();
            Assert.That(hud.Bar[3].Initials, Is.EqualTo("FB"));

            // Onto a slot with an ability, the dragged one replaces it.
            Drag(window.Rows.Single(candidate => candidate.Ability.Id == Mend).Tile.GetComponent<AbilityDragSource>(), 0);
            Assert.That(SentBars().Last(), Is.EqualTo(new[] { Mend, "", "", FireBolt, "", "", "", "", "", "" }));
            Assert.That(SentBars(), Has.Count.EqualTo(2));
        }

        // With the window open, a slot dropped on another trades places with it in one change, and
        // the slot it left takes no drop of its own ability.
        [Test]
        public void ASlotDroppedOnAnotherTradesPlacesWithIt()
        {
            JoinWithBar(HeavyStrike, "", FireBolt, "", "", "", "", "", "", Mend);
            manager.Press(UiCommand.ToggleAbilities, null);
            var source = Source(0);
            var pointer = Pointer();
            pointer.pointerDrag = source.gameObject;

            source.OnInitializePotentialDrag(pointer);
            Assert.That(pointer.pointerDrag, Is.Not.Null);
            source.OnBeginDrag(pointer);
            Assert.That(hud.AbilityDrag.ActivePayload.SourceSlotIndex, Is.EqualTo(0));
            Assert.That(hud.Bar[0].DropHighlight, Is.EqualTo(AbilityDropHighlight.None), "The slot the ability left.");
            Assert.That(hud.Bar[9].DropHighlight, Is.EqualTo(AbilityDropHighlight.Target));
            Assert.That(source.GetComponent<CanvasGroup>().alpha, Is.EqualTo(AbilityDragSource.DraggedAlpha), "The slot fades while dragged.");

            Target(9).OnDrop(pointer);
            source.OnEndDrag(pointer);
            Assert.That(source.GetComponent<CanvasGroup>().alpha, Is.EqualTo(1f));
            Assert.That(SentBars().Single(), Is.EqualTo(new[] { Mend, "", FireBolt, "", "", "", "", "", "", HeavyStrike }));

            // Onto an empty slot, the ability moves there.
            AnswerLastChange();
            Drag(Source(2), 5);
            Assert.That(SentBars().Last(), Is.EqualTo(new[] { Mend, "", "", "", "", FireBolt, "", "", "", HeavyStrike }));
        }

        // A slot dropped anywhere that is not a slot empties. A slot released over itself, which
        // the event system reports as a click and not a drop, changes nothing and does not use the
        // ability; an ability from the window dropped beside the bar changes nothing.
        [Test]
        public void ASlotDroppedBesideTheBarEmptiesAndOneDroppedOnItselfStays()
        {
            JoinWithBar(HeavyStrike, FireBolt, "", "", "", "", "", "", "", "");
            manager.Press(UiCommand.ToggleAbilities, null);
            var clicks = new List<int>();
            hud.Bar[1].Clicked += clicks.Add;

            // Released over its own slot: the click of a drag is ignored, the end gives the drag
            // to the slot, and the plan changes nothing.
            var source = Source(1);
            var pointer = Pointer();
            source.OnInitializePotentialDrag(pointer);
            source.OnBeginDrag(pointer);
            pointer.dragging = true;
            pointer.pointerCurrentRaycast = new RaycastResult { gameObject = hud.Bar[1].gameObject };
            hud.Bar[1].OnPointerClick(pointer);
            source.OnEndDrag(pointer);
            Assert.That(clicks, Is.Empty, "A drag never uses the ability.");
            Assert.That(hud.AbilityDrag.IsDragging, Is.False);
            Assert.That(SentBars(), Is.Empty);

            // Released over the world, or a window, beside every slot.
            pointer = Pointer();
            source.OnInitializePotentialDrag(pointer);
            source.OnBeginDrag(pointer);
            pointer.pointerCurrentRaycast = new RaycastResult { gameObject = window.Rows[0].gameObject };
            source.OnEndDrag(pointer);
            Assert.That(SentBars().Single(), Is.EqualTo(new[] { HeavyStrike, "", "", "", "", "", "", "", "", "" }));

            // An ability from the window dropped beside the bar.
            AnswerLastChange();
            var row = window.Rows[0].Tile.GetComponent<AbilityDragSource>();
            pointer = Pointer();
            row.OnBeginDrag(pointer);
            row.OnEndDrag(pointer);
            Assert.That(hud.AbilityDrag.IsDragging, Is.False);
            Assert.That(SentBars(), Has.Count.EqualTo(1));
        }

        // A press and release without a drag uses the slot, with the window open or closed. With
        // the window closed, a slot never starts a drag, so a fight never rearranges the bar.
        [Test]
        public void APressWithoutADragUsesTheSlotAndAClosedWindowLocksTheBar()
        {
            JoinWithBar(HeavyStrike, "", "", "", "", "", "", "", "", "");
            var clicks = new List<int>();
            hud.Bar[0].Clicked += clicks.Add;
            var source = Source(0);

            var pointer = Pointer();
            pointer.pointerDrag = source.gameObject;
            source.OnInitializePotentialDrag(pointer);
            Assert.That(pointer.pointerDrag, Is.Null, "The window is closed, so the slot has no drag.");
            source.OnBeginDrag(pointer);
            Assert.That(hud.AbilityDrag.IsDragging, Is.False);
            hud.Bar[0].OnPointerClick(Pointer());
            Assert.That(clicks, Is.EqualTo(new[] { 0 }));

            manager.Press(UiCommand.ToggleAbilities, null);
            pointer = Pointer();
            pointer.pointerDrag = source.gameObject;
            source.OnInitializePotentialDrag(pointer);
            Assert.That(pointer.pointerDrag, Is.SameAs(source.gameObject));
            hud.Bar[0].OnPointerClick(Pointer());
            Assert.That(clicks, Is.EqualTo(new[] { 0, 0 }), "Without a drag the press still uses the slot.");

            // An empty slot and a right button never drag.
            pointer = Pointer();
            pointer.pointerDrag = Source(4).gameObject;
            Source(4).OnInitializePotentialDrag(pointer);
            Assert.That(pointer.pointerDrag, Is.Null);
            pointer = Pointer();
            pointer.button = PointerEventData.InputButton.Right;
            pointer.pointerDrag = source.gameObject;
            source.OnInitializePotentialDrag(pointer);
            Assert.That(pointer.pointerDrag, Is.Null);
            Assert.That(SentBars(), Is.Empty);
        }

        // While a change waits for the worker's answer, a drop is refused with the busy text and
        // sends nothing; a change the worker refuses says why. Neither changes the slots.
        [Test]
        public void ADropWhileAChangeWaitsAndARefusedChangeSayWhy()
        {
            JoinWithBar(HeavyStrike, "", "", "", "", "", "", "", "", "");
            manager.Press(UiCommand.ToggleAbilities, null);
            Drag(window.Rows[0].Tile.GetComponent<AbilityDragSource>(), 1);
            Assert.That(abilities.IsBarChangePending, Is.True);

            Drag(window.Rows[2].Tile.GetComponent<AbilityDragSource>(), 2);
            Assert.That(SentBars(), Has.Count.EqualTo(1), "A refused drop sends nothing.");
            Assert.That(hud.MessageText, Is.EqualTo("Your ability bar is still being saved."));

            harness.Deliver(RealtimeProtocol.EncodeAbilityBarIntentResult(new RealtimeAbilityBarIntentResult(
                SentIntents().Single().OperationId,
                false,
                new RealtimeError(RealtimeAbilityBarErrorCodes.Invalid, "The ability is not in the catalog."))));
            Assert.That(hud.MessageText, Is.EqualTo("That ability cannot go on your bar."));
            Assert.That(hud.Bar[1].Initials, Is.Empty);
        }

        // Escape and a cancel put a dragged ability back: nothing is sent, and Escape cancels the
        // drag before it closes the window. Closing the window cancels a slot's drag.
        [Test]
        public void EscapeAndClosingTheWindowCancelADrag()
        {
            JoinWithBar(HeavyStrike, "", "", "", "", "", "", "", "", "");
            manager.Press(UiCommand.ToggleAbilities, null);
            var source = window.Rows[1].Tile.GetComponent<AbilityDragSource>();
            var pointer = Pointer();
            source.OnBeginDrag(pointer);
            Assert.That(hud.AbilityDrag.CapturesPointer, Is.True, "The world does not take the pointer while a drag runs.");

            manager.Press(UiCommand.Cancel, null);
            Assert.That(hud.AbilityDrag.IsDragging, Is.False);
            Assert.That(window.IsOpen, Is.True, "Escape cancelled the drag and closed nothing.");
            Target(4).OnDrop(pointer);
            source.OnEndDrag(pointer);
            Assert.That(Highlights(), Has.All.EqualTo(AbilityDropHighlight.None));

            var slot = Source(0);
            pointer = Pointer();
            slot.OnBeginDrag(pointer);
            Assert.That(hud.AbilityDrag.IsDragging, Is.True);
            hud.AbilityDrag.Cancel();
            slot.OnEndDrag(pointer);

            slot.OnBeginDrag(Pointer());
            window.SetOpen(false);
            Assert.That(hud.AbilityDrag.IsDragging, Is.False, "Closing the window cancels the slot's drag.");
            slot.OnEndDrag(Pointer());
            Assert.That(SentBars(), Is.Empty);
        }

        // The window stands at the bottom centre, inside the screen, below the frames at the top
        // and above the bar and its message line, so the bar stays in view and a drag to it is
        // short, and beside the game messages; its rows draw at a readable size, and the tooltip of a row stands beside the row,
        // inside the screen, and never over the row's tile. Every root canvas lays out on the size
        // its own CanvasScaler gives that screen.
        [TestCase(1280, 720)]
        [TestCase(1920, 1080)]
        [TestCase(2560, 1080)]
        [TestCase(3840, 2160)]
        [TestCase(1024, 768)]
        public void TheWindowFitsAboveTheBarAt(int screenWidth, int screenHeight)
        {
            var tooltips = UiCanvas.Create(host.transform, "Tooltips", UiLayer.Tooltips, false);
            var tooltip = InventoryTooltipView.Create(theme, (RectTransform)tooltips.transform, null);
            var messages = UiCanvas.Create(host.transform, "Messages", UiLayer.GameMessages, false);
            var messagePanel = UiFactory.Create(TemporaryGameMessagePanel.PanelName, messages.transform);
            messagePanel.sizeDelta = new Vector2(0f, 120f);
            var rootCanvases = host.GetComponentsInChildren<Canvas>(true)
                .Where(canvas => canvas.transform.parent.GetComponentInParent<Canvas>(true) == null)
                .ToArray();
            var canvasSize = CanvasSize(rootCanvases[0].GetComponent<CanvasScaler>(), screenWidth, screenHeight);
            foreach (var canvas in rootCanvases)
            {
                Assert.That(CanvasSize(canvas.GetComponent<CanvasScaler>(), screenWidth, screenHeight), Is.EqualTo(canvasSize), canvas.name);
                canvas.renderMode = RenderMode.WorldSpace;
                var rect = (RectTransform)canvas.transform;
                rect.localScale = Vector3.one;
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition3D = new Vector3(canvasSize.x * 0.5f, canvasSize.y * 0.5f, 0f);
                rect.sizeDelta = canvasSize;
            }

            hud.Bar.Fit();
            TemporaryGameMessagePanel.Place(messagePanel);
            window.SetOpen(true);
            var screen = new Rect(Vector2.zero, canvasSize);
            var shown = CanvasRect(window.Window.Rect);
            var bar = CanvasRect(hud.Bar.Plate);
            var messageLine = CanvasRect(hud.MessageLine.Rect);
            Assert.That(Inside(screen, shown), Is.True, "Window " + shown + " leaves the canvas " + canvasSize);
            Assert.That(shown.Overlaps(bar), Is.False, "The bar stays in view.");
            Assert.That(shown.Overlaps(messageLine), Is.False, "Refusals stay in view.");
            Assert.That(shown.yMin, Is.EqualTo(AbilitiesWindow.Bottom).Within(0.01f));
            Assert.That(shown.yMax, Is.LessThanOrEqualTo(canvasSize.y - theme.WindowTop + 0.01f), "Below the frames.");
            Assert.That(shown.Overlaps(CanvasRect(hud.PlayerFrame.Root)), Is.False);
            Assert.That(shown.Overlaps(CanvasRect(hud.TargetFrame.Root)), Is.False);
            Assert.That(shown.Overlaps(CanvasRect(messagePanel)), Is.False, "The game messages stay in view.");
            Assert.That(shown.center.x, Is.EqualTo(canvasSize.x * 0.5f).Within(0.01f));

            // Every row shows whole inside the window, and its texts read at 12 pixels or more.
            var pixels = screenWidth / canvasSize.x;
            Assert.That(AbilitiesWindow.NameSize * pixels, Is.GreaterThanOrEqualTo(MinimumTextPixels), "names");
            Assert.That(AbilitiesWindow.DetailSize * pixels, Is.GreaterThanOrEqualTo(MinimumTextPixels), "details");
            foreach (var row in window.Rows)
            {
                var rowRect = CanvasRect(row.Rect);
                Assert.That(Inside(shown, rowRect), Is.True, row.Ability.Id + " " + rowRect + " leaves the window " + shown);
                Assert.That(row.DetailText.preferredHeight, Is.LessThanOrEqualTo(row.DetailText.rectTransform.rect.height + 0.5f), row.Ability.Id);

                tooltip.ShowBeside(row, AbilityTooltip.Text(catalog, row.Ability, default(AbilityTooltip.Inputs), theme), row.Rect, AbilitiesWindow.TooltipGap);
                var tip = CanvasRect(tooltip.TooltipRect);
                Assert.That(Inside(screen, tip), Is.True, "Tooltip " + tip + " leaves the canvas " + canvasSize);
                Assert.That(tip.Overlaps(CanvasRect(row.Tile)), Is.False, "The tooltip leaves the tile in view.");
                Assert.That(tip.Overlaps(rowRect), Is.False, "Beside the row.");
                tooltip.Hide(row);
            }
        }

        private void JoinWithBar(params string[] slots)
        {
            harness.JoinSession();
            harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(slots)));
        }

        // The worker stores the last bar asked for and answers.
        private void AnswerLastChange()
        {
            var intent = SentIntents().Last();
            harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(intent.Slots)));
            harness.Deliver(RealtimeProtocol.EncodeAbilityBarIntentResult(new RealtimeAbilityBarIntentResult(intent.OperationId, true, null)));
            Assert.That(abilities.IsBarChangePending, Is.False);
        }

        // A drag from a source that ends with a drop on a slot.
        private void Drag(AbilityDragSource source, int slotIndex)
        {
            var pointer = Pointer();
            source.OnInitializePotentialDrag(pointer);
            source.OnBeginDrag(pointer);
            Assert.That(hud.AbilityDrag.IsDragging, Is.True);
            Target(slotIndex).OnPointerEnter(pointer);
            Target(slotIndex).OnDrop(pointer);
            Target(slotIndex).OnPointerExit(pointer);
            source.OnEndDrag(pointer);
            Assert.That(hud.AbilityDrag.IsDragging, Is.False);
        }

        private PointerEventData Pointer()
        {
            return new PointerEventData(eventSystemObject.GetComponent<EventSystem>())
            {
                button = PointerEventData.InputButton.Left,
                position = new Vector2(100f, 100f)
            };
        }

        private AbilityDragSource Source(int slotIndex)
        {
            return hud.Bar[slotIndex].GetComponent<AbilityDragSource>();
        }

        private AbilityDropTarget Target(int slotIndex)
        {
            return hud.Bar[slotIndex].GetComponent<AbilityDropTarget>();
        }

        private AbilityDropHighlight[] Highlights()
        {
            return Enumerable.Range(0, AbilityBar.SlotCount).Select(index => hud.Bar[index].DropHighlight).ToArray();
        }

        private List<string[]> SentBars()
        {
            return SentIntents().Select(intent => intent.Slots.ToArray()).ToList();
        }

        private List<RealtimeAbilityBarIntent> SentIntents()
        {
            var intents = new List<RealtimeAbilityBarIntent>();
            foreach (var sent in harness.Transport.Sent)
            {
                if (RealtimeProtocol.TryReadMessageType(sent.Packet, out var type)
                    && type == RealtimeMessageType.AbilityBarIntent)
                {
                    Assert.That(RealtimeProtocol.TryDecodeAbilityBarIntent(sent.Packet, out var intent, out var error), Is.True, error);
                    intents.Add(intent);
                }
            }

            return intents;
        }

        private static string[] BodyTexts(AbilitiesWindow shown)
        {
            return shown.Window.Body.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true).Select(text => text.text).ToArray();
        }

        // The canvas size of a screen as the canvas's own CanvasScaler computes it.
        private static Vector2 CanvasSize(CanvasScaler scaler, int screenWidth, int screenHeight)
        {
            Assert.That(scaler, Is.Not.Null);
            var reference = scaler.referenceResolution;
            var logWidth = Mathf.Log(screenWidth / reference.x, 2f);
            var logHeight = Mathf.Log(screenHeight / reference.y, 2f);
            var scale = Mathf.Pow(2f, Mathf.Lerp(logWidth, logHeight, scaler.matchWidthOrHeight));
            return new Vector2(screenWidth / scale, screenHeight / scale);
        }

        private static bool Inside(Rect outer, Rect inner)
        {
            const float Tolerance = 0.01f;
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
    }
}
