using System.IO;
using System.Linq;
using Mmorpg.Client.Core;
using Mmorpg.Client.Items;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Items.Presentation;
using Mmorpg.WorldData.Text;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The test-owned item catalog in tests/Fixtures/ItemCatalog, shared with the .NET tests.
    // Rule tests use it so content and balance changes never break them.
    internal static class FixtureItemCatalog
    {
        public static string RuntimePath
        {
            get
            {
                return Path.GetFullPath(Path.Combine(
                    Application.dataPath,
                    "..",
                    "..",
                    "..",
                    "tests",
                    "Fixtures",
                    "ItemCatalog",
                    "generated",
                    "Items",
                    "core.item-catalog.json"));
            }
        }

        // The names of the fixture items, which the item compiler writes next to the catalog.
        public static string TextTablePath
        {
            get
            {
                return Path.GetFullPath(Path.Combine(
                    Path.GetDirectoryName(RuntimePath),
                    "..",
                    "Text",
                    "en",
                    "items.text-table.json"));
            }
        }

        public static TextCatalog Texts()
        {
            Assert.That(
                ClientTexts.TryParse(File.ReadAllText(TextTablePath), out var table, out var error),
                Is.True,
                error);
            return TextCatalog.Create(new[] { table, FixtureTexts.UiTable() });
        }

        public static ClientItemCatalog Load()
        {
            return Create(Gameplay());
        }

        // The fixture's gameplay catalog, which a test may extend before Create.
        public static ItemCatalogRuntimeDocument Gameplay()
        {
            Assert.That(
                ClientItemCatalog.TryParseGameplay(
                    File.ReadAllText(RuntimePath),
                    out var gameplay,
                    out var error),
                Is.True,
                error);
            return gameplay;
        }

        public static ClientItemCatalog Create(ItemCatalogRuntimeDocument gameplay)
        {
            var presentation = ItemPresentationCatalogCompiler.Compile(
                gameplay.Definitions.Select(definition => new ItemPresentationEntry
                {
                    definitionId = definition.Id,
                    iconAddress = string.Empty,
                    prefabPresentationKey = string.Empty
                }));
            Assert.That(
                ItemPresentationCatalogIndex.TryCreate(presentation, out var index, out var error),
                Is.True,
                error);
            Assert.That(
                ClientItemCatalog.TryCreate(gameplay, index, Texts(), out var catalog, out error),
                Is.True,
                error);
            return catalog;
        }
    }
}
