using System;
using System.Collections.Generic;
using Mmorpg.Client.Core;
using TMPro;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace Mmorpg.Client.Ui
{
    // The look of the game's windows: fonts, text sizes, colors, measures, and sprites. Every
    // window and widget of the UI kit draws from one theme, so another design replaces sprites
    // and values here without code. Layout, what goes where, stays in the windows' code.
    [CreateAssetMenu(fileName = "UiTheme", menuName = "Mmorpg/UI Theme")]
    public sealed class UiTheme : ScriptableObject
    {
        [Header("Fonts")]
        [Tooltip("Window titles and section headings.")]
        public TMP_FontAsset TitleFont;
        [Tooltip("Labels, numbers, buttons, and tooltips.")]
        public TMP_FontAsset BodyFont;

        [Header("Text Sizes")]
        public float TitleSize = 22f;
        public float SectionSize = 15f;
        public float BodySize = 16f;
        public float LabelSize = 15f;
        public float SmallSize = 13f;
        public float QuantitySize = 15f;
        [Tooltip("Extra spacing between title letters, in em hundredths.")]
        public float TitleCharacterSpacing = 1f;

        [Header("Text Colors")]
        public Color TitleColor = new Color32(247, 241, 227, 255);
        public Color TextColor = new Color32(235, 236, 234, 255);
        public Color MutedTextColor = new Color32(172, 181, 190, 255);
        public Color AccentColor = new Color32(245, 184, 116, 255);
        public Color WarningColor = new Color(0.98f, 0.76f, 0.30f, 1f);
        public Color DangerColor = new Color(0.95f, 0.38f, 0.32f, 1f);
        public Color QuantityColor = new Color(0.98f, 0.96f, 0.90f, 1f);
        public Color GoldTextColor = new Color(0.96f, 0.80f, 0.40f, 1f);

        [Header("Account Entry")]
        public Sprite EntryBackdrop;
        public Sprite EntryCrest;
        public Color EntryBackdropTint = new Color32(218, 223, 232, 255);

        [Header("Panels")]
        public UiPanelStyle Panels = new UiPanelStyle();

        [Header("Control States")]
        public Color PrimaryButtonTint = new Color(1f, 0.95f, 0.82f, 1f);
        public Color DangerButtonTint = new Color(1f, 0.78f, 0.74f, 1f);
        public Color ButtonHoverTint = new Color(1.15f, 1.12f, 1.05f, 1f);
        public Color ButtonPressedTint = new Color(0.85f, 0.85f, 0.85f, 1f);
        public Color ButtonDisabledTint = new Color(0.55f, 0.55f, 0.55f, 0.8f);
        public Color IconHoverTint = new Color(1.25f, 1.2f, 1.1f, 1f);
        public Color IconPressedTint = new Color(0.8f, 0.8f, 0.8f, 1f);
        public Color SelectedTabTint = new Color(1f, 0.92f, 0.72f, 1f);
        public Color InactiveTabTint = new Color(0.75f, 0.78f, 0.78f, 1f);

        [Header("Element Colors")]
        [Tooltip("Tint of the window, slot, and button sprites, white for their own colors.")]
        public Color WindowTint = Color.white;
        public Color SlotTint = Color.white;
        public Color SeparatorColor = new Color32(170, 174, 178, 152);
        public Color SilhouetteColor = new Color32(206, 210, 211, 135);
        public Color DropValidColor = new Color(0.40f, 0.85f, 0.45f, 1f);
        public Color DropInvalidColor = new Color(0.95f, 0.35f, 0.30f, 1f);
        public Color RollbackColor = new Color(0.95f, 0.30f, 0.25f, 1f);
        [Tooltip("Glow of the equipment slots that take a dragged item.")]
        public Color DropTargetGlowColor = new Color(0.98f, 0.80f, 0.40f, 0.95f);
        [Tooltip("Seconds of one breath of the drop target glow.")]
        public float DropTargetPulseSeconds = 1.2f;
        [Range(0f, 1f)]
        [Tooltip("The faintest the drop target glow gets during a breath, as part of its color's alpha.")]
        public float DropTargetGlowFloor = 0.45f;
        public Color BlockedColor = new Color(0.80f, 0.32f, 0.28f, 0.85f);
        public Color MeterNormalColor = new Color32(139, 173, 183, 255);
        public Color MeterSlowedColor = new Color(0.98f, 0.76f, 0.30f, 1f);
        public Color MeterHardCapColor = new Color(0.95f, 0.38f, 0.32f, 1f);
        [Tooltip("The fill of the experience bar and the text of gained experience.")]
        public Color ExperienceColor = new Color32(181, 128, 255, 255);
        [Tooltip("Backing for compact popups, party and speech.")]
        public Color HudPlateColor = new Color(0.04f, 0.05f, 0.07f, 0.78f);
        [Range(0f, 1f)]
        [Tooltip("How visible a slot stays that the search does not match.")]
        public float SearchDimAlpha = 0.25f;

        [Header("HUD")]
        public float HudNameSize = 20f;
        public float HudLevelSize = 24f;
        public float LevelBadgeSize = 54f;
        public float QuestTitleSize = 20f;
        public float QuestTrackerWidth = 300f;
        public Color HudSlotTint = new Color(1f, 1f, 1f, 0.72f);
        public Color ChatActiveColor = new Color(0.04f, 0.05f, 0.07f, 0.68f);

        [Header("World Marker Colors")]
        [Tooltip("The ring under a selected target that the character may attack.")]
        public Color TargetHostileColor = new Color(0.86f, 0.16f, 0.12f, 0.85f);
        [Tooltip("The ring under a selected target that the character cannot attack.")]
        public Color TargetFriendlyColor = new Color(0.30f, 0.85f, 0.38f, 0.85f);

        [Header("Inventory Slots")]
        [Range(0, 60), Tooltip("Strength of the background gradient in percent.")]
        public int BackgroundTint = 15;
        [Range(0, 50), Tooltip("Strength of the stone relief near the edges in percent.")]
        public int StoneTexture = 10;
        [Range(0, 50), Tooltip("Strength of the soft light inside a hovered slot in percent.")]
        public int HoverLight = 20;
        [Tooltip("All items use the common background until the catalog defines rarity.")]
        public Color RarityCommon = new Color32(150, 166, 176, 255);

        public Color SlotWashColor(Color tint)
        {
            return new Color(tint.r, tint.g, tint.b, BackgroundTint * 0.01f);
        }

        public Color SlotSlateColor => new Color(1f, 1f, 1f, StoneTexture * 0.01f);
        public Color SlotHoverColor => new Color(0.99f, 0.97f, 0.89f, HoverLight * 0.01f);

        [Header("Measures")]
        public float SlotSize = 54f;
        public float SlotSpacing = 6f;
        [Tooltip("Gap between inventory cells, independent of the equipment and HUD slots.")]
        public float GridSpacing = 1f;
        [Tooltip("Inset of an item icon inside its slot.")]
        public float IconInset = 6f;
        public float WindowPadding = 16f;
        public float HeaderHeight = 44f;
        public float SectionSpacing = 8f;
        [Tooltip("Distance of the windows from the screen edges.")]
        public float ScreenMargin = 24f;
        [Tooltip("Distance of every window's top edge from the top of the screen, below the HUD.")]
        public float WindowTop = 176f;
        public float WindowGap = 12f;
        public float ControlGap = 8f;
        public float ButtonInset = 4f;
        public Vector2 FieldPadding = new Vector2(10f, 2f);
        public float ButtonHeight = 34f;
        public float FieldHeight = 34f;
        public float MeterHeight = 12f;
        [Tooltip("Width of the Equipment window's middle, where the character stands between the slot columns.")]
        public float EquipmentCenterWidth = 180f;
        [Tooltip("The experience bar at the bottom of the screen, between its level and its numbers.")]
        public float ExperienceBarWidth = 420f;
        public float ExperienceBarHeight = 9f;
        [Tooltip("The size of the level beside the experience bar, in the title font.")]
        public float ExperienceLevelSize = 18f;

        [Header("Window Sprites")]
        [Tooltip("Nine-sliced window background with its frame.")]
        public Sprite WindowFrame;
        public Sprite WindowShadow;
        [Tooltip("Thin line under a window header or beside a section heading.")]
        public Sprite Separator;
        public Sprite DividerMark;
        public Sprite LevelBadge;
        public bool ShowWindowIcons;
        public Sprite CloseIcon;
        public Sprite EquipmentIcon;
        public Sprite InventoryIcon;
        public Sprite StorageIcon;
        public Sprite TooltipFrame;
        public Sprite DialogFrame;

        [Header("Control Sprites")]
        public Sprite ButtonFrame;
        public Sprite FieldFrame;
        public Sprite SearchIcon;
        public Sprite MeterTrack;
        public Sprite MeterFill;
        public Sprite MeterMarker;
        public Sprite CoinIcon;
        public Sprite BagIcon;
        public Sprite Pedestal;

        [Header("Slot Sprites")]
        public Sprite SlotBackground;
        public Sprite TileFrame;
        public Sprite SlotWash;
        public Sprite SlotSlate;
        [Tooltip("Temporary correction mark when an inventory operation rolls back.")]
        public Sprite ItemFrame;
        [Tooltip("Nine-sliced drop feedback, tinted.")]
        public Sprite SlotHighlight;
        [Tooltip("Nine-sliced soft glow inside a slot that takes a dragged item, tinted.")]
        public Sprite SlotGlow;
        public Sprite LockIcon;
        public Sprite HoodToggleIcon;

        [Header("Ability Icons")]
        [Tooltip("Illustrations keyed by the full ability id. Missing art falls back to initials.")]
        public List<SpriteEntry> AbilityIcons = new List<SpriteEntry>();

        [Header("Slot Silhouettes")]
        [Tooltip("The faint picture of an empty equipment slot, by equipment slot id.")]
        public List<SpriteEntry> EquipmentSilhouettes = new List<SpriteEntry>();
        [Tooltip("The faint picture of an empty specialized Bag slot, by accepted tag id.")]
        public List<SpriteEntry> TagSilhouettes = new List<SpriteEntry>();
        [Tooltip("The picture of an empty slot without its own silhouette.")]
        public Sprite FallbackSilhouette;

        private void OnEnable()
        {
            Panels.Theme = this;
        }

        // The theme the client's windows draw with. The handle keeps it, its sprites, and its
        // fonts loaded; the owner releases it with ClientAssets.Release. Without the bundled
        // theme the windows draw with defaults and plain shapes.
        public static UiTheme Load(out AsyncOperationHandle<UiTheme> handle)
        {
            if (ClientAssets.TryLoadNow(ClientAddresses.UiTheme, out handle, out var error))
            {
                return handle.Result;
            }

            Debug.LogWarning("The UI theme is unavailable: " + error + " Using the default look.");
            var fallback = CreateInstance<UiTheme>();
            fallback.TitleFont = TMP_Settings.defaultFontAsset;
            fallback.BodyFont = TMP_Settings.defaultFontAsset;
            return fallback;
        }

        public Sprite AbilityIcon(string abilityId)
        {
            return Find(AbilityIcons, abilityId);
        }

        // The silhouette of an empty equipment slot, or the fallback.
        public Sprite EquipmentSilhouette(string equipmentSlotId)
        {
            return Find(EquipmentSilhouettes, equipmentSlotId) ?? FallbackSilhouette;
        }

        // The silhouette of the first accepted tag that has one, or null for a general slot.
        public Sprite TagSilhouette(IReadOnlyList<string> acceptedTags)
        {
            if (acceptedTags == null || acceptedTags.Count == 0)
            {
                return null;
            }

            foreach (var tag in acceptedTags)
            {
                var sprite = Find(TagSilhouettes, tag);
                if (sprite != null)
                {
                    return sprite;
                }
            }

            return FallbackSilhouette;
        }

        private static Sprite Find(List<SpriteEntry> entries, string id)
        {
            if (entries == null || string.IsNullOrEmpty(id))
            {
                return null;
            }

            foreach (var entry in entries)
            {
                if (entry != null && string.Equals(entry.Id, id, StringComparison.Ordinal))
                {
                    return entry.Sprite;
                }
            }

            return null;
        }

        [Serializable]
        public sealed class SpriteEntry
        {
            public string Id = string.Empty;
            public Sprite Sprite;
        }
    }
}
