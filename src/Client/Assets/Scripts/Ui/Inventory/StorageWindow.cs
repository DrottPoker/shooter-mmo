using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mmorpg.Client.Items;
using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // The storage window beside the Inventory window: the Bank, Recovery Storage, an opened
    // corpse, or a vendor, with a tab for each one the open NPC offers. Its sections are built
    // again only when their shape changes, such as another corpse or a new Recovery delivery;
    // otherwise the slots are bound again in place.
    internal sealed partial class StorageWindow
    {
        private readonly InventoryWindows owner;
        private readonly UiTheme theme;
        private readonly RectTransform tabs;
        private readonly RectTransform content;
        private readonly TextMeshProUGUI message;
        private readonly List<SectionView> sections = new List<SectionView>();
        private readonly Dictionary<InventoryContextKind, Button> tabButtons = new Dictionary<InventoryContextKind, Button>();
        private string shapeKey = string.Empty;
        private string tabsKey = string.Empty;
        private string footerKey = string.Empty;
        private Button lootAllButton;

        public StorageWindow(InventoryWindows owner, RectTransform parent)
        {
            this.owner = owner;
            theme = owner.Theme;
            Window = UiWindow.Create(
                theme,
                parent,
                InventoryWindows.StorageWindowName,
                theme.StorageIcon,
                owner.Text("ui/inventory/storage-title"),
                ItemSlotGrid.Width(theme, CharacterInventoryWindow.Columns) + 2f * theme.WindowPadding);
            tabs = UiFactory.Row(Window.Body, "Tabs", theme.ButtonHeight, 6f).GetComponent<RectTransform>();
            message = UiFactory.BodyText(theme, Window.Body, "Message", theme.BodySize, theme.TextColor, TextAlignmentOptions.TopLeft);
            message.textWrappingMode = TextWrappingModes.Normal;
            content = UiFactory.Column(Window.Body, "Content", theme.SectionSpacing).GetComponent<RectTransform>();
        }

        public UiWindow Window { get; }

        // The slot grids of the shown sections, in order.
        public IEnumerable<ItemSlotGrid> Grids
        {
            get { return sections.Select(section => section.Grid).Where(grid => grid != null); }
        }

        public void Refresh()
        {
            var context = owner.StorageContext;
            RefreshTabs(context);
            var state = owner.State;
            if (state?.Catalog == null)
            {
                ShowMessage(state?.Error?.ToDisplayMessage(owner.Texts) ?? owner.Text("ui/inventory/catalog-unavailable"), true);
                return;
            }

            switch (context)
            {
                case InventoryContextKind.Bank:
                    RefreshBank(state);
                    break;
                case InventoryContextKind.RecoveryStorage:
                    RefreshRecovery(state);
                    break;
                case InventoryContextKind.Corpse:
                    RefreshCorpse(state);
                    break;
                case InventoryContextKind.Vendor:
                    RefreshVendor(state);
                    break;
                default:
                    Window.SetTitle(owner.Text("ui/inventory/storage-title"));
                    Window.SetDetail(string.Empty);
                    SetFooter(string.Empty, null);
                    ShowMessage(owner.Text("ui/inventory/storage-hint"), true);
                    break;
            }

            Window.FitBody();
        }

        private void RefreshTabs(InventoryContextKind current)
        {
            var contexts = owner.StorageContexts();
            var key = string.Join(",", contexts);
            if (!string.Equals(key, tabsKey, StringComparison.Ordinal))
            {
                tabsKey = key;
                UiFactory.ClearChildren(tabs);
                tabButtons.Clear();
                foreach (var context in contexts)
                {
                    var tabContext = context;
                    tabButtons[context] = UiFactory.Button(
                        theme,
                        tabs,
                        TabLabel(context),
                        () => owner.ShowStorageContext(tabContext));
                }
            }

            tabs.gameObject.SetActive(contexts.Count > 1);
            foreach (var pair in tabButtons)
            {
                pair.Value.targetGraphic.color = pair.Key == current
                    ? theme.Panels.ButtonActiveColor * theme.SelectedTabTint
                    : theme.Panels.ButtonColor * theme.InactiveTabTint;
            }
        }

        private void RefreshBank(InventoryClientState state)
        {
            var ownerName = owner.StorageOwnerName();
            Window.SetTitle(ownerName.Length > 0 ? ownerName : owner.Text("ui/inventory/bank"));
            SetFooter(string.Empty, null);
            var bank = state.Bank;
            if (bank == null)
            {
                ShowMessage(state.Error?.ToDisplayMessage(owner.Texts) ?? CharacterInventoryWindow.StatusText(owner.Texts, state), true);
                Window.SetDetail(string.Empty);
                return;
            }

            ShowMessage(state.Error?.ToDisplayMessage(owner.Texts), false);
            Window.SetDetail(CharacterInventoryWindow.UsedSlotsText(bank));
            // The window's title already names the Bank, so its grid has no heading.
            EnsureSections("bank:" + bank.ContainerId + ":" + bank.Slots.Count, () =>
                AddSection(null, null, true));
            sections[0].Grid.Bind(bank.Slots.Select(slot => owner.ContainerSlot(bank, slot, "bank")).ToArray());
        }

        private void RefreshRecovery(InventoryClientState state)
        {
            Window.SetTitle(owner.Text("ui/inventory/recovery-storage-title"));
            Window.SetDetail(string.Empty);
            SetFooter(string.Empty, null);
            var recovery = state.RecoveryStorage;
            if (recovery == null)
            {
                ShowMessage(owner.Text("ui/inventory/recovery-storage-unavailable"), true);
                return;
            }

            if (recovery.Deliveries.Count == 0)
            {
                ShowMessage(owner.Text("ui/inventory/recovery-storage-empty"), true);
                return;
            }

            ShowMessage(owner.Text("ui/inventory/recovery-storage-hint"), false);
            var key = "recovery:" + string.Join(",", recovery.Deliveries.Select(delivery =>
                delivery.DeliveryId + "/" + delivery.Items.Count.ToString(CultureInfo.InvariantCulture)));
            EnsureSections(key, () =>
            {
                foreach (var delivery in recovery.Deliveries)
                {
                    AddSection(InventorySlotPresentation.RecoverySourceLabel(owner.Texts, delivery.SourceKind), null, true);
                }
            });
            for (var index = 0; index < recovery.Deliveries.Count; index++)
            {
                var delivery = recovery.Deliveries[index];
                var count = MessageArgument.Text("count", delivery.Items.Count.ToString(CultureInfo.InvariantCulture));
                sections[index].Detail.text = delivery.Items.Count == 1
                    ? owner.Text("ui/inventory/item-count-one", count)
                    : owner.Text("ui/inventory/item-count-many", count);
                sections[index].Grid.Bind(delivery.Items
                    .Select(item => owner.RecoverySlot(delivery, item))
                    .ToArray());
            }
        }

        private void RefreshCorpse(InventoryClientState state)
        {
            var corpseState = owner.CorpseState;
            if (corpseState == null)
            {
                Window.SetTitle(owner.Text("ui/corpse/title"));
                Window.SetDetail(string.Empty);
                SetFooter(string.Empty, null);
                ShowMessage(owner.Text("ui/corpse/state-unavailable"), true);
                return;
            }

            var view = corpseState.ShownView;
            if (corpseState.ActiveView == null || view == null)
            {
                Window.SetTitle(owner.Text("ui/corpse/title"));
                Window.SetDetail(string.Empty);
                SetFooter(string.Empty, null);
                ShowMessage(corpseState.Error?.ToDisplayMessage(owner.Texts) ?? owner.Text("ui/corpse/hint"), true);
                return;
            }

            // The name of the dead character or creature, beside the time the corpse expires; the
            // window's header fits a long name to the room the time leaves.
            Window.SetTitle(string.IsNullOrWhiteSpace(view.SourceDisplayName) ? owner.Text("ui/corpse/title") : view.SourceDisplayName);
            Window.SetDetail(owner.Text(
                "ui/corpse/expires",
                MessageArgument.Text(
                    "time",
                    DateTimeOffset.FromUnixTimeMilliseconds(view.ExpiresAtUnixMilliseconds)
                        .ToLocalTime()
                        .ToString("HH:mm", CultureInfo.InvariantCulture))));
            var notice = corpseState.Error != null
                ? corpseState.Error.ToDisplayMessage(owner.Texts)
                : corpseState.Status == CorpseClientStatus.Busy
                    ? owner.Text("ui/corpse/waiting")
                    : corpseState.Notice;
            ShowMessage(notice, false);
            var key = "corpse:" + view.CorpseId + ":" + string.Join(",", view.Sections.Select(section =>
                section.SectionKind + "/" + section.Slots.Count.ToString(CultureInfo.InvariantCulture)));
            EnsureSections(key, () =>
            {
                foreach (var section in view.Sections)
                {
                    AddSection(InventorySlotPresentation.CorpseSectionTitle(owner.Texts, section.SectionKind), null, true);
                }
            });
            for (var index = 0; index < view.Sections.Count; index++)
            {
                var section = view.Sections[index];
                sections[index].Root.gameObject.SetActive(section.Slots.Count > 0);
                sections[index].Detail.text = section.Slots.Count(slot => slot.Item != null).ToString(CultureInfo.InvariantCulture)
                    + " / " + section.Slots.Count.ToString(CultureInfo.InvariantCulture);
                sections[index].Grid.Bind(section.Slots.Select(slot => owner.CorpseSlot(view, section, slot)).ToArray());
            }

            var canLoot = corpseState.CanShowOperations
                && InventoryDropPlanner.CanMoveItem(state, null)
                && view.Sections.Any(section => section.Slots.Any(slot => slot.Item != null));
            SetFooter("corpse", footer =>
            {
                UiFactory.Button(theme, footer, owner.Text("ui/common/close"), () => owner.Report(owner.Interactions.CloseCorpse()));
                lootAllButton = UiFactory.Button(
                    theme,
                    footer,
                    owner.Text("ui/corpse/loot-all"),
                    () => owner.Report(owner.Interactions.LootAll()),
                    UiButtonTone.Primary);
            });
            if (lootAllButton != null)
            {
                lootAllButton.interactable = canLoot;
            }
        }

        private void ShowMessage(string text, bool only)
        {
            message.text = text ?? string.Empty;
            message.gameObject.SetActive(message.text.Length > 0);
            if (only)
            {
                EnsureSections(string.Empty, () => { });
            }
        }

        // Builds the sections again when their shape changed.
        private void EnsureSections(string key, Action build)
        {
            if (string.Equals(key, shapeKey, StringComparison.Ordinal))
            {
                return;
            }

            shapeKey = key;
            sections.Clear();
            UiFactory.ClearChildren(content);
            build();
        }

        // A section with a heading, or without one for a null title.
        private SectionView AddSection(string title, Sprite icon, bool withGrid)
        {
            var root = UiFactory.Column(content, "Section " + (title ?? "Slots"), 8f).GetComponent<RectTransform>();
            TextMeshProUGUI detail = null;
            var heading = title != null ? UiFactory.SectionHeading(theme, root, title, icon, out detail) : null;
            var section = new SectionView
            {
                Root = root,
                Title = heading,
                Detail = detail,
                Grid = withGrid
                    ? new ItemSlotGrid(theme, root, CharacterInventoryWindow.Columns, owner.DragCoordinator, owner.Tooltip, owner.Texts)
                    : null
            };
            sections.Add(section);
            return section;
        }

        private void SetFooter(string key, Action<RectTransform> build)
        {
            if (string.Equals(key, footerKey, StringComparison.Ordinal))
            {
                return;
            }

            footerKey = key;
            UiFactory.ClearChildren(Window.Footer);
            build?.Invoke(Window.Footer);
        }

        private string TabLabel(InventoryContextKind context)
        {
            return context switch
            {
                InventoryContextKind.Bank => owner.Text("ui/inventory/bank"),
                InventoryContextKind.RecoveryStorage => owner.Text("ui/inventory/recovery-tab"),
                InventoryContextKind.Corpse => owner.Text("ui/corpse/title"),
                InventoryContextKind.Vendor => owner.Text("ui/vendor/trade"),
                _ => context.ToString()
            };
        }

        private sealed class SectionView
        {
            public RectTransform Root;
            public TextMeshProUGUI Title;
            public TextMeshProUGUI Detail;
            public ItemSlotGrid Grid;
        }
    }
}
