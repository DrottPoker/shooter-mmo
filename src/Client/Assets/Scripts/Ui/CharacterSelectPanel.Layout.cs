using System.Collections.Generic;
using Mmorpg.Client.Core;
using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // The roster and destination share one frame. A list is rebuilt only when its rows
    // change, so a double click lands on the row it started on.
    public sealed partial class CharacterSelectPanel
    {
        private readonly List<Button> characterRows = new List<Button>();
        private readonly List<string> characterRowIds = new List<string>();
        private readonly List<Button> shardRows = new List<Button>();
        private readonly List<TextMeshProUGUI> shardDetails = new List<TextMeshProUGUI>();
        private readonly List<string> shardRowIds = new List<string>();
        private readonly List<Button> bodyButtons = new List<Button>();
        private readonly List<TextMeshProUGUI> lookValues = new List<TextMeshProUGUI>();

        private TemporaryEntryScreen screen;
        private CanvasGroup controls;
        private TextMeshProUGUI accountText;
        private const float SelectionWidth = 944f;
        private const float CreationWidth = 576f;
        private RectTransform selectionPanel;
        private RectTransform roster;
        private RectTransform newCharacterRow;
        private RectTransform characterList;
        private RectTransform enterPage;
        private RectTransform createPage;
        private TextMeshProUGUI characterTitle;
        private RectTransform shardList;
        private TextMeshProUGUI enterWorldBlocker;
        private Button enterWorldButton;
        private TextMeshProUGUI enterWorldLabel;
        private TMP_InputField nameField;
        private RectTransform bodyRow;
        private RectTransform lookList;
        private TextMeshProUGUI lookNote;
        private Button cancelCreationButton;
        private TextMeshProUGUI statusText;
        private TextMeshProUGUI noticeText;
        private TextMeshProUGUI bodyNote;
        private TextMeshProUGUI enterHint;
        private int shownCharactersVersion = -1;
        private int shownShardsVersion = -1;
        private CharacterCreationLook shownLook;
        private int shownBodyIndex = -1;
        private bool wasCreating;
        private bool focusNameWhenIdle;

        public string StatusText
        {
            get { return statusText != null ? statusText.text : string.Empty; }
        }

        // Why the client left its last World, or empty.
        public string NoticeText
        {
            get { return noticeText != null && noticeText.gameObject.activeSelf ? noticeText.text : string.Empty; }
        }

        // How long a character that left still stands in the World, or empty.
        public string BodyNoteText
        {
            get { return bodyNote != null && bodyNote.gameObject.activeSelf ? bodyNote.text : string.Empty; }
        }

        private string CharacterNameInput
        {
            get { return nameField != null ? nameField.text.Trim() : string.Empty; }
        }

        private void ClearCharacterNameInput()
        {
            if (nameField != null)
            {
                nameField.text = string.Empty;
            }
        }

        private void BuildUi()
        {
            screen = TemporaryEntryScreen.Create(transform, ScreenName, panels);
            var controlsRect = UiFactory.Create("Controls", screen.Root);
            UiFactory.Stretch(controlsRect, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            controls = controlsRect.gameObject.AddComponent<CanvasGroup>();
            BuildTopBar(controlsRect);
            selectionPanel = screen.AddEntryPanel(controlsRect, "Selection", texts.Get("ui/characters/title"), SelectionWidth);
            preview = new CharacterSelectionPreview(transform, controlsRect, selectionPanel, panels.Theme);
            var columns = UiFactory.Row(selectionPanel, "Columns", -1f, 26f);
            UiFactory.Layout(columns).flexibleHeight = 1f;
            roster = screen.AddPage((RectTransform)columns.transform, "CharactersCard");
            UiFactory.Layout(roster, 342f, flexibleWidth: 0f);
            var world = screen.AddPage((RectTransform)columns.transform, "WorldCard");
            UiFactory.Layout(world, 0f, flexibleWidth: 1f).minWidth = 0f;
            BuildCharacterCard(roster);
            BuildWorldCard(world);

            statusText = panels.PanelText(
                UiFactory.Create("Status", screen.Root).gameObject,
                string.Empty,
                17,
                FontStyles.Normal,
                TextAlignmentOptions.Center,
                panels.TextPrimary);
            HudText.Floating(statusText);
            UiFactory.Stretch(
                statusText.rectTransform,
                new Vector2(0.5f, 0f),
                new Vector2(0.5f, 0f),
                new Vector2(-500f, 28f),
                new Vector2(500f, 84f));

            // Why the client left its last World.
            noticeText = panels.PanelText(
                UiFactory.Create("Notice", screen.Root).gameObject,
                exitNotice,
                16,
                FontStyles.Bold,
                TextAlignmentOptions.Center,
                panels.WarningColor);
            HudText.Floating(noticeText);
            UiFactory.Stretch(
                noticeText.rectTransform,
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(-500f, -140f),
                new Vector2(500f, -72f));
            noticeText.gameObject.SetActive(exitNotice.Length > 0);
        }

        private void ClearExitNotice()
        {
            exitNotice = string.Empty;
            if (noticeText != null)
            {
                noticeText.gameObject.SetActive(false);
            }
        }

        private void BuildTopBar(RectTransform parent)
        {
            var bar = UiFactory.Create("TopBar", parent);
            UiFactory.Stretch(bar, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, -64f), Vector2.zero);
            var theme = panels.Theme;
            bar.gameObject.AddComponent<Image>().color = theme != null ? theme.HudPlateColor : panels.HeaderColor;
            var title = UiFactory.Text(bar, "Title", theme != null ? theme.TitleFont : panels.TextFont,
                25f, panels.TextPrimary, TextAlignmentOptions.Left, TemporaryEntryScreen.GameTitle);
            title.characterSpacing = 5f;
            UiFactory.Stretch(title.rectTransform, Vector2.zero, new Vector2(0.3f, 1f),
                new Vector2(28f, 0f), Vector2.zero);

            var actions = UiFactory.PanelRow(bar, 34f, 10f);
            actions.anchorMin = new Vector2(1f, 0.5f);
            actions.anchorMax = new Vector2(1f, 0.5f);
            actions.pivot = new Vector2(1f, 0.5f);
            actions.anchoredPosition = new Vector2(-20f, 0f);
            actions.sizeDelta = new Vector2(560f, 34f);
            actions.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.MiddleRight;
            accountText = panels.PanelText(
                UiFactory.Create("Account", actions).gameObject,
                string.Empty,
                16,
                FontStyles.Normal,
                TextAlignmentOptions.Right,
                panels.TextSecondary);
            accountText.richText = false;
            accountText.textWrappingMode = TextWrappingModes.NoWrap;
            accountText.overflowMode = TextOverflowModes.Ellipsis;
            UiFactory.Layout(accountText, 0f, flexibleWidth: 1f).minWidth = 0f;
            panels.PanelButton(actions, texts.Get("ui/characters/refresh"), Refresh, true, UiButtonTone.Normal, 110f);
            panels.PanelButton(actions, texts.Get("ui/characters/log-out"), LogOut, true, UiButtonTone.Quiet, 110f);
        }

        private void BuildCharacterCard(RectTransform card)
        {
            screen.AddHeading(card, texts.Get("ui/characters/heading-characters"), 21);
            characterList = screen.AddScrollList(card, "CharacterList");
            newCharacterRow = screen.AddButtonRow(card, panels.MainButtonHeight);
            var create = panels.PanelButton(newCharacterRow, texts.Get("ui/characters/new-character"), OpenCreation, true, UiButtonTone.Normal);
            create.GetComponentInChildren<TextMeshProUGUI>().fontSize = panels.MainButtonSize;
        }

        private void BuildWorldCard(RectTransform card)
        {
            enterPage = screen.AddPage(card, "EnterPage");
            screen.AddHeading(enterPage, texts.Get("ui/characters/heading-shard"), 21);
            shardList = screen.AddScrollList(enterPage, "ShardList");
            screen.AddSpace(enterPage, 4f, false);
            characterTitle = screen.AddText(enterPage, string.Empty, 20, panels.TextPrimary);
            characterTitle.alignment = TextAlignmentOptions.Center;
            characterTitle.fontStyle = FontStyles.Bold;
            characterTitle.richText = false;
            characterTitle.textWrappingMode = TextWrappingModes.NoWrap;
            characterTitle.overflowMode = TextOverflowModes.Ellipsis;
            bodyNote = screen.AddText(enterPage, string.Empty, 15, panels.WarningColor);
            bodyNote.gameObject.name = "BodyNote";
            bodyNote.gameObject.SetActive(false);
            enterWorldBlocker = screen.AddText(enterPage, string.Empty, 15, panels.WarningColor);
            enterHint = screen.AddText(
                enterPage,
                texts.Get("ui/characters/enter-hint"),
                15,
                panels.TextMuted);
            enterHint.alignment = TextAlignmentOptions.Center;
            enterWorldButton = screen.AddMainButton(enterPage, texts.Get("ui/characters/enter-world"), BeginJoin);
            enterWorldLabel = enterWorldButton.GetComponentInChildren<TextMeshProUGUI>();

            createPage = screen.AddPage(card, "CreatePage");
            screen.AddHeading(createPage, texts.Get("ui/characters/new-character"), 21);
            nameField = screen.AddField(
                createPage,
                texts.Get("ui/characters/name"),
                string.Empty,
                texts.Get("ui/characters/name-placeholder"),
                TMP_InputField.ContentType.Standard,
                AccountEntryPresentation.CharacterNameLimit,
                texts.Get("ui/characters/name-hint"));
            panels.AddSection(createPage, texts.Get("ui/characters/heading-body"));
            bodyRow = screen.AddButtonRow(createPage, 34f);
            panels.AddSection(createPage, texts.Get("ui/characters/heading-look"));
            lookNote = screen.AddText(createPage, string.Empty, 13, panels.TextMuted);
            lookList = screen.AddScrollList(createPage, "LookList");
            var buttons = screen.AddButtonRow(createPage, panels.MainButtonHeight);
            cancelCreationButton = panels.PanelButton(
                buttons,
                texts.Get("ui/common/cancel"),
                () => state.SetCreating(false),
                true,
                UiButtonTone.Quiet,
                140f);
            var create = panels.PanelButton(buttons, texts.Get("ui/characters/create-character"), CreateCharacter, true, UiButtonTone.Primary);
            create.GetComponentInChildren<TextMeshProUGUI>().fontSize = panels.MainButtonSize;
        }

        private void OpenCreation()
        {
            state.SetCreating(true);
            TemporaryEntryScreen.Focus(nameField);
        }

        private void RefreshView()
        {
            if (screen == null)
            {
                return;
            }

            accountText.text = clientSession.Auth != null
                ? texts.Format("ui/characters/signed-in", MessageArgument.Text("username", clientSession.Auth.username))
                : string.Empty;
            RefreshCharacterRows();
            RefreshShardRows();

            var creating = state.IsCreating;
            var firstCharacter = creating && !state.CanCancelCreation;
            roster.gameObject.SetActive(!firstCharacter);
            newCharacterRow.gameObject.SetActive(!creating);
            selectionPanel.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, firstCharacter ? CreationWidth : SelectionWidth);
            enterPage.gameObject.SetActive(!creating);
            createPage.gameObject.SetActive(creating);
            if (creating)
            {
                RefreshCreation();
                focusNameWhenIdle |= !wasCreating;
            }
            else
            {
                RefreshEnterPage();
            }

            wasCreating = creating;
            RefreshBusy();
        }

        private void RefreshBusy()
        {
            if (controls == null)
            {
                return;
            }

            var busy = operationState.IsBusy;
            controls.interactable = !busy;
            enterWorldButton.interactable = state.CanEnterWorld;
            enterHint.gameObject.SetActive(waiting == null);
            enterWorldLabel.text = texts.Get(waiting != null ? "ui/visit/cancel" : operationState.Current == ClientOperation.JoinShard
                ? "ui/characters/entering-world"
                : "ui/characters/enter-world");
            cancelCreationButton.gameObject.SetActive(state.CanCancelCreation);

            // A field takes the caret only while the controls are enabled.
            if (!busy && focusNameWhenIdle && state.IsCreating)
            {
                focusNameWhenIdle = false;
                TemporaryEntryScreen.Focus(nameField);
            }
        }

        private void RefreshCharacterRows()
        {
            var characters = state.Characters;
            if (state.CharactersVersion != shownCharactersVersion)
            {
                shownCharactersVersion = state.CharactersVersion;
                TemporaryEntryScreen.FitList(characterList, characters.Count);
                ClearRows(characterList, characterRows, characterRowIds);
                foreach (var character in characters)
                {
                    var id = character.id;
                    var row = screen.AddListRow(
                        characterList,
                        character.name,
                        AccountEntryPresentation.CharacterDetail(character, texts),
                        null,
                        panels.TextSecondary,
                        () => state.SelectCharacter(id), out _);
                    row.gameObject.AddComponent<TemporaryDoubleClick>().DoubleClicked += () =>
                    {
                        if (state.SelectedCharacter != null && state.SelectedCharacter.id == id)
                        {
                            BeginJoin();
                        }
                    };
                    characterRows.Add(row);
                    characterRowIds.Add(id);
                }

                if (characters.Count == 0)
                {
                    screen.AddText(
                        characterList,
                        texts.Get(state.CharactersLoaded ? "ui/characters/no-characters" : "ui/characters/loading"),
                        14,
                        panels.TextMuted);
                }
            }

            var chosen = !state.IsCreating && state.SelectedCharacter != null ? state.SelectedCharacter.id : null;
            ToneRows(characterRows, characterRowIds, chosen);
        }

        private void RefreshShardRows()
        {
            var shards = state.Shards;
            if (state.ShardsVersion != shownShardsVersion)
            {
                shownShardsVersion = state.ShardsVersion;
                TemporaryEntryScreen.FitList(shardList, shards.Count);
                ClearRows(shardList, shardRows, shardRowIds);
                shardDetails.Clear();
                foreach (var shard in shards)
                {
                    var id = shard.id;
                    var row = screen.AddListRow(
                        shardList,
                        shard.displayName,
                        AccountEntryPresentation.ShardDetail(shard),
                        AccountEntryPresentation.ShardAvailability(shard, texts),
                        shard.isOnline ? panels.SuccessColor : panels.TextMuted,
                        () => state.SelectShard(id), out var detail);
                    row.interactable = shard.isOnline;
                    row.gameObject.AddComponent<TemporaryDoubleClick>().DoubleClicked += () =>
                    {
                        if (state.SelectedShard != null && state.SelectedShard.id == id)
                        {
                            BeginJoin();
                        }
                    };
                    shardDetails.Add(detail);
                    shardRows.Add(row);
                    shardRowIds.Add(id);
                }

                RefreshShardFriends();
            }

            ToneRows(shardRows, shardRowIds, state.SelectedShard != null ? state.SelectedShard.id : null);
        }

        private void RefreshEnterPage()
        {
            var character = state.SelectedCharacter;
            preview.Select(character);
            characterTitle.text = character != null
                ? character.name
                : texts.Get(state.CharactersLoaded ? "ui/characters/no-character-chosen" : "ui/characters/loading");
            if (character != null && state.SelectedShard != null)
            {
                characterTitle.text += AccountEntryPresentation.Separator + state.SelectedShard.displayName;
            }
            var blocker = state.CharactersLoaded ? AccountEntryPresentation.EnterWorldBlocker(state, texts) : null;
            enterWorldBlocker.text = blocker ?? string.Empty;
            enterWorldBlocker.gameObject.SetActive(blocker != null);
            RefreshBodyNote();
        }

        // Counts down while a character that left still stands in the World; the text goes when
        // the time is up, and it never blocks Enter World.
        private void RefreshBodyNote()
        {
            if (bodyNote == null)
            {
                return;
            }

            string note = null;
            if (notices != null && notices.TryGetBody(out var bodyCharacterId, out var secondsLeft))
            {
                note = waiting == null
                    ? AccountEntryPresentation.BodyNote(state, bodyCharacterId, secondsLeft, texts)
                    : texts.Format("ui/visit/countdown", MessageArgument.Text("seconds",
                        secondsLeft.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }

            var visible = note != null;
            if (bodyNote.gameObject.activeSelf != visible)
            {
                bodyNote.gameObject.SetActive(visible);
            }

            if (visible && !string.Equals(bodyNote.text, note, System.StringComparison.Ordinal))
            {
                bodyNote.text = note;
            }
        }

        // The body buttons and look rows are built again for another catalog or body model; a
        // stepped option only changes its value.
        private void RefreshCreation()
        {
            var look = state.CreationLook;
            var available = look != null && look.IsAvailable;
            preview.Create(available ? look.ToRequest() : null);
            lookNote.text = available
                ? string.Empty
                : texts.Get("ui/characters/look-not-loaded");
            lookNote.gameObject.SetActive(!available);
            if (look != shownLook || (available && look.BodyModelIndex != shownBodyIndex))
            {
                shownLook = look;
                shownBodyIndex = available ? look.BodyModelIndex : -1;
                BuildCreationRows(look, available);
            }

            if (!available)
            {
                return;
            }

            for (var index = 0; index < bodyButtons.Count; index++)
            {
                panels.SetButtonTone(
                    bodyButtons[index],
                    index == look.BodyModelIndex ? UiButtonTone.Primary : UiButtonTone.Normal);
            }

            for (var offer = 0; offer < lookValues.Count; offer++)
            {
                lookValues[offer].text = look.OptionLabel(offer, texts);
            }
        }

        private void BuildCreationRows(CharacterCreationLook look, bool available)
        {
            foreach (var button in bodyButtons)
            {
                Destroy(button.gameObject);
            }

            bodyButtons.Clear();
            lookValues.Clear();
            for (var index = lookList.childCount - 1; index >= 0; index--)
            {
                Destroy(lookList.GetChild(index).gameObject);
            }

            if (!available)
            {
                return;
            }

            for (var index = 0; index < look.BodyModelCount; index++)
            {
                var chosen = index;
                bodyButtons.Add(panels.PanelButton(
                    bodyRow,
                    AccountEntryPresentation.Words(look.BodyModelAt(index)),
                    () =>
                    {
                        look.SelectBodyModel(chosen);
                        RefreshCreation();
                    },
                    true,
                    UiButtonTone.Normal));
            }

            for (var offer = 0; offer < look.OfferCount; offer++)
            {
                var stepped = offer;
                lookValues.Add(panels.AddStepper(
                    lookList,
                    AccountEntryPresentation.OfferLabel(look.OfferKind(offer), look.OfferSlot(offer)),
                    step =>
                    {
                        look.StepOption(stepped, step);
                        RefreshCreation();
                    }));
            }
        }

        private void SetStatus(string text, Color color)
        {
            if (statusText == null)
            {
                return;
            }

            statusText.text = text ?? string.Empty;
            statusText.color = color;
        }

        private static void ClearRows(RectTransform list, List<Button> rows, List<string> ids)
        {
            rows.Clear();
            ids.Clear();
            for (var index = list.childCount - 1; index >= 0; index--)
            {
                Destroy(list.GetChild(index).gameObject);
            }
        }

        private void ToneRows(List<Button> rows, List<string> ids, string chosenId)
        {
            for (var index = 0; index < rows.Count; index++)
            {
                screen.SelectRow(rows[index], ids[index] == chosenId);
            }
        }
    }
}
