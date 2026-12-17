using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Editor.Ui;
using Mmorpg.Client.Networking;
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

        [Test]
        public void TheBarKeepsTheIconBehindCooldownAndClearsItWhenTheSlotEmpties()
        {
            JoinWithBar(Mend, "", "", "", "", "", "", "", "", "");
            // Edit Mode has no HUD update to show the bar after joining.
            hud.Bar.gameObject.SetActive(true);
            var slot = hud.Bar[0];
            var icon = theme.AbilityIcon(Mend);
            Assert.That(icon, Is.Not.Null);
            slot.ApplyState(new AbilitySlotState(AbilitySlotStatus.OnCooldown, 5f, 0.5f));
            Assert.That(slot.IconSprite, Is.SameAs(icon));
            Assert.That(slot.SecondsText, Is.EqualTo("5"));
            Assert.That(slot.SweepFraction, Is.EqualTo(0.5f));
            slot.ApplyState(AbilitySlotState.Of(AbilitySlotStatus.Ready));
            Assert.That(slot.TileColor, Is.EqualTo(Color.white));
            Assert.That(slot.AreInitialsVisible, Is.False);
            Assert.That(slot.KeyLabel, Is.EqualTo("1"));

            slot.SetAbility("FB", AbilityBarPresentation.MagicColor);
            Assert.That(slot.IconSprite, Is.Null);
            Assert.That(slot.Initials, Is.EqualTo("FB"));
            Assert.That(slot.AreInitialsVisible, Is.True);
            slot.SetAbility(null, default, icon);
            slot.SetAbility(null, default);
            Assert.That(slot.IconSprite, Is.Null);
            Assert.That(slot.Status, Is.EqualTo(AbilitySlotStatus.Empty));
        }

        // Every ability of the catalog in ordinal id order, each with its illustrated tile, its
        // name, and its cost, cast time, and cooldown; a catalog that is missing lists nothing and
        // says so.
        [Test]
        public void TheWindowListsEveryAbilityWithItsCostCastAndCooldown()
        {
            manager.Press(UiCommand.ToggleAbilities, null);

            Assert.That(window.Rows.Select(row => row.Ability.Id), Is.EqualTo(new[] { FireBolt, HeavyStrike, Mend }));
            Assert.That(window.Rows.Select(row => row.NameText.text), Is.EqualTo(new[] { "Fire Bolt", "Heavy Strike", "Mend" }));
            Assert.That(window.Rows.Select(row => row.Initials), Has.All.Empty);
            foreach (var row in window.Rows)
            {
                var image = row.Tile.Find("Icon").GetComponent<Image>();
                Assert.That(image.sprite, Is.Not.Null);
                Assert.That(image.sprite, Is.SameAs(theme.AbilityIcon(row.Ability.Id)));
                Assert.That(image.color, Is.EqualTo(Color.white));
                Assert.That(image.transform.Find("Initials").gameObject.activeSelf, Is.False);
            }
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
            Assert.That(hud.AbilityDrag.ActivePayload.Id, Is.EqualTo(FireBolt));
            Assert.That(hud.AbilityDrag.GhostRect, Is.Not.Null, "The tile follows the pointer.");
            Assert.That(hud.AbilityDrag.GhostRect.Find("Icon").GetComponent<Image>().sprite, Is.SameAs(row.Icon));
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
            Assert.That(hud.Bar[3].IconSprite, Is.Null, "Nothing changes before the worker sends the bar.");

            AnswerLastChange();
            Assert.That(hud.Bar[3].IconSprite, Is.SameAs(theme.AbilityIcon(FireBolt)));
            Assert.That(hud.Bar[3].Initials, Is.Empty);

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
            Assert.That(hud.AbilityDrag.GhostRect.Find("Icon").GetComponent<Image>().sprite, Is.SameAs(theme.AbilityIcon(HeavyStrike)));
            Assert.That(hud.Bar[0].DropHighlight, Is.EqualTo(AbilityDropHighlight.None), "The slot the ability left.");
            Assert.That(hud.Bar[9].DropHighlight, Is.EqualTo(AbilityDropHighlight.Target));
            Assert.That(source.GetComponent<CanvasGroup>().alpha, Is.EqualTo(AbilityDragSource.DraggedAlpha), "The slot fades while dragged.");

            Target(9).OnDrop(pointer);
            source.OnEndDrag(pointer);
            Assert.That(source.GetComponent<CanvasGroup>().alpha, Is.EqualTo(1f));
            Assert.That(SentBars().Single(), Is.EqualTo(new[] { Mend, "", FireBolt, "", "", "", "", "", "", HeavyStrike }));

            // Onto an empty slot, the ability moves there.
            AnswerLastChange();
            Assert.That(hud.Bar[0].IconSprite, Is.SameAs(theme.AbilityIcon(Mend)));
            Assert.That(hud.Bar[9].IconSprite, Is.SameAs(theme.AbilityIcon(HeavyStrike)));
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
            Assert.That(hud.Bar[1].IconSprite, Is.Null);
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

        // A source shows fully again as soon as its drag is cancelled, while the button is still
        // held: by Escape, a right click, the window closing, or a stored bar that changed the
        // slot the drag picked up.
        [Test]
        public void ACancelledDragShowsItsSourceFullyAtOnce()
        {
            JoinWithBar(HeavyStrike, FireBolt, "", "", "", "", "", "", "", "");
            manager.Press(UiCommand.ToggleAbilities, null);

            void Cancelled(AbilityDragSource source, System.Action cancel, string path)
            {
                var pointer = Pointer();
                var group = source.GetComponent<CanvasGroup>();
                source.OnBeginDrag(pointer);
                Assert.That(hud.AbilityDrag.IsDragging, Is.True, path);
                Assert.That(group.alpha, Is.EqualTo(AbilityDragSource.DraggedAlpha), path);
                cancel();
                Assert.That(hud.AbilityDrag.IsDragging, Is.False, path);
                Assert.That(group.alpha, Is.EqualTo(1f), path + " restores the source before the release.");
                source.OnEndDrag(pointer);
                Assert.That(group.alpha, Is.EqualTo(1f), path);
            }

            Cancelled(window.Rows[1].Tile.GetComponent<AbilityDragSource>(), () => manager.Press(UiCommand.Cancel, null), "Escape");
            Cancelled(Source(0), () => hud.AbilityDrag.CancelByRightClick(), "A right click");
            hud.AbilityDrag.ReleaseRightButton();
            Cancelled(Source(0), () => window.SetOpen(false), "Closing the window");
            window.SetOpen(true);
            Cancelled(Source(1), () => harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(
                new[] { HeavyStrike, Mend, "", "", "", "", "", "", "", "" }))), "A stored bar that changed the slot");
            Assert.That(SentBars(), Is.Empty);
        }

        // A right click that cancels a drag keeps the pointer until its button is released, so
        // its click never reaches a slot of the inventory windows under the pointer, which take no
        // click while the drag holds the pointer.
        [Test]
        public void TheRightClickThatCancelsADragClicksNoInventorySlot()
        {
            JoinWithBar(HeavyStrike, "", "", "", "", "", "", "", "", "");
            manager.Press(UiCommand.ToggleAbilities, null);
            var inventory = new GameObject("InventoryDrag");
            try
            {
                var itemDrag = inventory.AddComponent<InventoryDragCoordinator>();
                itemDrag.WatchOtherDrag(() => hud.AbilityDrag.IsDragging, () => hud.AbilityDrag.CapturesPointer);
                var slot = new GameObject("Slot").AddComponent<InventorySlotClicks>();
                slot.transform.SetParent(inventory.transform, false);
                var rightClicks = 0;
                slot.Configure(itemDrag, null, () => rightClicks++, null, null);
                var right = Pointer();
                right.button = PointerEventData.InputButton.Right;
                slot.ShiftOverride = false;
                slot.OnPointerClick(right);
                Assert.That(rightClicks, Is.EqualTo(1), "Without a drag the slot takes the click.");

                Source(0).OnBeginDrag(Pointer());
                Assert.That(itemDrag.IsOtherDragRunning, Is.True);
                hud.AbilityDrag.CancelByRightClick();
                Assert.That(hud.AbilityDrag.IsDragging, Is.False);
                Assert.That(hud.AbilityDrag.CapturesPointer, Is.True, "The right button is still down.");
                Assert.That(itemDrag.OtherDragHoldsPointer, Is.True);
                slot.OnPointerClick(right);
                Assert.That(rightClicks, Is.EqualTo(1), "The cancelling click equips, moves, or sells nothing.");

                hud.AbilityDrag.ReleaseRightButton();
                Assert.That(hud.AbilityDrag.CapturesPointer, Is.True, "Held through the frame of the release.");
                Assert.That(SentBars(), Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(inventory);
            }
        }

        // No tooltip shows while an ability is dragged, neither an item's nor an ability's, and
        // the dragged tile draws over the tooltip's canvas children.
        [Test]
        public void NoTooltipShowsWhileAnAbilityIsDragged()
        {
            JoinWithBar(HeavyStrike, "", "", "", "", "", "", "", "", "");
            manager.Press(UiCommand.ToggleAbilities, null);
            var overlay = UiCanvas.Create(host.transform, "Overlay", UiLayer.Tooltips, false);
            var overlayRoot = (RectTransform)overlay.transform;
            var itemDrag = overlay.gameObject.AddComponent<InventoryDragCoordinator>();
            itemDrag.WatchOtherDrag(() => hud.AbilityDrag.IsDragging, () => hud.AbilityDrag.CapturesPointer);
            var tooltip = InventoryTooltipView.Create(theme, overlayRoot, itemDrag);
            hud.AbilityDrag.Configure(theme, () => overlayRoot);
            var item = new object();

            tooltip.Show(item, "Iron Sword", new Vector2(100f, 100f));
            Assert.That(tooltip.IsVisible, Is.True);
            tooltip.Hide(item);

            var pointer = Pointer();
            window.Rows[0].Tile.GetComponent<AbilityDragSource>().OnBeginDrag(pointer);
            tooltip.Show(item, "Iron Sword", new Vector2(100f, 100f));
            Assert.That(tooltip.IsVisible, Is.False, "An item's tooltip waits for the drag to end.");
            window.ShowTooltip(window.Rows[1], tooltip);
            Assert.That(tooltip.IsVisible, Is.False, "A row's tooltip waits for the drag to end.");
            tooltip.ShowAbove(hud.Bar[0], "Heavy Strike", hud.Bar[0].Rect, hud.MessageLine.Rect, CombatHud.TooltipGap);
            Assert.That(tooltip.IsVisible, Is.False, "A slot's tooltip waits for the drag to end.");

            var ghost = hud.AbilityDrag.GhostRect;
            Assert.That(ghost.parent, Is.SameAs(overlayRoot));
            tooltip.transform.SetAsLastSibling();
            hud.AbilityDrag.Move(pointer);
            Assert.That(ghost.GetSiblingIndex(), Is.EqualTo(overlayRoot.childCount - 1), "The tile draws over the tooltip.");
            hud.AbilityDrag.Cancel();
        }

        // A slot's drag holds the ability it picked up: a new bar from the worker that changes
        // the slot ends the drag without a change, and a plan for a slot whose ability is no
        // longer the dragged one is refused.
        [Test]
        public void ASlotDragEndsWhenTheWorkerChangesItsSlot()
        {
            JoinWithBar(HeavyStrike, FireBolt, "", "", "", "", "", "", "", "");
            manager.Press(UiCommand.ToggleAbilities, null);
            var source = Source(0);
            var pointer = Pointer();
            source.OnBeginDrag(pointer);
            Assert.That(hud.AbilityDrag.IsDragging, Is.True);

            // Another slot changing leaves the drag.
            harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(
                new[] { HeavyStrike, "", "", "", "", "", "", "", "", "" })));
            Assert.That(hud.AbilityDrag.IsDragging, Is.True);

            harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(
                new[] { Mend, "", "", "", "", "", "", "", "", "" })));
            Assert.That(hud.AbilityDrag.IsDragging, Is.False, "The slot no longer holds Heavy Strike.");
            Target(5).OnDrop(pointer);
            source.OnEndDrag(pointer);
            Assert.That(SentBars(), Is.Empty);

            var bar = AbilityBar.FromSlots(new[] { Mend, "", "", "", "", "", "", "", "", "" });
            Assert.That(AbilityBarDrop.TryPlan(bar, AbilityDragPayload.ForBarSlot(0, HeavyStrike), 5, out _), Is.False);
            Assert.That(AbilityBarDrop.TryPlan(bar, AbilityDragPayload.ForBarSlot(0, HeavyStrike), AbilityBarDrop.Outside, out _), Is.False);
            Assert.That(AbilityBarDrop.TryPlan(bar, AbilityDragPayload.ForBarSlot(0, Mend), 5, out var swapped), Is.True);
            Assert.That(swapped[5], Is.EqualTo(Mend));
        }

        // The window stands right of the centre column, inside the screen at every supported
        // size: below the frames and the top at which the windows start, above the rise of a
        // gained experience label, and clear of the interaction panel, the game messages, the
        // bar, its message line, and the cast bar, so the character, its fights, and the bar stay in view and a
        // drag to the bar is short. Its rows show whole at a readable size. The tooltip of the
        // first and the last row stands inside the screen, the gap from the window's edge on the
        // side with room, never over the window, the bar, the message line, or the cast bar. Every root canvas
        // lays out on the size its own CanvasScaler gives that screen.
        [TestCase(1280, 720)]
        [TestCase(1920, 1080)]
        [TestCase(2560, 1080)]
        [TestCase(3840, 2160)]
        [TestCase(1024, 768)]
        public void TheWindowFitsBesideTheCentreColumnAt(int screenWidth, int screenHeight)
        {
            var tooltips = UiCanvas.Create(host.transform, "Tooltips", UiLayer.Tooltips, false);
            var tooltip = InventoryTooltipView.Create(theme, (RectTransform)tooltips.transform, null);
            var panels = UiCanvas.Create(host.transform, "Panels", UiLayer.Panels, false);
            var interaction = UiFactory.Create(TemporaryWorldInteractionPanel.PanelName, panels.transform);
            interaction.sizeDelta = new Vector2(0f, 220f);
            var messages = UiCanvas.Create(host.transform, "Messages", UiLayer.GameMessages, false);
            var messagePanel = UiFactory.Create(TemporaryGameMessagePanel.PanelName, messages.transform);
            messagePanel.sizeDelta = new Vector2(0f, 120f);
            var progression = new ProgressionClientState();
            var experience = new GameObject("ExperienceBar");
            experience.transform.SetParent(host.transform, false);
            var experienceBar = experience.AddComponent<ExperienceBar>();
            experienceBar.Initialize(theme, progression, texts);
            experienceBar.Begin();
            progression.Apply(new RealtimeOwnerProgressionChanged(199, 12345678, 13900000, 196, 0, 0, RealtimeProgressionChangeReason.Snapshot));
            progression.Apply(new RealtimeOwnerProgressionChanged(199, 12345698, 13900000, 196, 20, 0, RealtimeProgressionChangeReason.MobKill));
            Assert.That(experienceBar.GainTexts(), Has.Count.EqualTo(1));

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
            TemporaryWorldInteractionPanel.Place(interaction);
            TemporaryGameMessagePanel.Place(messagePanel, theme);
            window.SetOpen(true);
            var screen = new Rect(Vector2.zero, canvasSize);
            var shown = CanvasRect(window.Window.Rect);
            var gain = CanvasRect(experience.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == "ExperienceGained"));
            var gainTravel = Rect.MinMaxRect(gain.xMin, gain.yMin, gain.xMax, gain.yMax + ExperienceBarPresentation.GainRise);
            var pieces = new Dictionary<string, Rect>
            {
                ["player frame"] = CanvasRect(hud.PlayerFrame.Root),
                ["target frame"] = CanvasRect(hud.TargetFrame.Root),
                ["ability bar"] = CanvasRect(hud.Bar.Plate),
                ["message line"] = CanvasRect(hud.MessageLine.Rect),
                ["cast bar"] = CanvasRect(hud.CastBar.Rect),
                ["interaction panel"] = CanvasRect(interaction),
                ["game messages"] = CanvasRect(messagePanel),
                ["experience gain"] = gainTravel
            };

            Assert.That(Inside(screen, shown), Is.True, "Window " + shown + " leaves the canvas " + canvasSize);
            foreach (var piece in pieces)
            {
                Assert.That(shown.Overlaps(piece.Value), Is.False, "The window " + shown + " covers the " + piece.Key + " " + piece.Value);
            }

            Assert.That(shown.yMin, Is.EqualTo(HudWindowRoom.Bottom).Within(0.01f));
            Assert.That(shown.yMin, Is.GreaterThanOrEqualTo(gainTravel.yMax));
            Assert.That(shown.xMin, Is.EqualTo((canvasSize.x * 0.5f) + AbilitiesWindow.Left).Within(0.01f), "Right of the centre column.");
            Assert.That(shown.xMin, Is.GreaterThan(pieces["interaction panel"].xMax));
            Assert.That(shown.yMax, Is.LessThanOrEqualTo(canvasSize.y - theme.WindowTop + 0.01f), "Below the frames.");

            // Every row shows whole inside the window, and its texts read at 12 pixels or more.
            var pixels = screenWidth / canvasSize.x;
            Assert.That(AbilitiesWindow.NameSize * pixels, Is.GreaterThanOrEqualTo(MinimumTextPixels), "names");
            Assert.That(AbilitiesWindow.DetailSize * pixels, Is.GreaterThanOrEqualTo(MinimumTextPixels), "details");
            foreach (var row in window.Rows)
            {
                var rowRect = CanvasRect(row.Rect);
                Assert.That(Inside(shown, rowRect), Is.True, row.Ability.Id + " " + rowRect + " leaves the window " + shown);
                Assert.That(row.DetailText.preferredHeight, Is.LessThanOrEqualTo(row.DetailText.rectTransform.rect.height + 0.5f), row.Ability.Id);
            }

            foreach (var row in new[] { window.Rows[0], window.Rows[window.Rows.Count - 1] })
            {
                window.ShowTooltip(row, tooltip);
                Assert.That(tooltip.IsShownBy(row), Is.True);
                var tip = CanvasRect(tooltip.TooltipRect);
                Assert.That(Inside(screen, tip), Is.True, "Tooltip " + tip + " leaves the canvas " + canvasSize);
                Assert.That(tip.Overlaps(shown), Is.False, "The tooltip " + tip + " covers the window " + shown);
                Assert.That(tip.Overlaps(pieces["ability bar"]), Is.False, "The tooltip covers the bar.");
                Assert.That(tip.Overlaps(pieces["message line"]), Is.False, "The tooltip covers the message line.");
                Assert.That(tip.Overlaps(pieces["cast bar"]), Is.False, "The tooltip covers the cast bar.");
                Assert.That(tip.yMin, Is.GreaterThanOrEqualTo(pieces["cast bar"].yMax + AbilitiesWindow.TooltipGap - 0.01f));
                Assert.That(tip.xMax, Is.EqualTo(shown.xMin - AbilitiesWindow.TooltipGap).Within(0.01f), "Left of the window, the gap from its edge.");
                tooltip.Hide(row);
            }

            progression.Dispose();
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
