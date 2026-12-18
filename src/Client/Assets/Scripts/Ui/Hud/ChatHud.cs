using System;
using System.Collections.Generic;
using System.Globalization;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Networking;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Channel = Mmorpg.GameProtocol.RealtimeChatChannel;
using Outcome = Mmorpg.GameProtocol.RealtimeChatOutcome;

namespace Mmorpg.Client.Ui
{
    [DisallowMultipleComponent]
    public sealed class ChatHud : MonoBehaviour
    {
        private static readonly Color[] Colors =
        {
            Color.white, new Color(0.94f, 0.94f, 0.88f), new Color(0.47f, 0.85f, 1f), new Color(1f, 0.81f, 0.48f)
        };

        private readonly bool[] hidden = new bool[4];
        private readonly string[] names = new string[4];
        private readonly List<ChatLine> rows = new List<ChatLine>();
        private UiTheme theme;
        private TextCatalog texts;
        private GameMessageLog notices;
        private IChatConnection chat;
        private SocialWindow social;
        private IRealtimePartyChannel party;
        private CombatantViewLocator views;
        private WorldInputFocus focus;
        private RectTransform panel;
        private RectTransform content;
        private RectTransform menu;
        private TMP_InputField input;
        private TMP_Text destination;
        private SpeechBubbles bubbles;
        private RealtimeChatMessage selected;
        private Channel channel = Channel.Say;
        private bool showBubbles = true;
        private bool dirty = true;
        private ulong nextOperation;
        private ulong pending;
        private string submitted;
        private int closedFrame = -1;
        private float width;
        private float canvasWidth = -1;

        public void Initialize(UiTheme uiTheme, IChatConnection connection, IRealtimePartyChannel parties,
            CombatantViewLocator combatants, WorldInputFocus inputFocus, GameMessageLog messages,
            TextCatalog uiTexts, string shard, SocialWindow socialWindow = null)
        {
            theme = uiTheme;
            chat = connection;
            social = socialWindow;
            party = parties;
            views = combatants;
            focus = inputFocus;
            notices = messages;
            texts = uiTexts;
            names[(int)Channel.Say] = texts.Get("ui/chat/say");
            names[(int)Channel.Party] = texts.Get("ui/chat/party");
            names[(int)Channel.Shard] = shard;
        }

        private void OnEnable()
        {
            Build();
            chat.ChatMessageReceived += Receive;
            chat.ChatResultReceived += Result;
            chat.Cleared += Clear;
            if (chat.MutedUntil > 0)
            {
                ShowMute(chat.MutedUntil);
            }
        }

        private void OnDisable()
        {
            chat.ChatMessageReceived -= Receive;
            chat.ChatResultReceived -= Result;
            chat.Cleared -= Clear;
        }

        private void Clear()
        {
            pending = 0;
            submitted = null;
            input.text = string.Empty;
            input.DeactivateInputField();
            bubbles.Clear();
            foreach (var row in rows)
            {
                row.Clear();
            }

            menu.gameObject.SetActive(false);
            selected = null;
            dirty = true;
        }

