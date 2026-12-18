using System;
using System.Globalization;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.Client.Networking;
using Mmorpg.Client.WorldActors;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Intent = Mmorpg.GameProtocol.RealtimePartyIntentKind;
using Notice = Mmorpg.GameProtocol.RealtimePartyNoticeKind;

namespace Mmorpg.Client.Ui
{
    [DisallowMultipleComponent]
    public sealed class PartyHud : MonoBehaviour, IWorldMenuProvider
    {
        private const int InviteAction = 1;
        private const float Width = UnitFrameView.PlayerWidth;
        private const float Top = 144f;
        private const float Row = 74f;

        private UiTheme theme;
        private TextCatalog texts;
        private GameMessageLog messages;
        private IRealtimePartyChannel party;
        private CombatTargetingController targeting;
        private CombatantViewLocator views;
        private WorldMenuController menu;
        private InventoryClientState inventory;
        private RectTransform loot;
        private TextMeshProUGUI lootTitle;
        private TextMeshProUGUI lootName;
        private RealtimePartyLootRoll shownRoll;
        private int secondsLeft = -1;
        private RectTransform invitation;
        private TextMeshProUGUI inviter;
        private RectTransform roster;
        private TextMeshProUGUI title;
        private GameObject leader;
        private readonly MemberFrame[] frames = new MemberFrame[RealtimeProtocolLimits.MaximumPartyMembers - 1];
        private RealtimePartyInvitation shownInvitation;
        private RealtimePartyState shownState;
        private ulong shownOwner;
        private ulong managing;

        public void Initialize(
            UiTheme uiTheme,
            IRealtimePartyChannel channel,
            CombatTargetingController combatTargeting,
            CombatantViewLocator combatantViews,
            WorldMenuController worldMenu,
            GameMessageLog gameMessages,
            TextCatalog uiTexts,
            InventoryClientState inventoryState = null)
        {
            theme = uiTheme;
            party = channel;
            targeting = combatTargeting;
            views = combatantViews;
            menu = worldMenu;
            messages = gameMessages;
            texts = uiTexts;
            inventory = inventoryState;
        }

        private void OnEnable()
        {
            menu.AddProvider(this, WorldMenuOrder.Party);
            party.PartyNoticeReceived += OnNotice;
            party.PartyLootRollReceived += OnRoll;
        }

        private void OnDisable()
        {
            menu.RemoveProvider(this);
            party.PartyNoticeReceived -= OnNotice;
            party.PartyLootRollReceived -= OnRoll;
            managing = 0;
        }

        public void AddWorldMenuOptions(WorldMenuBuilder builder)
        {
            // Only offer an invitation after Attack or Select. It can never become a left click.
            var count = builder.Options.Count;
            for (var index = 0; index < count; index++)
            {
                var option = builder.Options[index];
                if (ReferenceEquals(option.Provider, targeting) && CanInvite(option))
                {
                    builder.Add(WorldMenuOption.ForTarget(
                        this, InviteAction, option.TargetIndex, option.Candidate, texts.Get("ui/party/invite"),
                        option.TargetName, WorldMenuTargetStyle.Player, entityId: option.EntityId, passive: true));
                }
            }
        }

        private bool CanInvite(WorldMenuOption option)
        {
            var player = option.Candidate.Player;
            var owner = views.ControlledEntityId;
            if (player == null || !option.Candidate.IsActive || player.NetworkEntityId != option.EntityId
                || owner == 0 || option.EntityId == owner || party.Member(option.EntityId) != null)
            {
                return false;
            }

            var state = party.State;
            return state == null || state.Members.Length == 0
                || (state.Members.Length < RealtimeProtocolLimits.MaximumPartyMembers
                    && party.Member(owner)?.SeatId == state.LeaderSeatId);
        }

        public bool ExecuteWorldMenuOption(WorldMenuOption option)
        {
            return option.Action == InviteAction && CanInvite(option)
                && Send(Intent.Invite, option.EntityId);
        }

        private bool Send(Intent kind, ulong target)
        {
            managing = 0;
            return target != 0 && party.TrySendPartyIntent(new RealtimePartyIntent(kind, target));
        }

        private void LateUpdate()
        {
            Refresh();
        }

