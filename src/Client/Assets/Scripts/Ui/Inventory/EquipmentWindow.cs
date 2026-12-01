using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // The Equipment window: the character in the middle on a pedestal, the equipment slots in a
    // column on each side, as far from the window's edge on both sides, and the hand,
    // ammunition, and tool slots close together in a row below, under the character's level. A
    // slot shows no name; its tooltip names it. EquipmentPaperDollLayout decides where each slot
    // goes. Below the paper doll, the stats block shows the character's Gear Power and every stat
    // of the worker's stat sheet in two columns, as CharacterStatsPresentation words them.
    internal sealed class EquipmentWindow
    {
        // Between two slots in a column or a row.
        private const float SlotGap = 8f;

        // Between the two columns of the stats block.
        private const float StatsColumnGap = 16f;

        // A stat's line, and the line of its example below it.
        private const float StatsRowHeight = 20f;
        private const float StatsExampleHeight = 16f;

        // The Gear Power line, and the space around it below the block's separator.
        private const float GearPowerHeight = 22f;
        private const float StatsGap = 6f;

        // Between a slot column and the character.
        private const float ColumnGap = 12f;

        // Between the slot columns and the row below.
        private const float BottomGap = 12f;

        // The pedestal is as wide as the character's picture, so the feet stand on its top.
        private const float PedestalWidth = 150f;

        private const float HeadwearToggleSize = 24f;

        private readonly InventoryWindows owner;
        private readonly UiTheme theme;
        private readonly TextMeshProUGUI message;
        private readonly TextMeshProUGUI levelHeading;
        private readonly RectTransform doll;
        private readonly LayoutElement dollLayout;
        private readonly Dictionary<string, ItemSlotView> slots = new Dictionary<string, ItemSlotView>(StringComparer.Ordinal);
        private readonly Button headwearToggle;
        private readonly InventoryTooltipTrigger headwearTooltip;
        private readonly CharacterPreviewDrag previewDrag;
        private readonly RectTransform statsBlock;
        private readonly LayoutElement statsLayout;
        private readonly TextMeshProUGUI gearPowerText;
        private readonly List<StatRow> statRows = new List<StatRow>();
        private string arrangementKey = string.Empty;

        public EquipmentWindow(InventoryWindows owner, RectTransform parent)
        {
            this.owner = owner;
            theme = owner.Theme;
            Window = UiWindow.Create(
                theme,
                parent,
                InventoryWindows.EquipmentWindowName,
                theme.EquipmentIcon,
                owner.Text("ui/inventory/equipment-title"),
                InnerWidth + 2f * theme.WindowPadding);
            message = UiFactory.BodyText(theme, Window.Body, "Message", theme.BodySize, theme.TextColor, TextAlignmentOptions.TopLeft);
            message.textWrappingMode = TextWrappingModes.Normal;
            levelHeading = UiFactory.SectionHeading(theme, Window.Body, string.Empty, null, out _);
            levelHeading.transform.parent.name = "Section Level";
            doll = UiFactory.Create("PaperDoll", Window.Body);
            dollLayout = UiFactory.Layout(doll, InnerWidth);
            PreviewArea = UiFactory.Create("CharacterPreview", doll);
            var pedestal = UiFactory.Image(PreviewArea, "Pedestal", theme.Pedestal, Color.white);
            pedestal.rectTransform.anchorMin = new Vector2(0.5f, 0f);
            pedestal.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            pedestal.rectTransform.pivot = new Vector2(0.5f, 0f);
            pedestal.rectTransform.sizeDelta = new Vector2(PedestalWidth, PedestalWidth * 0.32f);
            pedestal.rectTransform.anchoredPosition = Vector2.zero;

            // The character stands on the pedestal, as tall as the slot columns and as wide as
            // its picture's shape allows.
            PreviewImage = UiFactory.Create("Figure", PreviewArea).gameObject.AddComponent<RawImage>();
            UiFactory.Fill(PreviewImage.rectTransform);
            var fitter = PreviewImage.gameObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = (float)CharacterPreview.TextureWidth / CharacterPreview.TextureHeight;
            previewDrag = PreviewImage.gameObject.AddComponent<CharacterPreviewDrag>();
            PreviewImage.gameObject.SetActive(false);
            headwearToggle = UiFactory.IconButton(theme, doll, "HeadwearToggle", theme.HoodToggleIcon, HeadwearToggleSize, ToggleHeadwear);
            headwearTooltip = headwearToggle.gameObject.AddComponent<InventoryTooltipTrigger>();
            headwearToggle.gameObject.SetActive(false);

            // The stats block below the paper doll, framed by a separator line on top.
            statsBlock = UiFactory.Create("Stats", Window.Body);
            statsLayout = UiFactory.Layout(statsBlock, InnerWidth);
            var separator = UiFactory.Image(statsBlock, "Separator", theme.Separator, theme.SeparatorColor);
            separator.type = Image.Type.Simple;
            separator.preserveAspect = false;
            UiFactory.Place(separator.rectTransform, Vector2.zero, new Vector2(InnerWidth, UiWindow.SeparatorHeight(theme)));
            gearPowerText = UiFactory.BodyText(theme, statsBlock, "GearPower", theme.BodySize, theme.TitleColor, TextAlignmentOptions.MidlineLeft);
            UiFactory.Place(
                gearPowerText.rectTransform,
                new Vector2(0f, UiWindow.SeparatorHeight(theme) + StatsGap),
                new Vector2(InnerWidth, GearPowerHeight));
        }

        public UiWindow Window { get; }

        // The area between the slot columns where the character stands.
        public RectTransform PreviewArea { get; }

        // The picture of the character preview, shown once a preview is given.
        public RawImage PreviewImage { get; }

        // Shows the preview's picture on the pedestal, which a drag across turns, or hides it for
        // none.
        public void ShowPreview(CharacterPreview preview)
        {
            var shown = preview != null && preview.Texture != null;
            PreviewImage.texture = shown ? preview.Texture : null;
            previewDrag.Preview = shown ? preview : null;
            PreviewImage.gameObject.SetActive(shown);
        }

        public IReadOnlyDictionary<string, ItemSlotView> Slots
        {
            get { return slots; }
        }

        public Button HeadwearToggle
        {
            get { return headwearToggle; }
        }

        // The level line over the paper doll, such as "LEVEL 12".
        public string LevelText
        {
            get { return levelHeading.text; }
        }

        // The level follows every progression change at once.
        public void RefreshLevel()
        {
            UiFactory.SetHeading(levelHeading, ExperienceBarPresentation.LevelText(owner.Texts, owner.CharacterLevel));
        }

        // The Gear Power line of the stats block, empty before the first stat sheet.
        public string GearPowerText
        {
            get { return gearPowerText.text; }
        }

        // The shown lines of the stats block as "name|value|example", in the order they read.
        public IReadOnlyList<string> StatLineTexts
        {
            get
            {
                return statRows
                    .Where(row => row.Name.gameObject.activeSelf)
                    .Select(row => row.Name.text + "|" + row.Value.text + "|"
                    + (row.Example.gameObject.activeSelf ? row.Example.text : string.Empty))
                    .ToArray();
            }
        }

        // The stats block follows every stat sheet at once, in place, so a sheet never redraws the
        // paper doll or cancels a drag.
        public void UpdateStats()
        {
            if (!Window.IsOpen || !statsBlock.gameObject.activeSelf)
            {
                return;
            }

            RefreshStats();
            Window.FitBody();
        }

        private float InnerWidth
        {
            get { return 2f * (theme.SlotSize + ColumnGap) + theme.EquipmentCenterWidth; }
        }

        public void Refresh()
        {
            var state = owner.State;
            Window.SetDetail(string.Empty);
            if (state?.Catalog == null || state.FullSnapshot == null)
            {
                message.gameObject.SetActive(true);
                message.text = state?.Error?.ToDisplayMessage(owner.Texts) ?? CharacterInventoryWindow.StatusText(owner.Texts, state);
                levelHeading.transform.parent.gameObject.SetActive(false);
                doll.gameObject.SetActive(false);
                statsBlock.gameObject.SetActive(false);
                Window.FitBody();
                return;
            }

            var snapshot = state.FullSnapshot;
            message.gameObject.SetActive(state.Error != null);
            message.text = state.Error?.ToDisplayMessage(owner.Texts) ?? string.Empty;
            levelHeading.transform.parent.gameObject.SetActive(true);
            RefreshLevel();
            doll.gameObject.SetActive(true);
            var equipment = new Dictionary<string, InventoryEquipmentSlot>(StringComparer.Ordinal);
            foreach (var equipmentSlot in snapshot.Equipment)
            {
                if (equipmentSlot != null && !equipment.ContainsKey(equipmentSlot.SlotId))
                {
                    equipment.Add(equipmentSlot.SlotId, equipmentSlot);
                }
            }

            var arrangement = EquipmentPaperDollLayout.Arrange(equipment.Keys);
            // The count covers the shown slots, so the hidden Back slot is left out.
            var shown = arrangement.All.ToArray();
            Window.SetDetail(
                shown.Count(slotId => equipment[slotId].Item != null).ToString(CultureInfo.InvariantCulture)
                + " / " + shown.Length.ToString(CultureInfo.InvariantCulture));
            var key = string.Join(",", arrangement.Left) + "|" + string.Join(",", arrangement.Right) + "|"
                + string.Join(";", arrangement.BottomRows.Select(row => string.Join(",", row)));
            if (!string.Equals(key, arrangementKey, StringComparison.Ordinal))
            {
                Arrange(arrangement);
                arrangementKey = key;
            }

            var blocked = InventorySlotPresentation.FindBlockedEquipmentSlots(state.Catalog, snapshot.Equipment);
            foreach (var slotId in arrangement.All)
            {
                slots[slotId].Bind(owner.EquipmentSlot(equipment[slotId], blocked));
            }

            RefreshHeadwearToggle(state);
            statsBlock.gameObject.SetActive(true);
            RefreshStats();
            Window.FitBody();
        }

        // While an item is dragged or carried, every equipment slot that takes it glows, so the
        // player sees where it can go.
        public void ShowDropTargets(InventoryDragPayload payload)
        {
            foreach (var view in slots.Values)
            {
                var validator = view.Spec?.DropValidator;
                view.SetDropTargetGlow(
                    payload != null
                    && view.gameObject.activeSelf
                    && validator != null
                    && validator(payload, out _));
            }
        }

        public void ClearDropTargets()
        {
            foreach (var view in slots.Values)
            {
                view.SetDropTargetGlow(false);
            }
        }

        // The equipped arrows follow every shot in place.
        public void UpdateLiveAmmunition()
        {
            var state = owner.State;
            var ammunition = state?.FullSnapshot?.Equipment.FirstOrDefault(InventoryWindows.IsAmmunitionSlot);
            if (ammunition?.Item == null || !slots.TryGetValue(ammunition.SlotId, out var view))
            {
                return;
            }

            var item = ammunition.Item;
            var live = owner.LiveAmmunitionQuantity(item);
            view.SetQuantity(InventorySlotPresentation.LiveQuantityText(item.Quantity, live));
            view.SetTooltip(InventorySlotPresentation.BuildItemTooltip(
                state.Catalog,
                item,
                InventorySlotPresentation.LiveQuantityDescription(
                    owner.Texts,
                    owner.Text(
                        "ui/inventory/equipped-in",
                        MessageArgument.Text("slot", InventorySlotPresentation.EquipmentSlotName(state.Catalog, ammunition.SlotId))),
                    item.Quantity,
                    live),
                InventorySlotPresentation.MainHandItem(state.FullSnapshot)));
        }

        private void Arrange(PaperDollArrangement arrangement)
        {
            foreach (var view in slots.Values)
            {
                view.gameObject.SetActive(false);
            }

            var slotSize = theme.SlotSize;
            var rows = Math.Max(arrangement.Left.Count, arrangement.Right.Count);
            var columnsHeight = rows > 0 ? rows * slotSize + (rows - 1) * SlotGap : 0f;
            for (var index = 0; index < arrangement.Left.Count; index++)
            {
                PlaceSideSlot(arrangement.Left[index], 0f, index * (slotSize + SlotGap));
            }

            var rightX = InnerWidth - slotSize;
            for (var index = 0; index < arrangement.Right.Count; index++)
            {
                PlaceSideSlot(arrangement.Right[index], rightX, index * (slotSize + SlotGap));
            }

            UiFactory.Place(
                PreviewArea,
                new Vector2(slotSize + ColumnGap, 0f),
                new Vector2(theme.EquipmentCenterWidth, Mathf.Max(columnsHeight, slotSize)));

            // Each row below stands in the middle, its slots as close as those of a column.
            var top = columnsHeight + BottomGap;
            foreach (var row in arrangement.BottomRows)
            {
                var rowWidth = row.Count * slotSize + (row.Count - 1) * SlotGap;
                var left = (InnerWidth - rowWidth) / 2f;
                for (var index = 0; index < row.Count; index++)
                {
                    var view = SlotView(row[index]);
                    UiFactory.Place(
                        (RectTransform)view.transform,
                        new Vector2(left + index * (slotSize + SlotGap), top),
                        new Vector2(slotSize, slotSize));
                }

                top += slotSize + SlotGap;
            }

            var height = arrangement.BottomRows.Count > 0 ? top - SlotGap : columnsHeight;
            dollLayout.preferredHeight = height;
            dollLayout.minHeight = height;
            headwearToggle.transform.SetAsLastSibling();
        }

        // The hood button stands beside the head slot, toward the character.
        private void PlaceSideSlot(string slotId, float x, float y)
        {
            var view = SlotView(slotId);
            UiFactory.Place((RectTransform)view.transform, new Vector2(x, y), new Vector2(theme.SlotSize, theme.SlotSize));
            if (string.Equals(slotId, "head", StringComparison.Ordinal))
            {
                var toggleX = x < InnerWidth / 2f ? x + theme.SlotSize + ColumnGap : x - ColumnGap - HeadwearToggleSize;
                UiFactory.Place(
                    (RectTransform)headwearToggle.transform,
                    new Vector2(toggleX, y + (theme.SlotSize - HeadwearToggleSize) / 2f),
                    new Vector2(HeadwearToggleSize, HeadwearToggleSize));
            }
        }

        private ItemSlotView SlotView(string slotId)
        {
            if (!slots.TryGetValue(slotId, out var view))
            {
                view = ItemSlotView.Create(theme, doll, owner.DragCoordinator, owner.Tooltip, owner.Texts);
                slots.Add(slotId, view);
            }

            view.gameObject.SetActive(true);
            return view;
        }

        // Lowers or raises worn headwear that can be pushed back, such as a hood; the server
        // stores it and every client shows it.
        private void RefreshHeadwearToggle(InventoryClientState state)
        {
            var bodyLook = owner.BodyLook;
            var headwear = InventorySlotPresentation.LowerableHeadwear(state.FullSnapshot.Equipment, state.Catalog);
            var shown = bodyLook != null && bodyLook.Received && headwear != null && slots.ContainsKey("head");
            headwearToggle.gameObject.SetActive(shown);
            if (!shown)
            {
                return;
            }

            var name = state.Catalog.GetDisplayName(headwear.DefinitionId);
            var item = MessageArgument.Text("item", name);
            headwearTooltip.Configure(
                owner.Tooltip,
                "<b>" + (bodyLook.HeadwearLowered
                    ? owner.Text("ui/inventory/raise-headwear", item)
                    : owner.Text("ui/inventory/lower-headwear", item)) + "</b>");
            headwearToggle.targetGraphic.color = bodyLook.HeadwearLowered ? theme.AccentColor : theme.TitleColor;
        }

        private void ToggleHeadwear()
        {
            var bodyLook = owner.BodyLook;
            if (bodyLook != null && bodyLook.Received)
            {
                bodyLook.RequestHeadwear(!bodyLook.HeadwearLowered);
            }
        }

        // Lays out the stats block: the Gear Power line, then the stats in the order of the stat
        // catalog, down the left column first and then the right, each name at the left and its
        // value at the right of its column, an example in a quieter line below its value. Before
        // the first sheet only the separator shows.
        private void RefreshStats()
        {
            var sheet = owner.CharacterStats;
            var lines = CharacterStatsPresentation.Lines(owner.State?.Catalog, sheet);
            var separatorHeight = UiWindow.SeparatorHeight(theme);
            gearPowerText.gameObject.SetActive(sheet != null);
            gearPowerText.text = sheet != null
                ? CharacterStatsPresentation.GearPowerText(owner.Texts, sheet.GearPowerTenths)
                : string.Empty;

            while (statRows.Count < lines.Count)
            {
                statRows.Add(StatRow.Create(theme, statsBlock, statRows.Count));
            }

            var columnWidth = (InnerWidth - StatsColumnGap) / 2f;
            var rowsTop = separatorHeight + StatsGap + GearPowerHeight + StatsGap;
            var leftCount = (lines.Count + 1) / 2;
            var leftBottom = rowsTop;
            var rightBottom = rowsTop;
            for (var index = 0; index < statRows.Count; index++)
            {
                var row = statRows[index];
                if (index >= lines.Count)
                {
                    row.Show(false);
                    continue;
                }

                var left = index < leftCount;
                var x = left ? 0f : columnWidth + StatsColumnGap;
                var y = left ? leftBottom : rightBottom;
                var bottom = row.Place(lines[index], x, y, columnWidth);
                if (left)
                {
                    leftBottom = bottom;
                }
                else
                {
                    rightBottom = bottom;
                }
            }

            var height = lines.Count > 0
                ? Mathf.Max(leftBottom, rightBottom)
                : sheet != null ? separatorHeight + StatsGap + GearPowerHeight : separatorHeight;
            statsLayout.preferredHeight = height;
            statsLayout.minHeight = height;
        }

        // One stat of the stats block: its name, its value, and the line of its example.
        private sealed class StatRow
        {
            private StatRow(TextMeshProUGUI name, TextMeshProUGUI value, TextMeshProUGUI example)
            {
                Name = name;
                Value = value;
                Example = example;
            }

            public TextMeshProUGUI Name { get; }

            public TextMeshProUGUI Value { get; }

            public TextMeshProUGUI Example { get; }

            public static StatRow Create(UiTheme theme, RectTransform parent, int index)
            {
                var name = UiFactory.BodyText(theme, parent, "StatName " + index, theme.LabelSize, theme.TextColor, TextAlignmentOptions.MidlineLeft);
                var value = UiFactory.BodyText(theme, parent, "StatValue " + index, theme.LabelSize, theme.TextColor, TextAlignmentOptions.MidlineRight);
                var example = UiFactory.BodyText(theme, parent, "StatExample " + index, theme.SmallSize, theme.MutedTextColor, TextAlignmentOptions.MidlineRight);
                name.overflowMode = TextOverflowModes.Ellipsis;
                example.overflowMode = TextOverflowModes.Ellipsis;
                return new StatRow(name, value, example);
            }

            public void Show(bool shown)
            {
                Name.gameObject.SetActive(shown);
                Value.gameObject.SetActive(shown);
                Example.gameObject.SetActive(shown);
            }

            // Places the row at the top of its column and returns where the next row starts.
            public float Place(CharacterStatLine line, float x, float y, float width)
            {
                Name.gameObject.SetActive(true);
                Value.gameObject.SetActive(true);
                Name.text = line.Name;
                Value.text = line.Value;
                UiFactory.Place(Name.rectTransform, new Vector2(x, y), new Vector2(width, StatsRowHeight));
                UiFactory.Place(Value.rectTransform, new Vector2(x, y), new Vector2(width, StatsRowHeight));
                var bottom = y + StatsRowHeight;
                var hasExample = line.Example.Length > 0;
                Example.gameObject.SetActive(hasExample);
                Example.text = line.Example;
                if (hasExample)
                {
                    UiFactory.Place(Example.rectTransform, new Vector2(x, bottom), new Vector2(width, StatsExampleHeight));
                    bottom += StatsExampleHeight;
                }

                return bottom;
            }
        }
    }
}
