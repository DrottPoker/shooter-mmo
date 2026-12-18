using System.Linq;
using System.Reflection;
using Mmorpg.Client.Core;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Editor.Ui;
using Mmorpg.Client.Items;
using Mmorpg.Client.Ui;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The bundled UI theme is complete: every sprite and font is set, every equipment slot
    // the windows show and every tag of a specialized Bag slot has its silhouette, and the
    // fonts carry the characters the UI draws, so no text reaches the dynamic fallback.
    public sealed class UiThemeTests
    {
        private UiTheme theme;

        [SetUp]
        public void SetUp()
        {
            theme = AssetDatabase.LoadAssetAtPath<UiTheme>(UiThemeBuilder.ThemePath);
            Assert.That(theme, Is.Not.Null, UiThemeBuilder.ThemePath);
        }

        [Test]
        public void BothControlStylesReadTheThemeAndKeepInputPlain()
        {
            var copy = Object.Instantiate(theme);
            var root = new GameObject("Controls", typeof(RectTransform), typeof(Canvas));
            try
            {
                copy.Panels.ButtonSize = 19f;
                copy.Panels.ButtonActiveColor = Color.cyan;
                copy.ButtonPressedTint = Color.green;
                var panel = copy.Panels.PanelButton(root.transform, "Flat", null, true, UiButtonTone.Primary);
                var framed = UiFactory.Button(copy, root.transform, "Framed", null, UiButtonTone.Danger);
                Assert.That(framed.GetComponentInChildren<TMP_Text>().color, Is.EqualTo(copy.TextColor));
                Assert.That(panel.targetGraphic.color, Is.EqualTo(Color.cyan));
                Assert.That(panel.GetComponentInChildren<TMP_Text>().fontSize, Is.EqualTo(19f));
                Assert.That(framed.colors.pressedColor, Is.EqualTo(Color.green));

                var entry = copy.Panels.TextField(root.transform, "abc", "Login", TMP_InputField.ContentType.Standard, 12, 36f);
                var search = UiFactory.Field(copy, root.transform, "Search", "", "Find", null, TMP_InputField.ContentType.Standard);
                foreach (var field in new[] { entry, search })
                {
                    Assert.That(field.richText || field.textComponent.richText, Is.False);
                    Assert.That(field.textViewport.GetComponent<UnityEngine.UI.RectMask2D>(), Is.Not.Null);
                    Assert.That(field.lineType, Is.EqualTo(TMP_InputField.LineType.SingleLine));
                }

                Assert.That(entry.characterLimit, Is.EqualTo(12));
                Assert.That(entry.restoreOriginalTextOnEscape, Is.True);
                Assert.That(search.restoreOriginalTextOnEscape, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(copy);
            }
        }

        [Test]
        public void NewWindowsShareTheThemeAndKeepDecorationsOutOfInputAndLayout()
        {
            var root = new GameObject("Windows", typeof(RectTransform), typeof(Canvas));
            try
            {
                var window = UiWindow.Create(theme, root.transform, "Example", "Field notes", 360f);
                var frame = window.GetComponent<UnityEngine.UI.Image>();
                Assert.That(frame.sprite, Is.SameAs(theme.WindowFrame));
                Assert.That(frame.type, Is.EqualTo(UnityEngine.UI.Image.Type.Sliced));
                Assert.That(frame.raycastTarget, Is.True);
                Assert.That(window.Title.font, Is.SameAs(theme.TitleFont));
                Assert.That(window.Title.text, Is.EqualTo("Field notes"));
                var shadow = window.transform.Find("Shadow");
                Assert.That(shadow.GetComponent<UnityEngine.UI.LayoutElement>().ignoreLayout, Is.True);
                Assert.That(shadow.GetComponent<UnityEngine.UI.Image>().raycastTarget, Is.False);
                Assert.That(window.transform.Find("Separator/Mark").GetComponent<UnityEngine.UI.Image>().raycastTarget, Is.False);
                var close = window.transform.Find("Header/Close").GetComponent<UnityEngine.UI.Button>();
                window.CloseRequested += () => window.SetOpen(false);
                UiFactory.Button(theme, window.Body, "Inspect", null);
                window.FitBody();
                var center = window.Title.rectTransform.TransformPoint(window.Title.rectTransform.rect.center);
                Assert.That(window.Rect.InverseTransformPoint(center).x, Is.EqualTo(window.Rect.rect.center.x).Within(1f));
                close.onClick.Invoke();
                Assert.That(window.IsOpen, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void EverySpriteAndFontOfTheThemeIsSet()
        {
            var missing = typeof(UiTheme)
                .GetFields(BindingFlags.Instance | BindingFlags.Public)
                .Where(field => field.FieldType == typeof(Sprite) && field.GetValue(theme) == null)
                .Select(field => field.Name)
                .ToArray();

            Assert.That(missing, Is.Empty);
            Assert.That(theme.TitleFont, Is.Not.Null);
            Assert.That(theme.BodyFont, Is.Not.Null);
            Assert.That(theme.FallbackSilhouette, Is.Not.Null);
        }

        [Test]
        public void EachBundledAbilityHasItsOwnFullSizeSprite()
        {
            var abilities = AbilityBarTests.Load(FixtureTexts.CombatHud()).Definitions;
            Assert.That(theme.AbilityIcons.Select(entry => entry.Id), Is.EqualTo(abilities.Select(ability => ability.Id)));
            foreach (var ability in abilities)
            {
                var path = IconImportRules.AbilityPathPrefix + ability.Id + ".png";
                var sprite = theme.AbilityIcon(ability.Id);
                Assert.That(sprite, Is.Not.Null, path);
                Assert.That(AssetDatabase.GetAssetPath(sprite), Is.EqualTo(path));
                Assert.That(sprite.rect.size, Is.EqualTo(Vector2.one * IconImportRules.MaximumIconSize));
                Assert.That(sprite.texture.mipmapCount, Is.GreaterThan(1));
                Assert.That(sprite.texture.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));
            }

            Assert.That(theme.AbilityIcon("ability.unknown"), Is.Null);
        }

        // A frame sprite keeps its corners when it stretches, so it is nine-sliced.
        [Test]
        public void FrameSpritesAreNineSliced()
        {
            foreach (var sprite in new[]
            {
                theme.WindowFrame,
                theme.DialogFrame,
                theme.TooltipFrame,
                theme.SlotBackground,
                theme.WindowShadow,
                theme.TileFrame,
                theme.ItemFrame,
                theme.SlotHighlight,
                theme.SlotGlow,
                theme.ButtonFrame,
                theme.FieldFrame,
                theme.MeterTrack,
                theme.MeterFill
            })
            {
                Assert.That(sprite.border, Is.Not.EqualTo(Vector4.zero), sprite.name);
                Assert.That(sprite.border.x + sprite.border.z, Is.LessThan(sprite.rect.width), sprite.name);
                Assert.That(sprite.border.y + sprite.border.w, Is.LessThan(sprite.rect.height), sprite.name);
            }
        }

        [TestCase(54, 14, 14, 14, 40)]
        [TestCase(96, 16, 16, 16, 80)]
        [TestCase(24, 16, 16, 12, 12)]
        [TestCase(24, 10, 20, 8, 8)]
        public void ThemePreviewPreservesBordersUntilTheyMeet(int size, int first, int last, int left, int right)
        {
            const float start = 7f;
            Assert.That(UiThemeEditor.SliceAxis(start, size, first, last),
                Is.EqualTo(new Vector4(start, start + left, start + right, start + size)));
        }

        [Test]
        public void EveryShownEquipmentSlotAndBagTagHasASilhouette()
        {
            var config = ClientConfig.Load(out var configHandle);
            ClientItemCatalog catalog;
            try
            {
                Assert.That(ClientItemCatalog.TryLoad(config.ItemGameplayCatalog.text, FixtureTexts.Bundled(config), out catalog, out var error), Is.True, error);
            }
            finally
            {
                ItemPresentationCatalogLoader.ResetCache();
                ClientAssets.Release(configHandle);
            }

            var shown = EquipmentPaperDollLayout.Arrange(catalog.Gameplay.EquipmentSlots.Select(slot => slot.Id)).All;
            foreach (var slotId in shown)
            {
                Assert.That(
                    theme.EquipmentSilhouettes.Any(entry => entry.Id == slotId && entry.Sprite != null),
                    Is.True,
                    slotId);
            }

            var tags = catalog.Definitions
                .Where(definition => definition.Bag != null)
                .SelectMany(definition => definition.Bag.Slots)
                .SelectMany(slot => slot.AcceptedTags ?? new string[0])
                .Distinct();
            foreach (var tag in tags)
            {
                Assert.That(theme.TagSilhouettes.Any(entry => entry.Id == tag && entry.Sprite != null), Is.True, tag);
            }
        }

        // Static atlases never change at run time, so every UI font holds the printable
        // characters and the punctuation, the ellipsis among them.
        [Test]
        public void TheUiFontsAreStaticAndHoldTheUiCharacters()
        {
            foreach (var path in new[]
            {
                UiThemeBuilder.TitleFontPath,
                UiThemeBuilder.BodyFontPath,
                UiThemeBuilder.BodyBoldFontPath,
                UiThemeBuilder.FallbackFontPath
            })
            {
                var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
                Assert.That(font, Is.Not.Null, path);
                Assert.That(font.atlasPopulationMode, Is.EqualTo(AtlasPopulationMode.Static), path);
                foreach (var character in "Aa0 \u00E5\u00E4\u00F6\u00B7\u2026\u2013\u2014\u2018\u2019\u201C\u201D\u2022")
                {
                    Assert.That(font.HasCharacter(character), Is.True, path + " lacks U+" + ((int)character).ToString("X4"));
                }
            }

            var body = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(UiThemeBuilder.BodyFontPath);
            Assert.That(body.fontWeightTable[7].regularTypeface, Is.Not.Null, "Bold text uses the bold face.");
            Assert.That(theme.BodyFont, Is.SameAs(body));
        }
    }
}
