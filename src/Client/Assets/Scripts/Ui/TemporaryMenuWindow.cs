using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // A code-built window of the temporary Debug and Admin menus: a header with the title, the
    // key that toggles it, and a close button; a row of tabs; one scrolling page per tab; and a
    // footer with a status line and optional buttons. Pages are built once and keep the Text,
    // Toggle, and Button components that change, so an update sets text and lays out nothing.
    // Its canvas stands on the window manager's stack in the Menus layer.
    public sealed class TemporaryMenuWindow
    {
        // The size of a tab label that fits its tab.
        public const float TabFontSize = 14f;

        private const float HeaderHeight = 40f;
        private const float TabsHeight = 34f;
        private const float StatusHeight = 38f;
        private const float FooterButtonHeight = 30f;
        private const float Padding = 10f;

        private readonly List<Button> tabButtons = new List<Button>();
        private readonly List<RectTransform> pages = new List<RectTransform>();
        private GameObject canvasObject;
        private UiStackEntry entry;
        private RectTransform window;
        private RectTransform tabs;
        private RectTransform footerButtons;
        private ScrollRect scroll;
        private TextMeshProUGUI status;

        private TemporaryMenuWindow()
        {
        }

        // Raised when a tab is chosen, with its index.
        public event Action<int> TabSelected;

        public int SelectedTab { get; private set; } = -1;

        public int TabCount
        {
            get { return pages.Count; }
        }

        public bool IsVisible
        {
            get { return canvasObject != null && canvasObject.activeSelf; }
        }

        public RectTransform Root
        {
            get { return window; }
        }

        public string StatusText
        {
            get { return status != null ? status.text : string.Empty; }
        }

        // A window anchored at a corner of the screen, such as (1, 1) for the top right; the
        // offset moves it from that corner. The close button and Escape call close.
        public static TemporaryMenuWindow Create(
            Transform parent,
            UiWindowManager windowManager,
            string name,
            string title,
            string keyHint,
            Vector2 anchor,
            Vector2 offset,
            Vector2 size,
            bool withFooterButtons,
            Action close)
        {
            if (windowManager == null)
            {
                throw new ArgumentNullException(nameof(windowManager));
            }

            var menu = new TemporaryMenuWindow();
            var canvas = UiCanvas.Create(parent, name + "Canvas", UiLayer.Menus, true);
            menu.canvasObject = canvas.gameObject;
            menu.entry = windowManager.Register(name, UiLayer.Menus, canvas, close);

            menu.window = UiFactory.Create(name, menu.canvasObject.transform);
            menu.window.anchorMin = anchor;
            menu.window.anchorMax = anchor;
            menu.window.pivot = anchor;
            menu.window.anchoredPosition = offset;
            menu.window.sizeDelta = size;
            var background = menu.window.gameObject.AddComponent<Image>();
            background.color = UiPanelStyle.Default.PanelColor;
            UiFactory.AddOutline(background, UiPanelStyle.Default.PanelBorderColor);

            menu.BuildHeader(title, keyHint, close);
            menu.BuildTabs();
            var footerHeight = menu.BuildFooter(withFooterButtons);
            menu.BuildScroll(footerHeight);
            return menu;
        }

        public void SetVisible(bool visible)
        {
            if (canvasObject != null)
            {
                canvasObject.SetActive(visible);
                entry.SetOpen(visible);
            }
        }

        public void Destroy()
        {
            entry.Remove();
            if (canvasObject != null)
            {
                UnityEngine.Object.Destroy(canvasObject);
                canvasObject = null;
            }
        }

        // Adds a tab and returns its page, a vertical layout that grows with its rows.
        public RectTransform AddTab(string label)
        {
            var index = pages.Count;
            var button = UiPanelStyle.Default.PanelButton(
                tabs,
                label,
                () => SelectTab(index),
                true,
                UiButtonTone.Quiet);
            // A tab is as wide as its label at full size, and the tabs share what is left, so a
            // long label shrinks only when the row is full, instead of breaking inside the word.
            var labelText = button.GetComponentInChildren<TextMeshProUGUI>();
            labelText.textWrappingMode = TextWrappingModes.NoWrap;
            labelText.fontSize = TabFontSize;
            var labelInset = labelText.rectTransform.offsetMin.x - labelText.rectTransform.offsetMax.x;
            button.GetComponent<LayoutElement>().preferredWidth =
                Mathf.Ceil(labelText.GetPreferredValues(label).x) + labelInset;
            labelText.enableAutoSizing = true;
            labelText.fontSizeMin = 10;
            labelText.fontSizeMax = TabFontSize;
            tabButtons.Add(button);

            var page = UiFactory.Create(label + "Page", scroll.viewport);
            page.anchorMin = new Vector2(0f, 1f);
            page.anchorMax = new Vector2(1f, 1f);
            page.pivot = new Vector2(0.5f, 1f);
            page.offsetMin = Vector2.zero;
            page.offsetMax = Vector2.zero;
            var layout = page.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(2, 2, 4, 8);
            layout.spacing = 4f;
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;
            page.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            page.gameObject.SetActive(false);
            pages.Add(page);
            if (SelectedTab < 0)
            {
                SelectTab(0);
            }

            return page;
        }

        public void SelectTab(int index)
        {
            if (index < 0 || index >= pages.Count)
            {
                return;
            }

            var changed = index != SelectedTab;
            SelectedTab = index;
            for (var tab = 0; tab < pages.Count; tab++)
            {
                pages[tab].gameObject.SetActive(tab == index);
                UiPanelStyle.Default.SetButtonTone(
                    tabButtons[tab],
                    tab == index ? UiButtonTone.Primary : UiButtonTone.Quiet);
            }

            scroll.content = pages[index];
            scroll.verticalNormalizedPosition = 1f;
            if (changed)
            {
                TabSelected?.Invoke(index);
            }
        }

        public void SetStatus(string text, Color color)
        {
            if (status == null)
            {
                return;
            }

            status.text = text ?? string.Empty;
            status.color = color;
        }

        // A button in the footer, beside the status line.
        public Button AddFooterButton(string label, Action onClick, UiButtonTone tone, float width = -1f)
        {
            return footerButtons != null
                ? UiPanelStyle.Default.PanelButton(footerButtons, label, onClick, true, tone, width)
                : null;
        }

        // A row with a label and a value beside it; returns the value text to update.
        public static TextMeshProUGUI AddValue(RectTransform page, string label)
        {
            var row = UiFactory.PanelRow(page, UiPanelStyle.Default.RowHeight, 6f);
            // A wrapped label or value makes the row taller. The row's own layout element would
            // win over the height its layout group computes from the texts, so it only keeps the
            // minimum.
            var rowElement = row.GetComponent<LayoutElement>();
            rowElement.minHeight = UiPanelStyle.Default.RowHeight;
            rowElement.preferredHeight = -1f;
            var name = UiPanelStyle.Default.PanelText(
                UiFactory.Create("Label", row).gameObject,
                label,
                14,
                FontStyles.Normal,
                TextAlignmentOptions.TopLeft,
                UiPanelStyle.Default.TextSecondary);
            name.textWrappingMode = TextWrappingModes.Normal;
            var nameLayout = name.gameObject.AddComponent<LayoutElement>();
            nameLayout.preferredWidth = UiPanelStyle.Default.LabelWidth;
            nameLayout.flexibleWidth = 0f;
            var value = UiPanelStyle.Default.PanelText(
                UiFactory.Create("Value", row).gameObject,
                "-",
                14,
                FontStyles.Normal,
                TextAlignmentOptions.TopLeft,
                UiPanelStyle.Default.TextPrimary);
            value.textWrappingMode = TextWrappingModes.Normal;
            value.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            var layout = row.GetComponent<HorizontalLayoutGroup>();
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childForceExpandHeight = false;
            return value;
        }

        // A checkbox row; changed hears every click.
        public static Toggle AddToggle(RectTransform page, string label, bool value, Action<bool> changed)
        {
            var row = UiFactory.PanelRow(page, 26f, 8f);
            var toggle = row.gameObject.AddComponent<Toggle>();
            var box = UiFactory.Create("Box", row).gameObject;
            var boxImage = box.AddComponent<Image>();
            boxImage.color = UiPanelStyle.Default.InputColor;
            UiFactory.AddOutline(boxImage, UiPanelStyle.Default.PanelBorderColor);
            var boxLayout = box.AddComponent<LayoutElement>();
            boxLayout.preferredWidth = 18f;
            boxLayout.flexibleWidth = 0f;
            var check = UiFactory.Create("Check", box.transform).gameObject.AddComponent<Image>();
            check.color = UiPanelStyle.Default.AccentColor;
            check.raycastTarget = false;
            UiFactory.Stretch(check.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 4f), new Vector2(-4f, -4f));
            var text = UiPanelStyle.Default.PanelText(
                UiFactory.Create("Label", row).gameObject,
                label,
                14,
                FontStyles.Normal,
                TextAlignmentOptions.Left,
                UiPanelStyle.Default.TextPrimary);
            text.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            // The label takes clicks too, so the whole row toggles.
            text.raycastTarget = true;
            row.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
            boxLayout.preferredHeight = 18f;
            toggle.targetGraphic = boxImage;
            toggle.graphic = check;
            toggle.SetIsOnWithoutNotify(value);
            if (changed != null)
            {
                toggle.onValueChanged.AddListener(isOn => changed(isOn));
            }

            return toggle;
        }

        // A row for buttons that share its width; add them with UiPanelStyle.Default.PanelButton.
        public static RectTransform AddButtonRow(RectTransform page)
        {
            return UiFactory.PanelRow(page, 30f, 6f);
        }

        // A wrapping line of quiet text, such as how to use a tool.
        public static TextMeshProUGUI AddNote(RectTransform page, string text)
        {
            return UiPanelStyle.Default.Label(page, text, 13, FontStyles.Italic, UiPanelStyle.Default.TextMuted, 18f);
        }

        private void BuildHeader(string title, string keyHint, Action close)
        {
            var header = UiFactory.Create("Header", window);
            UiFactory.Stretch(header, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, -HeaderHeight), Vector2.zero);
            var image = header.gameObject.AddComponent<Image>();
            image.color = UiPanelStyle.Default.HeaderColor;
            var titleText = UiPanelStyle.Default.PanelText(
                UiFactory.Create("Title", header).gameObject,
                title,
                18,
                FontStyles.Bold,
                TextAlignmentOptions.Left,
                UiPanelStyle.Default.TextPrimary);
            UiFactory.Stretch(titleText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-80f, 0f));
            var hint = UiPanelStyle.Default.PanelText(
                UiFactory.Create("Key", header).gameObject,
                keyHint,
                13,
                FontStyles.Normal,
                TextAlignmentOptions.Right,
                UiPanelStyle.Default.TextMuted);
            UiFactory.Stretch(hint.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-44f, 0f));
            var closeButton = UiPanelStyle.Default.PanelButton(header, "X", close, true, UiButtonTone.Quiet);
            var closeRect = closeButton.GetComponent<RectTransform>();
            closeRect.anchorMin = new Vector2(1f, 0.5f);
            closeRect.anchorMax = new Vector2(1f, 0.5f);
            closeRect.pivot = new Vector2(1f, 0.5f);
            closeRect.anchoredPosition = new Vector2(-8f, 0f);
            closeRect.sizeDelta = new Vector2(28f, 26f);
        }

        private void BuildTabs()
        {
            tabs = UiFactory.Create("Tabs", window);
            UiFactory.Stretch(
                tabs,
                new Vector2(0f, 1f),
                Vector2.one,
                new Vector2(Padding, -(HeaderHeight + 6f + TabsHeight)),
                new Vector2(-Padding, -(HeaderHeight + 6f)));
            var layout = tabs.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 4f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = true;
        }

        private float BuildFooter(bool withButtons)
        {
            var height = StatusHeight + (withButtons ? FooterButtonHeight + 6f : 0f) + 2f * 8f;
            var footer = UiFactory.Create("Footer", window);
            UiFactory.Stretch(footer, Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, height));
            var image = footer.gameObject.AddComponent<Image>();
            image.color = UiPanelStyle.Default.HeaderColor;
            image.raycastTarget = false;
            status = UiPanelStyle.Default.PanelText(
                UiFactory.Create("Status", footer).gameObject,
                string.Empty,
                13,
                FontStyles.Normal,
                TextAlignmentOptions.TopLeft,
                UiPanelStyle.Default.TextSecondary);
            status.textWrappingMode = TextWrappingModes.Normal;
            status.overflowMode = TextOverflowModes.Truncate;
            UiFactory.Stretch(
                status.rectTransform,
                new Vector2(0f, 1f),
                Vector2.one,
                new Vector2(Padding, -(8f + StatusHeight)),
                new Vector2(-Padding, -8f));
            if (withButtons)
            {
                footerButtons = UiFactory.PanelRow(footer, FooterButtonHeight, 6f);
                UiFactory.Stretch(
                    footerButtons,
                    Vector2.zero,
                    new Vector2(1f, 0f),
                    new Vector2(Padding, 8f),
                    new Vector2(-Padding, 8f + FooterButtonHeight));
            }

            return height;
        }

        private void BuildScroll(float footerHeight)
        {
            var scrollObject = UiFactory.Create("Scroll", window).gameObject;
            UiFactory.Stretch(
                scrollObject.GetComponent<RectTransform>(),
                Vector2.zero,
                Vector2.one,
                new Vector2(Padding, footerHeight + 6f),
                new Vector2(-Padding, -(HeaderHeight + 6f + TabsHeight + 6f)));
            scroll = scrollObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;
            var viewport = UiFactory.Create("Viewport", scrollObject.transform);
            UiFactory.Stretch(viewport, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            // The viewport takes the scroll wheel and keeps clicks from reaching the world.
            viewport.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.01f);
            viewport.gameObject.AddComponent<RectMask2D>();
            scroll.viewport = viewport;
        }
    }
}
