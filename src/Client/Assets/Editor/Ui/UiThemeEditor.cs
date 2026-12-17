using Mmorpg.Client.Ui;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Editor.Ui
{
    [CustomEditor(typeof(UiTheme))]
    public sealed class UiThemeEditor : UnityEditor.Editor
    {
        private static readonly string[] SlotFields =
        {
            nameof(UiTheme.BackgroundTint), nameof(UiTheme.StoneTexture),
            nameof(UiTheme.HoverLight), nameof(UiTheme.RarityCommon)
        };

        // These are preview swatches only. They never assign a rarity to an item.
        private static readonly string[] Swatches = { "Common", "Uncommon", "Rare", "Epic", "Legendary", "Mythic" };
        private static readonly Color32[] Tints =
        {
            default, new Color32(111, 222, 132, 255), new Color32(54, 183, 255, 255),
            new Color32(196, 133, 255, 255), new Color32(255, 186, 79, 255), new Color32(255, 97, 72, 255)
        };

        private Sprite preview;
        private int swatch;

        private void OnEnable()
        {
            preview = AssetDatabase.LoadAssetAtPath<Sprite>(ItemIconImportRules.IconPathPrefix + "weapon.oak_staff.png");
            Undo.undoRedoPerformed += RefreshSlots;
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= RefreshSlots;
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            foreach (var field in SlotFields)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty(field));
            }

            if (serializedObject.ApplyModifiedProperties())
            {
                RefreshSlots();
            }

            preview = (Sprite)EditorGUILayout.ObjectField("Preview only", preview, typeof(Sprite), false);
            swatch = EditorGUILayout.Popup("Preview tint", swatch, Swatches);
            var theme = (UiTheme)target;
            var tint = swatch == 0 ? theme.RarityCommon : (Color)Tints[swatch];
            var size = Mathf.Clamp(theme.SlotSize, 24f, 96f);
            var row = EditorGUILayout.GetControlRect(false, size + 30f);
            var normal = new Rect(row.center.x - size - 8f, row.y + 4f, size, size);
            DrawSlot(theme, normal, tint, false);
            DrawSlot(theme, new Rect(row.center.x + 8f, normal.y, size, size), tint, true);

            DrawPropertiesExcluding(serializedObject, SlotFields);
            serializedObject.ApplyModifiedProperties();
        }

        private void DrawSlot(UiTheme theme, Rect rect, Color tint, bool hovered)
        {
            GUI.Label(new Rect(rect.x, rect.yMax, rect.width, 20f), hovered ? "Hover" : "Normal", EditorStyles.centeredGreyMiniLabel);
            var inside = Inset(rect, ItemSlotView.RimWidth);
            Draw(rect, theme.SlotBackground, theme.SlotTint);
            Draw(inside, theme.SlotWash, theme.SlotWashColor(tint));
            Draw(inside, theme.SlotSlate, theme.SlotSlateColor);
            Draw(Inset(rect, theme.IconInset), preview, Color.white);
            if (hovered)
            {
                Draw(inside, theme.SlotGlow, theme.SlotHoverColor);
            }
        }

        private static Rect Inset(Rect rect, float inset)
        {
            return new Rect(rect.x + inset, rect.y + inset, rect.width - 2 * inset, rect.height - 2 * inset);
        }

        private static void Draw(Rect rect, Sprite sprite, Color color)
        {
            if (sprite != null)
            {
                var old = GUI.color;
                GUI.color = color;
                GUI.DrawTexture(rect, sprite.texture, ScaleMode.ScaleToFit);
                GUI.color = old;
            }
        }

        private static void RefreshSlots()
        {
            if (Application.isPlaying)
            {
                foreach (var slot in Object.FindObjectsByType<ItemSlotView>(FindObjectsInactive.Include))
                {
                    slot.RefreshSurface();
                }
            }
        }
    }
}
