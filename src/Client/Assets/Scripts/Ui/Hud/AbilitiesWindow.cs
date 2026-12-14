using System;
using System.Collections.Generic;
using Mmorpg.Client.Combat;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // The Abilities window that K opens: every ability of the client's ability catalog, one row
    // each with a tile in the look of a bar slot, the name, and a line with the mana cost, the
    // cast time or Instant, and the cooldown. A row's tile drags its ability onto a slot of the
    // bar, and while the window is open the bar's own slots can be dragged, as
    // SlotBarDragDrop describes. A hover with a mouse shows the ability's tooltip beside the
    // row, on the side of the window with room and above the bar. The window stands right of the
    // centre column, where the character, its fights, the bar, and the interaction panel stay in
    // view, above the rise of a gained experience label, so a drag to the bar stays short; it
    // grows up to the top at which the windows start and scrolls beyond it. It stands on the window
    // manager's stack in the Windows layer like the inventory windows: Escape and its close
    // button close it, a click on it brings it to the top, and K is text while the player types.
    [DisallowMultipleComponent]
    public sealed class AbilitiesWindow : MonoBehaviour
    {
        public const string WindowName = "AbilitiesWindow";
        public const string CanvasName = "AbilitiesCanvas";

        // In canvas units. The texts of a row read at 12 screen pixels or more at 1024x768, and
        // the window fits right of the centre column at 1024x768, whose canvas is about 1663 wide.
        public const float Width = 460f;
        public const float NameSize = 22f;
        public const float DetailSize = 20f;
        public const float RowPadding = 4f;
        public const float RowSpacing = 12f;

        // The window's left edge right of the screen's centre: clear of the centre column, which
        // the interaction panel and the message line above the bar keep, by the column gap that
        // the game messages keep on the other side.
        public const float Left = (TemporaryWorldInteractionPanel.PanelWidth * 0.5f) + TemporaryGameMessagePanel.ColumnGap;

        // The window's bottom above the bottom of the screen: the gap above the highest point a
        // gained experience label reaches beside the column.
        public const float BottomGap = 12f;
        public const float Bottom = CombatHud.ReservedBottom + ExperienceBar.GainReach + BottomGap;

        // Between the window's edge and a row's tooltip beside it, and between the tooltip and
        // the cast bar's place above the bar.
        public const float TooltipGap = 8f;

        private readonly List<AbilityWindowRow> rows = new List<AbilityWindowRow>();
        private UiTheme theme;
        private UiWindowManager windowManager;
        private ClientAbilityCatalog catalog;
        private CombatHud hud;
        private InventoryWindows inventoryWindows;
        private TextCatalog texts = TextCatalog.Empty(TextTableFormat.SourceLocale);
        private RectTransform root;
        private UiWindow window;
        private AbilityWindowRow hoveredRow;
        private InventoryTooltipView shownTooltip;
        private AbilityDragCoordinator subscribedDrag;
        private Vector2 fittedSize = new Vector2(-1f, -1f);
        private bool built;

        public UiWindow Window
        {
            get { return window; }
        }

        public bool IsOpen
        {
            get { return window != null && window.IsOpen; }
        }

        // The rows in the order the window lists them.
        internal IReadOnlyList<AbilityWindowRow> Rows
        {
            get { return rows; }
        }

        // Called by the composition root before the component is activated. The HUD holds the bar
        // that the rows drag onto and its message line; the inventory windows hold the tooltip.
        public void Initialize(
            UiTheme uiTheme,
            UiWindowManager manager,
            ClientAbilityCatalog abilityCatalog,
            CombatHud combatHud,
            InventoryWindows windows,
            TextCatalog uiTexts)
        {
            theme = uiTheme != null ? uiTheme : throw new ArgumentNullException(nameof(uiTheme));
            windowManager = manager;
            catalog = abilityCatalog;
            hud = combatHud;
            inventoryWindows = windows;
            texts = uiTexts ?? throw new ArgumentNullException(nameof(uiTexts));
        }

        public void SetOpen(bool open)
        {
            if (window == null || window.IsOpen == open)
            {
                return;
            }

            if (!open)
            {
                CancelDrag();
                HideTooltip();
            }

            window.SetOpen(open);
            if (hud != null)
            {
                hud.CanRearrangeBar = open;
            }

            if (open)
            {
                BuildRows();
                Fit();
            }
        }

        private void Start()
        {
            Begin();
        }

        // Start builds the window and binds K and Escape; a test that runs it by hand calls it
        // itself.
        internal void Begin()
        {
            if (window != null)
            {
                return;
            }

            BuildUi();
            if (windowManager != null)
            {
                windowManager.SetCommand(UiCommand.ToggleAbilities, Toggle);
                windowManager.AddEscapeHandler(UiEscapeLevel.PointerMode, CancelDrag);
            }
        }

        private void Update()
        {
            if (IsOpen && root.rect.size != fittedSize)
            {
                Fit();
            }

            // The tooltip stays beside the window when the canvas size changes.
            if (hoveredRow != null && shownTooltip != null)
            {
                shownTooltip.PlaceBeside(hoveredRow, window.Rect, hoveredRow.Rect, TooltipClear, TooltipGap);
            }

            SubscribeDrag();
        }

        // The HUD builds its drag in its own Start, which may run after this one.
        private void SubscribeDrag()
        {
            if (subscribedDrag == null && Drag != null)
            {
                subscribedDrag = Drag;
                subscribedDrag.DragStarted += OnDragStarted;
            }
        }

        private void OnDisable()
        {
            if (window != null && window.IsOpen)
            {
                SetOpen(false);
            }
        }

        private void OnDestroy()
        {
            if (windowManager != null)
            {
                windowManager.ClearCommand(UiCommand.ToggleAbilities, Toggle);
                windowManager.RemoveEscapeHandler(CancelDrag);
            }

            if (subscribedDrag != null)
            {
                subscribedDrag.DragStarted -= OnDragStarted;
            }
        }

        // K.
        private void Toggle()
        {
            SetOpen(!IsOpen);
        }

        private AbilityDragCoordinator Drag
        {
            get { return hud != null ? hud.AbilityDrag : null; }
        }

        private InventoryTooltipView Tooltip
        {
            get { return inventoryWindows != null ? inventoryWindows.Tooltip : null; }
        }

        // Escape puts a dragged ability back before it closes a window.
        private bool CancelDrag()
        {
            var drag = Drag;
            if (drag == null || !drag.IsDragging)
            {
                return false;
            }

            drag.Cancel();
            return true;
        }

        // The window grows up to the room between the message line above the bar and the top
        // at which the other windows start, below the frames.
        private void Fit()
        {
            fittedSize = root.rect.size;
            window.SetMaximumHeight(fittedSize.y - Bottom - theme.WindowTop);
            window.FitBody();
        }

        private void BuildUi()
        {
            // The canvas only groups the window, which sorts on a canvas of its own on the
            // window manager's stack, and draws nothing itself, so a click beside the window
            // reaches the world.
            var canvas = UiCanvas.Create(transform, CanvasName, UiLayer.Windows, false);
            root = UiFactory.Create("AbilitiesRoot", canvas.transform);
            UiFactory.Fill(root);
            window = UiWindow.Create(theme, root, WindowName, null, texts.Get("ui/abilities/window-title"), Width);
            window.Place(new Vector2(0.5f, 0f), new Vector2(Left, Bottom));
            window.Rect.pivot = Vector2.zero;
            window.CloseRequested += () => SetOpen(false);
            window.SetOpen(false);
            if (windowManager != null)
            {
                window.Attach(windowManager, UiLayer.Windows);
            }
        }

        // The catalog does not change while the client runs, so the rows are built once, when the
        // window first opens. Every ability is open during development; ability progression
        // decides later which abilities a character has, and so which this window lists.
        private void BuildRows()
        {
            if (built)
            {
                return;
            }

            built = true;
            SubscribeDrag();
            var definitions = catalog != null ? catalog.Definitions : Array.Empty<AbilityDefinition>();
            AddParagraph(texts.Get(definitions.Count > 0 ? "ui/abilities/window-hint" : "ui/abilities/window-empty"));
            for (var index = 0; index < definitions.Count; index++)
            {
                var row = AbilityWindowRow.Create(theme, window.Body, definitions[index], catalog, texts);
                var ability = definitions[index];
                row.Tile.gameObject.AddComponent<AbilityDragSource>().Configure(
                    Drag,
                    (out AbilityDragPayload payload, out string initials, out Color color, out Sprite icon) =>
                    {
                        payload = AbilityDragPayload.ForWindowRow(ability.Id);
                        initials = row.Initials;
                        color = row.TileColor;
                        icon = null;
                        return true;
                    },
                    null);
                row.HoverStarted += OnRowHoverStarted;
                row.HoverEnded += OnRowHoverEnded;
                rows.Add(row);
            }
        }

        private void AddParagraph(string text)
        {
            var paragraph = UiFactory.BodyText(theme, window.Body, "Hint", DetailSize, theme.MutedTextColor, TextAlignmentOptions.TopLeft, text);
            paragraph.textWrappingMode = TextWrappingModes.Normal;
        }

        private void OnRowHoverStarted(AbilityWindowRow row)
        {
            ShowTooltip(row, Tooltip);
        }

        // The tooltip of a row stands beside the window, the gap from its edge on the side with
        // room, level with the row and above the cast bar's place, so it never covers the
        // window, the bar, the message line, or the cast bar. A dragged ability shows no tooltip; the drop highlights
        // are the feedback.
        internal void ShowTooltip(AbilityWindowRow row, InventoryTooltipView tooltip)
        {
            var drag = Drag;
            if (tooltip == null || row == null || (drag != null && drag.IsDragging))
            {
                return;
            }

            hoveredRow = row;
            shownTooltip = tooltip;
            var text = hud != null
                ? hud.AbilityTooltipText(row.Ability)
                : AbilityTooltip.Text(catalog, row.Ability, default(AbilityTooltip.Inputs), theme);
            tooltip.ShowBeside(row, text, window.Rect, row.Rect, TooltipClear, TooltipGap);
        }

        private RectTransform TooltipClear
        {
            get { return hud != null ? hud.TooltipFloor : null; }
        }

        private void OnRowHoverEnded(AbilityWindowRow row)
        {
            if (shownTooltip != null)
            {
                shownTooltip.Hide(row);
            }

            if (hoveredRow == row)
            {
                hoveredRow = null;
                shownTooltip = null;
            }
        }

        private void OnDragStarted(AbilityDragPayload payload)
        {
            HideTooltip();
        }

        private void HideTooltip()
        {
            if (hoveredRow != null)
            {
                OnRowHoverEnded(hoveredRow);
            }
        }
    }

    // One row of the Abilities window: the ability's tile, which a drag picks up, its name, and a
    // line with its mana cost, cast time, and cooldown. A hover with a mouse asks for its tooltip;
    // a touch has no hover.
    [DisallowMultipleComponent]
    public sealed class AbilityWindowRow : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public event Action<AbilityWindowRow> HoverStarted;

        public event Action<AbilityWindowRow> HoverEnded;

        public AbilityDefinition Ability { get; private set; }

        public RectTransform Rect
        {
            get { return (RectTransform)transform; }
        }

        // The tile in the look of a bar slot, which a drag picks up.
        public RectTransform Tile { get; private set; }

        public string Initials { get; private set; }

        public Color TileColor { get; private set; }

        public TextMeshProUGUI NameText { get; private set; }

        public TextMeshProUGUI DetailText { get; private set; }

        // The line below the name: the mana cost, the cast time or Instant, and the cooldown.
        public static string Detail(AbilityDefinition ability, TextCatalog texts)
        {
            return texts.Format(
                "ui/abilities/window-detail",
                MessageArgument.Text("cost", AbilityTooltip.CostText(ability, texts)),
                MessageArgument.Text("cast", AbilityTooltip.CastText(ability, texts)),
                MessageArgument.Text("cooldown", AbilityTooltip.CooldownText(ability, texts)));
        }

        internal static AbilityWindowRow Create(
            UiTheme theme,
            Transform parent,
            AbilityDefinition ability,
            ClientAbilityCatalog catalog,
            TextCatalog texts)
        {
            var layout = UiFactory.Row(parent, "Ability " + ability.Id, -1f, AbilitiesWindow.RowSpacing);
            var padding = Mathf.RoundToInt(AbilitiesWindow.RowPadding);
            layout.padding = new RectOffset(padding, padding, padding, padding);
            layout.childForceExpandHeight = false;
            var minimum = layout.GetComponent<LayoutElement>();
            minimum.minHeight = theme.SlotSize + (2f * AbilitiesWindow.RowPadding);

            // A clear background takes the hover over the whole row.
            var background = layout.gameObject.AddComponent<Image>();
            background.color = Color.clear;
            background.raycastTarget = true;

            var row = layout.gameObject.AddComponent<AbilityWindowRow>();
            row.Ability = ability;
            var name = catalog != null ? catalog.GetDisplayName(ability.Id) : ability.Id;
            row.Initials = AbilityBarPresentation.Initials(name);
            row.TileColor = AbilityBarPresentation.StyleColor(ability.CombatStyle);

            row.Tile = UiFactory.Create("Tile", layout.transform);
            var tileLayout = row.Tile.gameObject.AddComponent<LayoutElement>();
            tileLayout.preferredWidth = theme.SlotSize;
            tileLayout.minWidth = theme.SlotSize;
            tileLayout.preferredHeight = theme.SlotSize;
            tileLayout.minHeight = theme.SlotSize;
            AbilityTile.Create(theme, row.Tile, 1f, true).Show(row.Initials, row.TileColor, theme.TextColor);

            var column = UiFactory.Column(layout.transform, "Text", 2f);
            column.childAlignment = TextAnchor.MiddleLeft;
            UiFactory.Layout(column, flexibleWidth: 1f);
            row.NameText = UiFactory.BodyText(theme, column.transform, "Name", AbilitiesWindow.NameSize, theme.TextColor, TextAlignmentOptions.MidlineLeft, name);
            row.NameText.fontStyle = FontStyles.Bold;
            row.NameText.overflowMode = TextOverflowModes.Ellipsis;
            row.DetailText = UiFactory.BodyText(theme, column.transform, "Detail", AbilitiesWindow.DetailSize, theme.MutedTextColor, TextAlignmentOptions.MidlineLeft, Detail(ability, texts));
            row.DetailText.textWrappingMode = TextWrappingModes.Normal;
            return row;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (!(eventData is ExtendedPointerEventData extended && extended.pointerType == UIPointerType.Touch))
            {
                HoverStarted?.Invoke(this);
            }
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            HoverEnded?.Invoke(this);
        }

        private void OnDisable()
        {
            HoverEnded?.Invoke(this);
        }
    }
}
