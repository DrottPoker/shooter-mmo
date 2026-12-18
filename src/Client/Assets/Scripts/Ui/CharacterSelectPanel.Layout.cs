using System.Collections.Generic;
using Mmorpg.Client.Core;
using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // The widgets of CharacterSelect: a top bar with the account, Refresh, and Log Out; a card
    // with the character list and New Character; a card that shows the chosen character with the
    // shards and Enter World, or the creation of a character; and a status line below. A list is
    // built again only when its rows change, so a double click lands on the row it started on.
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
        private RectTransform characterList;
        private RectTransform enterPage;
        private RectTransform createPage;
        private TextMeshProUGUI characterTitle;
        private TextMeshProUGUI characterDetail;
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
            BuildCharacterCard(controlsRect);
            BuildWorldCard(controlsRect);

            statusText = panels.PanelText(
                UiFactory.Create("Status", screen.Root).gameObject,
                string.Empty,
                15,
                FontStyles.Normal,
                TextAlignmentOptions.Center,
                panels.TextSecondary);
            statusText.textWrappingMode = TextWrappingModes.Normal;
            UiFactory.Stretch(
                statusText.rectTransform,
                new Vector2(0.5f, 0f),
                new Vector2(0.5f, 0f),
                new Vector2(-500f, 28f),
                new Vector2(500f, 84f));

            // Why the client left its last World, between the top bar and the cards.
            noticeText = panels.PanelText(
                UiFactory.Create("Notice", screen.Root).gameObject,
                exitNotice,
                16,
                FontStyles.Bold,
                TextAlignmentOptions.Center,
                panels.WarningColor);
            noticeText.textWrappingMode = TextWrappingModes.Normal;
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
            UiFactory.Stretch(bar, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, -60f), Vector2.zero);
            bar.gameObject.AddComponent<Image>().color = panels.HeaderColor;
            var title = panels.PanelText(
                UiFactory.Create("Title", bar).gameObject,
                TemporaryEntryScreen.GameTitle + "   <size=15><color=" + UiFactory.RgbTag(panels.TextMuted)
                    + ">" + texts.Get("ui/characters/title") + "</color></size>",
                22,
                FontStyles.Bold,
                TextAlignmentOptions.Left,
                panels.TextPrimary);
            UiFactory.Stretch(title.rectTransform, Vector2.zero, Vector2.one, new Vector2(24f, 0f), new Vector2(-24f, 0f));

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
                14,
                FontStyles.Normal,
                TextAlignmentOptions.Right,
                panels.TextSecondary);
            accountText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            panels.PanelButton(actions, texts.Get("ui/characters/refresh"), Refresh, true, UiButtonTone.Normal, 110f);
            panels.PanelButton(actions, texts.Get("ui/characters/log-out"), LogOut, true, UiButtonTone.Quiet, 110f);
        }

        private void BuildCharacterCard(RectTransform parent)
        {
            var card = screen.AddCard(parent, "CharactersCard", new Vector2(-320f, -4f), new Vector2(340f, 660f), false);
            panels.AddSection(card, texts.Get("ui/characters/heading-characters"));
            characterList = screen.AddScrollList(card, "CharacterList");
            var row = screen.AddButtonRow(card, 40f);
            panels.PanelButton(row, texts.Get("ui/characters/new-character"), () => OpenCreation(), true, UiButtonTone.Normal);
        }

        private void BuildWorldCard(RectTransform parent)
        {
            var card = screen.AddCard(parent, "WorldCard", new Vector2(180f, -4f), new Vector2(620f, 660f), false);

            enterPage = screen.AddPage(card, "EnterPage");
            characterTitle = screen.AddHeading(enterPage, string.Empty, 28);
            characterDetail = screen.AddText(enterPage, string.Empty, 14, panels.TextSecondary);
            bodyNote = screen.AddText(enterPage, string.Empty, 13, panels.WarningColor);
            bodyNote.gameObject.name = "BodyNote";
            bodyNote.gameObject.SetActive(false);
            screen.AddSpace(enterPage, 8f, false);
            panels.AddSection(enterPage, texts.Get("ui/characters/heading-shard"));
            shardList = screen.AddScrollList(enterPage, "ShardList");
            enterWorldBlocker = screen.AddText(enterPage, string.Empty, 13, panels.WarningColor);
            enterWorldButton = screen.AddMainButton(enterPage, texts.Get("ui/characters/enter-world"), BeginJoin);
            enterWorldLabel = enterWorldButton.GetComponentInChildren<TextMeshProUGUI>();
            enterHint = screen.AddText(
                enterPage,
                texts.Get("ui/characters/enter-hint"),
                12,
                panels.TextMuted);

            createPage = screen.AddPage(card, "CreatePage");
            screen.AddHeading(createPage, texts.Get("ui/characters/new-character"), 24);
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
            var buttons = screen.AddButtonRow(createPage, 44f);
            cancelCreationButton = panels.PanelButton(
                buttons,
                texts.Get("ui/common/cancel"),
                () => state.SetCreating(false),
                true,
                UiButtonTone.Quiet,
                140f);
            var create = panels.PanelButton(buttons, texts.Get("ui/characters/create-character"), CreateCharacter, true, UiButtonTone.Primary);
            create.GetComponentInChildren<TextMeshProUGUI>().fontSize = 17;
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
                    detail.richText = false;
                    detail.parseCtrlCharacters = false;
                    detail.overflowMode = TextOverflowModes.Ellipsis;
                    detail.textWrappingMode = TextWrappingModes.NoWrap;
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
            characterTitle.text = character != null
                ? character.name
                : texts.Get(state.CharactersLoaded ? "ui/characters/no-character-chosen" : "ui/characters/loading");
            characterDetail.text = AccountEntryPresentation.CharacterDetail(character, texts);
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
                panels.SetButtonTone(
                    rows[index],
                    ids[index] == chosenId ? UiButtonTone.Primary : UiButtonTone.Normal);
            }
        }
    }
}