        private void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame)
                && closedFrame != Time.frameCount && !focus.IsKeyboardHeldByInterface && !input.isFocused)
            {
                input.Select();
                input.ActivateInputField();
            }

            if (menu.gameObject.activeSelf && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame
                && !RectTransformUtility.RectangleContainsScreenPoint(menu, Mouse.current.position.ReadValue()))
            {
                menu.gameObject.SetActive(false);
            }
        }

        private void LateUpdate()
        {
            Refresh();
            bubbles.Update();
        }

        internal void Refresh()
        {
            var canvas = (RectTransform)panel.parent;
            if (!Mathf.Approximately(canvasWidth, canvas.rect.width))
            {
                canvasWidth = canvas.rect.width;
                HudLayout.PlaceChat(panel, theme);
                width = panel.sizeDelta.x;
                dirty = true;
            }

            if (!dirty)
            {
                return;
            }

            dirty = false;
            var count = 0;
            var height = 0f;
            for (var index = chat.History.Count - 1; index >= 0; index--)
            {
                var message = chat.History[index];
                var slot = (int)message.Channel;
                if (hidden[slot])
                {
                    continue;
                }

                if (count == rows.Count)
                {
                    rows.Add(MakeLine());
                }

                height += rows[count++].Bind(this, message, names[slot], Colors[slot], height, width - 20);
            }

            for (var i = count; i < rows.Count; i++)
            {
                rows[i].gameObject.SetActive(false);
            }

            content.sizeDelta = new Vector2(0, height);
        }

        private ChatLine MakeLine()
        {
            var label = UiFactory.BodyText(theme, content, "Message", 17, Color.white, TextAlignmentOptions.TopLeft);
            HudText.Floating(label);
            label.richText = false;
            label.parseCtrlCharacters = false;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.raycastTarget = true;
            return label.gameObject.AddComponent<ChatLine>();
        }

        internal static bool Parse(string draft, Channel current, out Channel target, out string text)
        {
            text = draft.Trim();
            target = current;
            if (!text.StartsWith("/", StringComparison.Ordinal))
            {
                return true;
            }

            var end = text.IndexOf(' ');
            switch ((end < 0 ? text : text.Substring(0, end)).ToLowerInvariant())
            {
                case "/s":
                case "/say": target = Channel.Say; break;
                case "/p":
                case "/party": target = Channel.Party; break;
                case "/shard": target = Channel.Shard; break;
                default: return false;
            }

            text = end < 0 ? string.Empty : text.Substring(end + 1).TrimStart();
            return true;
        }

        private void Submit(string draft)
        {
            closedFrame = Time.frameCount;
            if (pending != 0 || input.wasCanceled)
            {
                return;
            }

            if (!Parse(draft, channel, out var target, out var text))
            {
                Notice(texts.Get("ui/chat/command"));
                return;
            }

            SetChannel(target);
            if (text.Length == 0)
            {
                input.text = string.Empty;
                return;
            }

            if (text.Length > RealtimeProtocolLimits.MaximumChatTextLength)
            {
                Notice(texts.Get("ui/chat/invalid"));
                return;
            }

            if (chat.TrySend(new RealtimeChatSend(++nextOperation, target, text)))
            {
                pending = nextOperation;
                submitted = draft;
            }
            else
            {
                Notice(texts.Get("ui/chat/unavailable"));
            }
        }

        private void Receive(RealtimeChatMessage message)
        {
            // Rotate the oldest label to the bottom. Existing rows retain their measured text.
            if (!dirty && rows.Count > 0 && !hidden[(int)message.Channel])
            {
                var last = rows.Count - 1;
                if (rows[last].gameObject.activeSelf && rows.Count < 100)
                {
                    rows.Insert(0, MakeLine());
                }
                else
                {
                    var recycled = rows[last];
                    rows.RemoveAt(last);
                    rows.Insert(0, recycled);
                }
            }

            if (message.Channel == Channel.Say && showBubbles && !hidden[(int)Channel.Say])
            {
                bubbles.Show(message);
            }

            dirty = true;
        }

        private void Result(RealtimeChatResult result)
        {
            if (result.OperationId != 0 && result.OperationId == pending)
            {
                if (result.Outcome == Outcome.Sent && input.text == submitted)
                {
                    input.text = string.Empty;
                }

                submitted = null;
                pending = 0;
            }

            switch (result.Outcome)
            {
                case Outcome.Sent: break;
                case Outcome.InvalidText: Notice(texts.Get("ui/chat/invalid")); break;
                case Outcome.NoParty: Notice(texts.Get("ui/chat/alone")); break;
                case Outcome.SlowDown: Notice(texts.Get("ui/chat/slow")); break;
                case Outcome.NewAccount: Notice(texts.Get("ui/chat/young")); break;
                case Outcome.ShardBusy: Notice(texts.Get("ui/chat/busy")); break;
                case Outcome.Muted: ShowMute(result.MutedUntil); break;
                case Outcome.Unmuted: Notice(texts.Get("ui/chat/unmuted")); break;
                case Outcome.Silenced: Notice(texts.Get("ui/chat/silenced")); break;
                case Outcome.Cleared: Notice(texts.Get("ui/chat/cleared")); break;
                default: Notice(texts.Get("ui/chat/unavailable")); break;
            }
        }

        private void ShowMute(long until)
        {
            var date = DateTimeOffset.FromUnixTimeSeconds(until).ToLocalTime();
            Notice(texts.Format("ui/chat/muted", MessageArgument.Text("time", date.ToString("g", CultureInfo.CurrentCulture))));
        }

        private void Notice(string text)
        {
            var lines = notices.Messages;
            var now = Time.unscaledTime;
            if (lines.Count == 0 || lines[lines.Count - 1].Text != text || now - lines[lines.Count - 1].Time > 3f)
            {
                notices.Add(text, now);
            }
        }

        private void SetChannel(Channel target)
        {
            channel = target;
            destination.text = names[(int)channel];
            destination.color = Colors[(int)channel];
        }

        internal void OpenMenu(RealtimeChatMessage message, Vector2 position)
        {
            if (message.SenderEntityId == views.ControlledEntityId)
            {
                return;
            }

            selected = message;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(panel, position, null, out var point);
            menu.anchoredPosition = new Vector2(Mathf.Clamp(point.x, 0, width - menu.rect.width),
                Mathf.Clamp(point.y, menu.rect.height, HudLayout.ChatHeight) - HudLayout.ChatHeight);
            menu.gameObject.SetActive(true);
        }

        private void Invite()
        {
            menu.gameObject.SetActive(false);
            if (!party.TrySendPartyIntent(new RealtimePartyIntent(RealtimePartyIntentKind.Invite, selected.SenderEntityId)))
            {
                Notice(texts.Get("ui/party/unavailable"));
            }
        }

        private void Silence(Guid id)
        {
            menu.gameObject.SetActive(false);
            if (!chat.TrySilence(id))
            {
                Notice(texts.Get("ui/chat/unavailable"));
            }
        }

        private void Build()
        {
            if (panel != null)
            {
                dirty = true;
                return;
            }

            var canvas = UiCanvas.Create(transform, "ChatCanvas", UiLayer.Chat, true);
            bubbles = new SpeechBubbles(theme, views, UiCanvas.Create(transform, "SpeechCanvas", UiLayer.Speech, false));
            panel = UiFactory.Create("Chat", canvas.transform);
            var background = panel.gameObject.AddComponent<Image>();
            background.color = Color.clear;
            Rule(1f, -36f);
            Rule(0f, 4f);

            Filter(Channel.Say, 0, 0.15f);
            Filter(Channel.Party, 0.15f, 0.32f);
            Filter(Channel.Shard, 0.32f, 0.60f);
            var toggle = Tab(texts.Get("ui/chat/bubbles"), 0.60f, 0.78f);
            toggle.onClick.AddListener(() =>
            {
                showBubbles = !showBubbles;
                toggle.GetComponentInChildren<TMP_Text>().color = showBubbles ? theme.TextColor : theme.MutedTextColor;
                bubbles.Clear();
            });
            Tab(texts.Get("ui/chat/clear"), 0.78f, 1f).onClick.AddListener(() => Silence(Guid.Empty));

            var viewport = UiFactory.Create("History", panel);
            UiFactory.Stretch(viewport, Vector2.zero, Vector2.one, new Vector2(10, 48), new Vector2(-10, -40));
            viewport.gameObject.AddComponent<RectMask2D>();
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            content = UiFactory.Create("Lines", viewport);
            content.anchorMin = content.pivot = Vector2.zero;
            content.anchorMax = Vector2.right;
            scroll.content = content;
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 32;

            var sendTo = UiFactory.HudButton(theme, panel, names[1], () => SetChannel(channel == Channel.Shard ? Channel.Say : channel + 1));
            UiFactory.Stretch((RectTransform)sendTo.transform, Vector2.zero, new Vector2(0.24f, 0f), new Vector2(6, 6), new Vector2(-2, 42));
            destination = Caption(sendTo);
            SetChannel(channel);
            input = UiFactory.Field(theme, panel, "Draft", "", texts.Get("ui/chat/hint"), null, TMP_InputField.ContentType.Standard);
            UiFactory.Stretch((RectTransform)input.transform, new Vector2(0.24f, 0), Vector2.right, new Vector2(2, 6), new Vector2(-6, 42));
            input.characterLimit = RealtimeProtocolLimits.MaximumChatTextLength + 8;
            var field = input.GetComponent<Image>();
            field.color = Color.clear;
            HudText.Floating((TextMeshProUGUI)input.placeholder);
            HudText.Floating((TextMeshProUGUI)input.textComponent);
            input.onSelect.AddListener(_ => background.color = theme.ChatActiveColor);
            input.onDeselect.AddListener(_ => background.color = Color.clear);
            input.textComponent.parseCtrlCharacters = false;
            input.onSubmit.AddListener(Submit);
            input.onEndEdit.AddListener(_ => closedFrame = Time.frameCount);

            menu = UiFactory.Create("ChatActions", panel);
            UiFactory.Place(menu, Vector2.zero, new Vector2(230, social == null ? 76 : 184));
            UiFactory.Surface(menu.gameObject, theme.TooltipFrame, theme.WindowTint, theme.HudPlateColor);
            var invite = UiFactory.Button(theme, menu, texts.Get("ui/party/invite"), Invite);
            var silence = UiFactory.Button(theme, menu, texts.Get("ui/chat/silence"), () => Silence(selected.MessageId));
            UiFactory.Place((RectTransform)invite.transform, new Vector2(4, 3), new Vector2(222, 34));
            UiFactory.Place((RectTransform)silence.transform, new Vector2(4, 39), new Vector2(222, 34));
            if (social != null)
            {
                void OpenSocial(bool block)
                {
                    menu.gameObject.SetActive(false);
                    social.FromChat(selected.Name, block);
                }

                var add = UiFactory.Button(theme, menu, texts.Get("ui/social/add"), () => OpenSocial(false));
                var block = UiFactory.Button(theme, menu, texts.Get("ui/social/block"), () => OpenSocial(true));
                UiFactory.Place((RectTransform)add.transform, new Vector2(4, 75), new Vector2(222, 34));
                UiFactory.Place((RectTransform)block.transform, new Vector2(4, 111), new Vector2(222, 34));
                var message = UiFactory.Button(theme, menu, texts.Get("ui/mail/message"), () =>
                {
                    menu.gameObject.SetActive(false);
                    social.Compose(selected.Name);
                });
                UiFactory.Place((RectTransform)message.transform, new Vector2(4, 147), new Vector2(222, 34));
            }

            menu.gameObject.SetActive(false);
            Refresh();
        }

        private void Filter(Channel target, float start, float end)
        {
            var slot = (int)target;
            var button = Tab(names[slot], start, end);
            var label = Caption(button);
            label.color = Colors[slot];
            button.onClick.AddListener(() =>
            {
                hidden[slot] = !hidden[slot];
                label.color = hidden[slot] ? theme.MutedTextColor : Colors[slot];
                if (target == Channel.Say)
                {
                    bubbles.Clear();
                }

                menu.gameObject.SetActive(false);
                dirty = true;
            });
        }

        private void Rule(float anchor, float offset)
        {
            var rule = UiFactory.Image(panel, "Rule", theme.Separator, theme.SeparatorColor);
            rule.preserveAspect = false;
            var half = UiWindow.SeparatorHeight(theme) * 0.5f;
            UiFactory.Stretch(rule.rectTransform, new Vector2(0, anchor), new Vector2(1, anchor),
                new Vector2(0, offset - half), new Vector2(0, offset + half));
        }

        private Button Tab(string text, float start, float end)
        {
            var button = UiFactory.HudButton(theme, panel, text, null);
            UiFactory.Stretch((RectTransform)button.transform, new Vector2(start, 1), new Vector2(end, 1),
                new Vector2(2, -34), new Vector2(-2, -3));
            Caption(button);
            return button;
        }

        private static TMP_Text Caption(Button button)
        {
            var label = button.GetComponentInChildren<TMP_Text>();
            label.richText = false;
            label.enableAutoSizing = true;
            label.fontSizeMin = 10;
            label.fontSizeMax = 16;
            label.overflowMode = TextOverflowModes.Ellipsis;
            return label;
        }
    }
}