        internal void Refresh()
        {
            if (roster == null)
            {
                if (party.PendingRoll == null && party.Invitation == null && (party.State == null || party.State.Members.Length == 0))
                {
                    return;
                }

                Build();
            }

            RefreshLoot();
            if (shownInvitation != party.Invitation)
            {
                shownInvitation = party.Invitation;
                invitation.gameObject.SetActive(shownInvitation != null);
                inviter.text = shownInvitation?.InviterName ?? string.Empty;
            }

            if (shownState != party.State || shownOwner != views.ControlledEntityId)
            {
                shownState = party.State;
                shownOwner = views.ControlledEntityId;
                RefreshRoster();
            }

            if (roster.gameObject.activeSelf)
            {
                foreach (var frame in frames)
                {
                    frame.UpdateSelection();
                }
            }
        }

        private void RefreshRoster()
        {
            var self = party.Member(shownOwner);
            roster.gameObject.SetActive(self != null);
            if (self == null)
            {
                managing = 0;
                return;
            }

            var isLeader = self.SeatId == shownState.LeaderSeatId;
            leader.SetActive(isLeader);
            title.text = texts.Format("ui/party/header",
                MessageArgument.Text("count", shownState.Members.Length.ToString(CultureInfo.InvariantCulture)),
                MessageArgument.Text("max", RealtimeProtocolLimits.MaximumPartyMembers.ToString(CultureInfo.InvariantCulture)));
            var index = 0;
            foreach (var member in shownState.Members)
            {
                if (member != self)
                {
                    frames[index++].Show(member, isLeader);
                }
            }

            while (index < frames.Length)
            {
                frames[index++].Hide();
            }

            if (managing != 0 && (!isLeader || Array.TrueForAll(frames, frame => frame.SeatId != managing)))
            {
                managing = 0;
            }
        }

        private void Build()
        {
            var canvas = UiCanvas.Create(transform, "PartyHudCanvas", UiLayer.Party, true);
            var position = new Vector2(theme.ScreenMargin, theme.ScreenMargin + Top);
            invitation = Plate(canvas.transform, "PartyInvitation", position, Width, 108f);
            Label(invitation, "Invitation", 12, 8, 276, theme.LabelSize, theme.TitleColor, texts.Get("ui/party/invitation"));
            inviter = Label(invitation, "Inviter", 12, 32, 276, theme.BodySize, theme.TextColor);
            ActionButton(invitation, texts.Get("ui/party/accept"), 10, 64, 136,
                () => Send(Intent.Accept, shownInvitation?.InvitationId ?? 0), UiButtonTone.Primary);
            ActionButton(invitation, texts.Get("ui/party/decline"), 154, 64, 136,
                () => Send(Intent.Decline, shownInvitation?.InvitationId ?? 0));
            invitation.gameObject.SetActive(false);

            var below = new Vector2(position.x, position.y + 52f + Row * frames.Length);
            loot = Plate(canvas.transform, "PartyLoot", below, Width, 108f);
            lootTitle = Label(loot, "RareDrop", 12, 8, Width - 24, theme.LabelSize, theme.GoldTextColor);
            lootName = Label(loot, "Item", 12, 32, Width - 24, theme.BodySize, theme.TextColor);
            ActionButton(loot, texts.Get("ui/party/roll"), 10, 64, 136,
                () => Choose(Intent.Roll), UiButtonTone.Primary);
            ActionButton(loot, texts.Get("ui/party/pass"), 154, 64, 136, () => Choose(Intent.Pass));
            loot.gameObject.SetActive(false);

            roster = Plate(canvas.transform, "PartyRoster", position, Width, 42f);
            title = Label(roster, "Title", 12, 10, 136, theme.BodySize, theme.TitleColor);
            leader = Crown(roster, 150, 13);
            ActionButton(roster, texts.Get("ui/party/leave"), 206, 4, 90,
                () => Send(Intent.Leave, party.Member(shownOwner)?.SeatId ?? 0));
            for (var index = 0; index < frames.Length; index++)
            {
                frames[index] = new MemberFrame(this, 46f + Row * index);
            }

            roster.gameObject.SetActive(false);
        }

        private RectTransform Plate(Transform parent, string name, Vector2 position, float width, float height)
        {
            var root = UiFactory.Create(name, parent);
            UiFactory.Place(root, position, new Vector2(width, height));
            UiFactory.Surface(root.gameObject, theme.TooltipFrame, theme.WindowTint, theme.HudPlateColor);
            return root;
        }

        private TextMeshProUGUI Label(
            Transform parent, string name, float x, float y, float width, float size, Color color,
            string text = "", TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft)
        {
            var label = UiFactory.BodyText(theme, parent, name, size, color, alignment, text);
            label.richText = false;
            label.overflowMode = TextOverflowModes.Ellipsis;
            UiFactory.Place(label.rectTransform, new Vector2(x, y), new Vector2(width, 22f));
            return label;
        }

