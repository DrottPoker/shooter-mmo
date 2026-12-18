using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // A code-built full screen of the account entry flow, LoginMenu and CharacterSelect: cards on
    // a shared landscape. It keeps the keyboard rules of a form: Tab and Shift+Tab move between the
    // visible text fields in the order they were added, and Enter runs the main action of the
    // screen. A clicked button never keeps the selection, so Enter cannot click it a second time.
    public sealed class TemporaryEntryScreen
    {
        public const string GameTitle = "MMORPG";

        private const float RowHeight = 68f;
        private const float RowGap = 6f;
        private readonly UiPanelStyle panels;

        private readonly List<TMP_InputField> fields = new List<TMP_InputField>();
        private GameObject canvasObject;

        private TemporaryEntryScreen(UiPanelStyle style)
        {
            panels = style ?? UiPanelStyle.Default;
        }

        public RectTransform Root { get; private set; }

        public static TemporaryEntryScreen Create(
            Transform parent, string name, UiPanelStyle style = null, UiLayer layer = UiLayer.EntryScreen)
        {
            var screen = new TemporaryEntryScreen(style);
            screen.canvasObject = UiCanvas.Create(parent, name + "Canvas", layer, true).gameObject;

            screen.Root = UiFactory.Create(name, screen.canvasObject.transform);
            UiFactory.Stretch(screen.Root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            screen.Root.gameObject.AddComponent<Image>().color = screen.panels.BackdropColor;
            // Even the widest display leaves room for the registration form and its footer.
            var scaler = screen.canvasObject.GetComponent<CanvasScaler>();
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            scaler.referenceResolution = new Vector2(1440f, UiCanvas.ReferenceResolution.y);
            screen.AddBackdrop();
            return screen;
        }

        // Scale the picture to cover the screen without stretching the landscape.
        private void AddBackdrop()
        {
            var theme = panels.Theme;
            if (theme == null || theme.EntryBackdrop == null)
            {
                return;
            }

            var art = UiFactory.Image(Root, "Landscape", theme.EntryBackdrop, theme.EntryBackdropTint);
            var fit = art.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectRatio = art.sprite.rect.width / art.sprite.rect.height;
            fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        }

        // A common title, crest and rule for both steps of account entry.
        public RectTransform AddEntryPanel(RectTransform parent, string name, string title, float width)
        {
            var panel = AddCard(parent, name, Vector2.zero, new Vector2(width, 0f), true);
            panel.anchorMin = panel.anchorMax = new Vector2(0.64f, 0.5f);
            panel.pivot = new Vector2(0.5f, 0.5f);
            var layout = panel.GetComponent<VerticalLayoutGroup>();
            layout.spacing = 12f;
            layout.padding = new RectOffset(34, 34, 42, 30);
            var theme = panels.Theme;
            if (theme != null && theme.EntryCrest != null)
            {
                var crest = UiFactory.Image(panel, "Crest", theme.EntryCrest, Color.white);
                UiFactory.Layout(crest).ignoreLayout = true;
                crest.rectTransform.anchorMin = crest.rectTransform.anchorMax = new Vector2(0.5f, 1f);
                crest.rectTransform.sizeDelta = new Vector2(86f, 86f);
                crest.rectTransform.anchoredPosition = Vector2.zero;
            }

            var heading = AddHeading(panel, title, 36);
            heading.gameObject.name = "Heading";
            heading.fontStyle = FontStyles.Normal;
            heading.characterSpacing = 5f;
            heading.alignment = TextAlignmentOptions.Center;
            if (theme != null && theme.Separator != null)
            {
                var line = UiFactory.Image(panel, "Divider", theme.Separator, theme.SeparatorColor);
                line.preserveAspect = false;
                UiFactory.Layout(line, preferredHeight: UiWindow.SeparatorHeight(theme));
                var mark = UiFactory.Image(line.transform, "Mark", theme.DividerMark, Color.white);
                mark.rectTransform.sizeDelta = new Vector2(10f, 10f);
            }

            return panel;
        }

        public Button AddTab(RectTransform parent, string title, Action action)
        {
            var root = UiFactory.Create(title + "Tab", parent);
            UiFactory.Layout(root, 0f, flexibleWidth: 1f);
            UiFactory.Surface(root.gameObject, null, Color.clear, Color.clear);
            var label = UiFactory.Text(root, "Label", panels.TextFont, 19f, panels.TextPrimary,
                TextAlignmentOptions.Center, title);
            label.fontStyle = FontStyles.Bold;
            UiFactory.Stretch(label.rectTransform, Vector2.zero, Vector2.one, new Vector2(0f, 6f), Vector2.zero);
            var rule = UiFactory.Surface(UiFactory.Create("Underline", root).gameObject, null,
                Color.clear, panels.AccentColor, false);
            UiFactory.Stretch(rule.rectTransform, Vector2.zero, Vector2.right, Vector2.zero, new Vector2(0f, 2f));
            var button = UiFactory.BindButton(root.gameObject, label, action);
            var colors = button.colors;
            colors.highlightedColor = panels.AccentColor;
            button.colors = colors;
            return button;
        }

        public void SetTab(Button button, bool selected)
        {
            button.targetGraphic.color = selected ? panels.AccentColor : panels.TextSecondary;
            button.transform.Find("Underline").gameObject.SetActive(selected);
        }

        public void Destroy()
        {
            if (canvasObject != null)
            {
                UnityEngine.Object.Destroy(canvasObject);
                canvasObject = null;
            }
        }

        // Applies the keyboard rules for this frame; true when Enter was pressed.
        public bool ReadKeys()
        {
            var eventSystem = EventSystem.current;
            var selected = eventSystem != null ? eventSystem.currentSelectedGameObject : null;
            if (selected != null && selected.GetComponent<TMP_InputField>() == null)
            {
                eventSystem.SetSelectedGameObject(null);
            }

            var keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return false;
            }

            if (keyboard.tabKey.wasPressedThisFrame)
            {
                FocusNext(keyboard.shiftKey.isPressed ? -1 : 1);
            }

            return keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame;
        }

        // Puts the caret in a field and selects its text, so typing replaces it.
        public static void Focus(TMP_InputField field)
        {
            if (field == null || !field.isActiveAndEnabled || !field.IsInteractable())
            {
                return;
            }

            field.Select();
            field.ActivateInputField();
        }

        // A bordered card whose rows stack from the top, placed from the middle of the screen. A
        // card that fits its content grows downward from its top edge at the position, so a page
        // change does not move the rows above it; otherwise the position is its middle, and a row
        // with a flexible height takes the space left.
        public RectTransform AddCard(
            RectTransform parent,
            string name,
            Vector2 position,
            Vector2 size,
            bool fitContent)
        {
            var card = UiFactory.Create(name, parent);
            card.anchorMin = new Vector2(0.5f, 0.5f);
            card.anchorMax = new Vector2(0.5f, 0.5f);
            card.pivot = new Vector2(0.5f, fitContent ? 1f : 0.5f);
            card.anchoredPosition = position;
            card.sizeDelta = size;
            panels.PanelBackground(card.gameObject);
            var layout = AddStackLayout(card.gameObject, 8f);
            layout.padding = new RectOffset(24, 24, 22, 22);
            if (fitContent)
            {
                card.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            }

            return card;
        }

        // A part of a card that is shown or hidden as one, such as a tab's page; it takes the
        // height its parent has left.
        public RectTransform AddPage(RectTransform parent, string name)
        {
            var page = UiFactory.Create(name, parent);
            AddStackLayout(page.gameObject, 8f);
            page.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            return page;
        }

        // Empty space; a flexible one pushes the rows below it to the bottom.
        public void AddSpace(RectTransform parent, float height, bool flexible)
        {
            var layout = UiFactory.Create("Space", parent).gameObject.AddComponent<LayoutElement>();
            layout.minHeight = height;
            layout.preferredHeight = height;
            layout.flexibleHeight = flexible ? 1f : 0f;
        }

        public TextMeshProUGUI AddHeading(RectTransform parent, string text, int fontSize)
        {
            var label = panels.Label(parent, text, fontSize, FontStyles.Bold, panels.TextPrimary, fontSize + 10f);
            if (panels.Theme != null && panels.Theme.TitleFont != null)
            {
                label.font = panels.Theme.TitleFont;
                label.color = panels.Theme.TitleColor;
                label.alignment = TextAlignmentOptions.Center;
            }

            return label;
        }

        // A wrapping line of secondary or quiet text.
        public TextMeshProUGUI AddText(RectTransform parent, string text, int fontSize, Color color)
        {
            return panels.Label(parent, text, fontSize, FontStyles.Normal, color, fontSize + 6f);
        }

        // A labeled text field with an optional quiet hint below it; Tab reaches it in the order
        // the fields were added.
        public TMP_InputField AddField(
            RectTransform parent,
            string label,
            string value,
            string placeholder,
            TMP_InputField.ContentType contentType,
            int characterLimit,
            string hint)
        {
            var group = UiFactory.Create(label + "Field", parent).gameObject;
            AddStackLayout(group, 4f);
            panels.Label(group.transform, label, 16, FontStyles.Bold, panels.TextPrimary, 21f);
            var field = panels.TextField(
                group.transform,
                value,
                placeholder,
                contentType,
                characterLimit,
                panels.EntryFieldHeight);
            field.pointSize = 18f;
            var focus = UiFactory.Surface(UiFactory.Create("Focus", field.transform).gameObject, null,
                Color.clear, panels.AccentColor, false);
            UiFactory.Stretch(focus.rectTransform, Vector2.zero, Vector2.right, new Vector2(9f, 0f), new Vector2(-9f, 2f));
            focus.enabled = false;
            field.onSelect.AddListener(_ => focus.enabled = true);
            field.onDeselect.AddListener(_ => focus.enabled = false);
            if (!string.IsNullOrEmpty(hint))
            {
                panels.Label(group.transform, hint, 15, FontStyles.Normal, panels.TextSecondary, 19f);
            }

            fields.Add(field);
            return field;
        }

        // The large button of a card's main action.
        public Button AddMainButton(RectTransform parent, string label, Action onClick)
        {
            var button = panels.PanelButton(parent, label, onClick, true, UiButtonTone.Primary);
            var layout = button.GetComponent<LayoutElement>();
            layout.minHeight = panels.MainButtonHeight;
            layout.preferredHeight = panels.MainButtonHeight;
            button.GetComponentInChildren<TextMeshProUGUI>().fontSize = panels.MainButtonSize;
            return button;
        }

        // A row of buttons that share its width, such as tabs.
        public RectTransform AddButtonRow(RectTransform parent, float height)
        {
            var row = UiFactory.PanelRow(parent, height, panels.RowGap);
            var layout = row.GetComponent<LayoutElement>();
            layout.minHeight = height;
            // The row's layout group would report a flexible height and take a card's spare space.
            layout.flexibleHeight = 0f;
            return row;
        }

        // A scrolling list that takes the height its parent has left; returns the content to add
        // rows to.
        public RectTransform AddScrollList(RectTransform parent, string name)
        {
            var scrollObject = UiFactory.Create(name, parent).gameObject;
            var scrollLayout = scrollObject.AddComponent<LayoutElement>();
            scrollLayout.minHeight = RowHeight;
            scrollLayout.preferredHeight = 242f;
            scrollLayout.flexibleHeight = 1f;
            var scroll = scrollObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;
            var viewport = UiFactory.Create("Viewport", scrollObject.transform);
            UiFactory.Stretch(viewport, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            // The viewport takes the scroll wheel between the rows.
            viewport.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.01f);
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = UiFactory.Create("Content", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;
            AddStackLayout(content.gameObject, RowGap);
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = viewport;
            scroll.content = content;
            return content;
        }

        // Reserve only visible rows. Larger rosters keep scrolling inside the frame.
        public static void FitList(RectTransform content, int count)
        {
            var rows = Mathf.Clamp(count, 2, 5);
            var scroll = content.GetComponentInParent<ScrollRect>(true);
            scroll.GetComponent<LayoutElement>().preferredHeight = rows * RowHeight + (rows - 1) * RowGap;
        }

        // A row of a list that a click chooses: a title, a detail line below it, and a note on
        // the right, such as whether a shard is online.
        public Button AddListRow(
            RectTransform list,
            string title,
            string detail,
            string note,
            Color noteColor,
            Action onClick,
            out TextMeshProUGUI detailText)
        {
            var rowObject = UiFactory.Create("ListRow", list).gameObject;
            var frame = panels.Theme != null ? panels.Theme.ButtonFrame : null;
            var image = UiFactory.Surface(rowObject, frame, panels.ButtonQuietColor, panels.ButtonQuietColor);
            var selection = UiFactory.Surface(UiFactory.Create("SelectionEdge", rowObject.transform).gameObject, null,
                Color.clear, panels.AccentColor, false);
            UiFactory.Stretch(selection.rectTransform, Vector2.zero, Vector2.up, new Vector2(1f, 8f), new Vector2(4f, -8f));
            var button = UiFactory.BindButton(rowObject, image, onClick);
            var layout = rowObject.AddComponent<LayoutElement>();
            layout.minHeight = RowHeight;
            layout.preferredHeight = RowHeight;
            layout.flexibleWidth = 1f;
            var noteWidth = string.IsNullOrEmpty(note) ? 0f : 130f;
            var titleText = panels.PanelText(
                UiFactory.Create("Title", button.transform).gameObject,
                title,
                19,
                FontStyles.Bold,
                TextAlignmentOptions.BottomLeft,
                panels.TextPrimary);
            LimitToRow(titleText);
            UiFactory.Stretch(
                titleText.rectTransform,
                new Vector2(0f, 0.5f),
                Vector2.one,
                new Vector2(14f, 2f),
                new Vector2(-(14f + noteWidth), -6f));
            detailText = panels.PanelText(
                UiFactory.Create("Detail", button.transform).gameObject,
                detail,
                15,
                FontStyles.Normal,
                TextAlignmentOptions.TopLeft,
                panels.TextSecondary);
            LimitToRow(detailText);
            UiFactory.Stretch(
                detailText.rectTransform,
                Vector2.zero,
                new Vector2(1f, 0.5f),
                new Vector2(14f, 6f),
                new Vector2(-(14f + noteWidth), -2f));
            if (noteWidth > 0f)
            {
                var noteText = panels.PanelText(
                    UiFactory.Create("Note", button.transform).gameObject,
                    note,
                    15,
                    FontStyles.Bold,
                    TextAlignmentOptions.Right,
                    noteColor);
                LimitToRow(noteText);
                UiFactory.Stretch(
                    noteText.rectTransform,
                    new Vector2(1f, 0f),
                    Vector2.one,
                    new Vector2(-(14f + noteWidth), 0f),
                    new Vector2(-14f, 0f));
            }

            return button;
        }

        private static void LimitToRow(TextMeshProUGUI label)
        {
            label.richText = false;
            label.parseCtrlCharacters = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
        }

        public void SelectRow(Button row, bool selected)
        {
            panels.SetButtonTone(row, selected ? UiButtonTone.Primary : UiButtonTone.Quiet);
            row.transform.Find("SelectionEdge").gameObject.SetActive(selected);
        }

        // A status line for the result of the last action, as tall as two lines so the card does
        // not move when a message wraps.
        public TextMeshProUGUI AddStatus(RectTransform parent)
        {
            var status = panels.Label(parent, string.Empty, 14, FontStyles.Normal, panels.TextSecondary, 40f);
            status.alignment = TextAlignmentOptions.TopLeft;
            status.gameObject.name = "Status";
            return status;
        }

        private void FocusNext(int step)
        {
            var visible = new List<TMP_InputField>(fields.Count);
            foreach (var field in fields)
            {
                if (field != null && field.isActiveAndEnabled && field.IsInteractable())
                {
                    visible.Add(field);
                }
            }

            if (visible.Count == 0)
            {
                return;
            }

            var current = -1;
            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            for (var index = 0; index < visible.Count; index++)
            {
                if (visible[index].isFocused || visible[index].gameObject == selected)
                {
                    current = index;
                }
            }

            var next = current < 0
                ? (step > 0 ? 0 : visible.Count - 1)
                : (current + step + visible.Count) % visible.Count;
            Focus(visible[next]);
        }

        private static VerticalLayoutGroup AddStackLayout(GameObject target, float spacing)
        {
            var layout = target.AddComponent<VerticalLayoutGroup>();
            layout.spacing = spacing;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            return layout;
        }
    }

    // Reports a double click with the left button, such as on a character to enter the World.
    public sealed class TemporaryDoubleClick : MonoBehaviour, IPointerClickHandler
    {
        public event Action DoubleClicked;

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && eventData.clickCount == 2)
            {
                DoubleClicked?.Invoke();
            }
        }
    }
}
