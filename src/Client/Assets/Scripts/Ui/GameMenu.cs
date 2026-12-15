using System.Collections;
using Mmorpg.Client.Networking;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // Both pages share one place on the stack. The World keeps running behind them.
    [DisallowMultipleComponent]
    public sealed class GameMenu : MonoBehaviour
    {
        private UiWindowManager manager;
        private UiTheme theme;
        private TextCatalog texts;
        private WorldExit worldExit;
        private IGraphicsOutput graphics;
        private GraphicsPage graphicsPage;
        private TextMeshProUGUI placeholder;
        private UiStackEntry entry;
        private UiWindow menu;
        private UiWindow settings;
        private CanvasGroup actions;
        private TextMeshProUGUI status;
        private TextMeshProUGUI categoryTitle;
        private TextMeshProUGUI selectedLabel;
        private RectTransform selectionMark;

        public void Initialize(UiWindowManager windowManager, UiTheme uiTheme, TextCatalog uiTexts,
            WorldExit exit, IGraphicsOutput graphicsOutput)
        {
            manager = windowManager;
            theme = uiTheme;
            texts = uiTexts;
            worldExit = exit;
            graphics = graphicsOutput;
            manager.AddEscapeHandler(UiEscapeLevel.Fallback, Open);
        }

        private void Update()
        {
            if (graphicsPage != null && graphicsPage.Previewing)
            {
                graphicsPage.Tick();
            }
        }

        private void OnDestroy()
        {
            graphicsPage?.CancelPreview();
            if (manager != null)
            {
                manager.RemoveEscapeHandler(Open);
            }

            entry?.Remove();
        }

        private bool Open()
        {
            if (entry == null)
            {
                Build();
            }

            entry.Canvas.gameObject.SetActive(true);
            entry.SetOpen(true);
            status.gameObject.SetActive(false);
            ShowPage(menu);
            return true;
        }

        private void Back()
        {
            if (!actions.interactable)
            {
                return;
            }

            if (graphicsPage.Previewing)
            {
                graphicsPage.Revert();
                return;
            }

            if (settings.IsOpen)
            {
                ShowPage(menu);
                return;
            }

            entry.SetOpen(false);
            entry.Canvas.gameObject.SetActive(false);
        }

        private void ShowPage(UiWindow page)
        {
            menu.SetOpen(page == menu);
            settings.SetOpen(page == settings);
            page.FitBody();
        }

        private void Build()
        {
            var canvas = UiCanvas.Create(transform, "GameMenuCanvas", UiLayer.Menus, true);
            entry = manager.Register("GameMenu", UiLayer.Menus, canvas, Back, modal: true);
            var shade = UiFactory.Create("Shade", canvas.transform);
            UiFactory.Fill(shade);
            shade.gameObject.AddComponent<UnityEngine.UI.Image>().color = new Color(0f, 0f, 0f, 0.38f);

            menu = CreatePage("GameMenu", texts.Get("ui/game-menu/title"), 360f);
            actions = menu.gameObject.AddComponent<CanvasGroup>();
            AddAction("Settings", texts.Get("ui/game-menu/settings"), () =>
            {
                graphicsPage.Begin();
                ShowPage(settings);
            }, UiButtonTone.Primary);
            AddAction("Logout", texts.Get("ui/game-menu/logout"), Logout, UiButtonTone.Normal);
            AddAction("ExitGame", texts.Get("ui/game-menu/exit"), ExitGame, UiButtonTone.Danger);
            status = UiFactory.BodyText(theme, menu.Body, "Status", theme.BodySize, theme.TextColor, TextAlignmentOptions.Center);
            status.textWrappingMode = TextWrappingModes.Normal;

            settings = CreatePage("Settings", texts.Get("ui/game-menu/settings"), 860f);
            BuildCategories();
            var back = UiFactory.Button(theme, settings.Footer, texts.Get("ui/game-menu/back"), Back, preferredWidth: 150f);
            back.GetComponentInChildren<TextMeshProUGUI>().fontSize = theme.BodySize + 2f;
        }

        private void AddAction(string name, string title, System.Action action, UiButtonTone tone)
        {
            var button = UiFactory.Button(theme, menu.Body, title, action, tone);
            button.name = name;
            UiFactory.Layout(button, preferredHeight: theme.HeaderHeight, flexibleWidth: 1f);
            button.GetComponentInChildren<TextMeshProUGUI>().fontSize = theme.BodySize + 4f;
        }

        private UiWindow CreatePage(string name, string title, float width)
        {
            var page = UiWindow.Create(theme, entry.Canvas.transform, name, null, title, width);
            page.Place(new Vector2(0.5f, 0.5f), Vector2.zero);
            page.CloseRequested += Back;
            return page;
        }

        private void BuildCategories()
        {
            var row = UiFactory.Row(settings.Body, "Categories", -1f, theme.WindowPadding);
            var tabs = UiFactory.Column(row.transform, "Tabs", theme.SectionSpacing);
            // Keep the tabs in place when switching to a shorter category.
            UiFactory.Layout(tabs, preferredWidth: 180f, preferredHeight: 560f, flexibleWidth: 0f);
            var content = UiFactory.Column(row.transform, "Options", theme.SectionSpacing);
            UiFactory.Layout(content, preferredWidth: 0f, flexibleWidth: 1f);
            var inset = Mathf.RoundToInt(theme.WindowPadding);
            content.padding = new RectOffset(inset, inset, inset, inset);
            var panel = content.gameObject.AddComponent<UnityEngine.UI.Image>();
            panel.color = theme.HudPlateColor;
            panel.raycastTarget = false;
            categoryTitle = UiFactory.Heading(theme, content.transform, "Category", theme.TitleSize, TextAlignmentOptions.Left);
            placeholder = UiFactory.BodyText(theme, content.transform, "Placeholder", theme.BodySize, theme.MutedTextColor,
                TextAlignmentOptions.Left, texts.Get("ui/game-menu/placeholder"));
            graphicsPage = new GraphicsPage(theme, texts, settings, content.transform, graphics);

            selectionMark = UiFactory.Create("Selection", tabs.transform);
            var mark = selectionMark.gameObject.AddComponent<UnityEngine.UI.Image>();
            mark.color = theme.GoldTextColor;
            mark.raycastTarget = false;
            UiFactory.Stretch(selectionMark, Vector2.zero, Vector2.up, new Vector2(6f, 8f), new Vector2(10f, -8f));

            AddCategory(tabs.transform, texts.Get("ui/game-menu/game"));
            AddCategory(tabs.transform, texts.Get("ui/game-menu/interface"));
            AddCategory(tabs.transform, texts.Get("ui/game-menu/graphics"), isGraphics: true);
            AddCategory(tabs.transform, texts.Get("ui/game-menu/keybindings"));
            AddCategory(tabs.transform, texts.Get("ui/game-menu/sound"));
        }

        private void AddCategory(Transform parent, string title, bool isGraphics = false)
        {
            var button = UiFactory.Button(theme, parent, title, null);
            UiFactory.Layout(button, preferredHeight: theme.ButtonHeight + theme.SectionSpacing, flexibleWidth: 1f);
            var label = button.GetComponentInChildren<TextMeshProUGUI>();
            label.fontSize = theme.BodySize + 2f;
            button.onClick.AddListener(() => SelectCategory(label, isGraphics));
            if (selectedLabel == null)
            {
                SelectCategory(label, isGraphics);
            }
        }

        private void SelectCategory(TextMeshProUGUI label, bool isGraphics)
        {
            if (selectedLabel != null)
            {
                selectedLabel.color = theme.TextColor;
            }

            selectedLabel = label;
            selectedLabel.color = theme.GoldTextColor;
            selectionMark.SetParent(label.transform.parent, false);
            UiFactory.SetHeading(categoryTitle, label.text);
            placeholder.gameObject.SetActive(!isGraphics);
            graphicsPage.SetVisible(isGraphics);
            if (settings.IsOpen)
            {
                settings.FitBody();
            }
        }

        private void Logout()
        {
            if (actions.interactable)
            {
                StartCoroutine(LeaveWorld());
            }
        }

        private IEnumerator LeaveWorld()
        {
            actions.interactable = false;
            status.gameObject.SetActive(true);
            status.color = theme.TextColor;
            status.text = texts.Get("ui/game-menu/leaving");
            menu.FitBody();
            yield return worldExit.Leave(error =>
            {
                status.color = theme.DangerColor;
                status.text = AccountEntryPresentation.ErrorText(error, texts);
                menu.FitBody();
            }, null);
            actions.interactable = true;
        }

        private static void ExitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