        private GameObject Crown(Transform parent, float x, float y)
        {
            var rect = UiFactory.Create("Leader", parent);
            UiFactory.Place(rect, new Vector2(x, y), new Vector2(18f, 14f));
            var crown = rect.gameObject.AddComponent<PartyCrown>();
            crown.color = theme.GoldTextColor;
            crown.raycastTarget = false;
            return rect.gameObject;
        }

        private Button ActionButton(Transform parent, string label, float x, float y, float width, Action action,
            UiButtonTone tone = UiButtonTone.Normal)
        {
            var button = UiFactory.Button(theme, parent, label, action, tone);
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            UiFactory.Place((RectTransform)button.transform, new Vector2(x, y), new Vector2(width, 34f));
            return button;
        }

        private void RefreshLoot()
        {
            if (shownRoll != party.PendingRoll)
            {
                shownRoll = party.PendingRoll;
                loot.gameObject.SetActive(shownRoll != null);
                if (shownRoll != null)
                {
                    lootName.text = ItemName(shownRoll);
                }
            }

            if (shownRoll != null && secondsLeft != party.RollSecondsLeft)
            {
                secondsLeft = party.RollSecondsLeft;
                lootTitle.text = texts.Format("ui/party/rare",
                    MessageArgument.Text("seconds", secondsLeft.ToString(CultureInfo.InvariantCulture)));
            }
        }

        private string ItemName(RealtimePartyLootRoll roll)
        {
            var name = inventory?.Catalog?.GetDisplayName(roll.DefinitionId) ?? roll.DefinitionId;
            return roll.Quantity > 1 ? name + " x" + roll.Quantity.ToString(CultureInfo.InvariantCulture) : name;
        }

        private void Choose(Intent kind)
        {
            if (shownRoll != null && shownRoll == party.PendingRoll)
            {
                Send(kind, shownRoll.RollId);
            }
        }

        private void OnRoll(RealtimePartyLootRoll roll)
        {
            if (roll.Status == RealtimePartyLootStatus.Won || roll.Status == RealtimePartyLootStatus.Lost)
            {
                var item = MessageArgument.Text("item", ItemName(roll));
                messages.Add(roll.Status == RealtimePartyLootStatus.Won
                    ? texts.Format("ui/party/won", item)
                    : texts.Format("ui/party/lost", item), Time.unscaledTime);
            }
        }

        private void OnNotice(RealtimePartyNotice notice)
        {
            string label;
            switch (notice.Kind)
            {
                case Notice.Invited: label = texts.Get("ui/party/invited"); break;
                case Notice.Declined: label = texts.Get("ui/party/declined"); break;
                case Notice.Expired: label = texts.Get("ui/party/expired"); break;
                case Notice.Unavailable: label = texts.Get("ui/party/unavailable"); break;
                case Notice.AlreadyGrouped: label = texts.Get("ui/party/already-grouped"); break;
                case Notice.Full: label = texts.Get("ui/party/full"); break;
                case Notice.LeaderOnly: label = texts.Get("ui/party/leader-only"); break;
                case Notice.Throttled: label = texts.Get("ui/party/throttled"); break;
                case Notice.Removed: label = texts.Get("ui/party/removed"); break;
                case Notice.Disbanded: label = texts.Get("ui/party/disbanded"); break;
                case Notice.Busy: label = texts.Get("ui/party/busy"); break;
                default: return;
            }

            messages.Add(label, Time.unscaledTime);
        }

        private sealed class MemberFrame
        {
            private readonly PartyHud hud;
            private readonly RectTransform root;
            private readonly TextMeshProUGUI name;
            private readonly TextMeshProUGUI level;
            private readonly TextMeshProUGUI status;
            private readonly GameObject leader;
            private readonly Image edge;
            private readonly HudMeter health;
            private readonly HudMeter mana;
            private readonly TextMeshProUGUI healthText;
            private readonly TextMeshProUGUI manaText;
            private readonly Button manage;
            private readonly RectTransform actions;
            private readonly Button promote;
            private RealtimePartyMember member;

