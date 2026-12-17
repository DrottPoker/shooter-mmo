using Mmorpg.Client.Ui;
using UnityEditor;
using UnityEngine;
using UnityEngine.Sprites;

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
            if (sprite == null || Event.current.type != EventType.Repaint || rect.width <= 0f || rect.height <= 0f)
            {
                return;
            }

            var old = GUI.color;
            GUI.color = color;
            try
            {
                if (sprite.border == Vector4.zero)
                {
                    GUI.DrawTexture(rect, sprite.texture, ScaleMode.ScaleToFit);
                    return;
                }

                DrawSliced(rect, sprite);
            }
            finally
            {
                GUI.color = old;
            }
        }

        // Match UiFactory.SetSprite on the inventory canvas (100 reference pixels per unit).
        private static void DrawSliced(Rect rect, Sprite sprite)
        {
            var border = sprite.border * (100f / sprite.pixelsPerUnit);
            var x = SliceAxis(rect.x, rect.width, border.x, border.z);
            var y = SliceAxis(rect.y, rect.height, border.w, border.y);
            var outer = DataUtility.GetOuterUV(sprite);
            var inner = DataUtility.GetInnerUV(sprite);
            var u = new Vector4(outer.x, inner.x, inner.z, outer.z);
            // IMGUI rows start at the top. Texture coordinates start at the bottom.
            var v = new Vector4(outer.w, inner.w, inner.y, outer.y);
            for (var row = 0; row < 3; row++)
            {
                for (var col = 0; col < 3; col++)
                {
                    var target = Rect.MinMaxRect(x[col], y[row], x[col + 1], y[row + 1]);
                    if (target.width > 0f && target.height > 0f)
                    {
                        var uv = Rect.MinMaxRect(u[col], v[row + 1], u[col + 1], v[row]);
                        GUI.DrawTextureWithTexCoords(target, sprite.texture, uv);
                    }
                }
            }
        }

        internal static Vector4 SliceAxis(float start, float length, float first, float last)
        {
            var end = start + length;
            if (first + last > length)
            {
                var middle = start + length * first / (first + last);
                return new Vector4(start, middle, middle, end);
            }

            return new Vector4(start, start + first, end - last, end);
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