            public MemberFrame(PartyHud hud, float y)
            {
                this.hud = hud;
                var theme = hud.theme;
                root = hud.Plate(hud.roster, "PartyMember", new Vector2(0, y), Width, Row - 4f);
                var select = root.gameObject.AddComponent<Button>();
                select.targetGraphic = root.GetComponent<Image>();
                select.navigation = new Navigation { mode = Navigation.Mode.None };
                select.onClick.AddListener(Select);
                edge = UiFactory.Create("Selected", root).gameObject.AddComponent<Image>();
                UiFactory.Place(edge.rectTransform, Vector2.zero, new Vector2(3, Row - 4f));
                edge.color = theme.TargetFriendlyColor;
                edge.raycastTarget = false;
                name = hud.Label(root, "Name", 12, 4, 148, theme.BodySize, theme.TextColor);
                level = hud.Label(root, "Level", 164, 4, 78, theme.SmallSize, theme.MutedTextColor,
                    alignment: TextAlignmentOptions.MidlineRight);
                leader = hud.Crown(root, 266, 9);
                status = hud.Label(root, "Status", 12, 33, 224, theme.LabelSize, theme.WarningColor);
                health = Meter("Health", 29, 17);
                mana = Meter("Mana", 48, 15);
                healthText = hud.Label(root, "HealthValue", 12, 26, 230, theme.SmallSize, Color.white,
                    alignment: TextAlignmentOptions.Center);
                manaText = hud.Label(root, "ManaValue", 12, 44, 230, theme.SmallSize, Color.white,
                    alignment: TextAlignmentOptions.Center);
                manage = hud.ActionButton(root, hud.texts.Get("ui/party/manage"), 250, 18, 44, Toggle);
                actions = hud.Plate(root, "MemberActions", new Vector2(Width + 4f, 0), 146, 80);
                promote = hud.ActionButton(actions, hud.texts.Get("ui/party/promote"), 4, 4, 138,
                    () => hud.Send(Intent.Promote, SeatId));
                hud.ActionButton(actions, hud.texts.Get("ui/party/remove"), 4, 42, 138,
                    () => hud.Send(Intent.Remove, SeatId), UiButtonTone.Danger);
                actions.gameObject.SetActive(false);
            }

            public ulong SeatId => member?.SeatId ?? 0;

            private HudMeter Meter(string label, float top, float height)
            {
                var track = UiFactory.Create(label, root);
                UiFactory.Place(track, new Vector2(12, top), new Vector2(230, height));
                return HudMeter.Create(track, hud.theme);
            }

            public void Hide()
            {
                member = null;
                root.gameObject.SetActive(false);
            }

            public void Show(RealtimePartyMember value, bool canManage)
            {
                member = value;
                root.gameObject.SetActive(true);
                manage.gameObject.SetActive(canManage);
                promote.interactable = value.Connected;
                leader.SetActive(value.SeatId == hud.shownState.LeaderSeatId);
                name.text = value.Name;
                level.text = ExperienceBarPresentation.LevelText(hud.texts, value.Level);
                var alive = value.Connected && !value.Dead;
                status.gameObject.SetActive(!alive);
                health.Track.gameObject.SetActive(alive);
                healthText.gameObject.SetActive(alive);
                mana.Track.gameObject.SetActive(alive);
                manaText.gameObject.SetActive(alive);
                if (!alive)
                {
                    status.text = value.Connected ? hud.texts.Get("ui/party/dead") : hud.texts.Get("ui/party/disconnected");
                    return;
                }

                var fraction = CombatHudPresentation.HealthFraction(value.Health, value.MaximumHealth);
                health.Set(fraction, CombatHudPresentation.HealthColor(fraction));
                mana.Set(CombatHudPresentation.HealthFraction(value.Mana, value.MaximumMana), CombatHudPresentation.ManaColor);
                healthText.text = CombatHudPresentation.HealthText(value.Health, value.MaximumHealth);
                manaText.text = CombatHudPresentation.ManaText(value.Mana, value.MaximumMana, hud.texts);
            }

            public void UpdateSelection()
            {
                if (member == null)
                {
                    return;
                }

                edge.enabled = member.EntityId != 0 && member.EntityId == hud.targeting.TargetEntityId;
                var expanded = hud.managing == SeatId;
                if (actions.gameObject.activeSelf != expanded)
                {
                    actions.gameObject.SetActive(expanded);
                }
            }

            private void Toggle()
            {
                hud.managing = hud.managing == SeatId ? 0 : SeatId;
            }

            private void Select()
            {
                hud.managing = 0;
                if (member == null || !hud.targeting.SelectPartyMember(member.EntityId))
                {
                    hud.messages.Add(hud.texts.Get("ui/party/select"), Time.unscaledTime);
                }
            }
        }
    }
}
