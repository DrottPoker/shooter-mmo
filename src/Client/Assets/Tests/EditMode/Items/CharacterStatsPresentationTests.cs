using System.Linq;
using Mmorpg.Client.Items;
using Mmorpg.Client.Ui;
using Mmorpg.GameProtocol;
using NUnit.Framework;

namespace Mmorpg.Client.Tests.EditMode
{
    // The Equipment window's stats block words the worker's stat sheet: the Gear Power as a
    // whole number, every stat in the order of the stat catalog with a chance in
    // percent, Armor and Magic Defense with the share they take off an example hit, and nothing for
    // a stat the catalog does not know.
    public sealed class CharacterStatsPresentationTests
    {
        private ClientItemCatalog catalog;

        [SetUp]
        public void SetUp()
        {
            catalog = FixtureItemCatalog.Load();
        }

        // The sheet's own order does not matter; the stat catalog's does, and an unknown stat has
        // no line.
        [Test]
        public void TheLinesFollowTheStatCatalogAndSkipAnUnknownStat()
        {
            var sheet = new RealtimeOwnerCharacterStats(
                catalog.Stats.Select(stat => new RealtimeCharacterStat(stat.Id, 1))
                    .Reverse()
                    .Append(new RealtimeCharacterStat("unknown_stat", 5))
                    .ToArray(),
                0);

            var lines = CharacterStatsPresentation.Lines(catalog, sheet);

            Assert.That(lines.Select(line => line.StatId), Is.EqualTo(catalog.Stats.Select(stat => stat.Id)));
            Assert.That(lines.Select(line => line.Name), Has.Member("Armor").And.Member("Dodge Chance"));
        }

        [Test]
        public void AValueIsANumberAndAChanceHasAPercentSign()
        {
            var lines = CharacterStatsPresentation.Lines(
                catalog,
                Sheet(("health", 110), ("armor", -6), ("block_chance", 10)));

            Assert.That(
                lines.Select(line => (line.Name, line.Value)),
                Is.EqualTo(new[] { ("Health", "110"), ("Armor", "-6"), ("Block Chance", "10 %") }));
        }

        // Seven Armor takes 15 % off a hit of 10 at the fixture's Armor hit factor of 4, the share
        // the server's damage takes off; Magic Defense without points takes nothing and shows no
        // example.
        [Test]
        public void ArmorAndMagicDefenseShowTheShareOfAnExampleHit()
        {
            var lines = CharacterStatsPresentation.Lines(
                catalog,
                Sheet(("health", 110), ("armor", 7), ("magic_defense", 0)));

            Assert.That(
                lines.Select(line => line.Example),
                Is.EqualTo(new[] { string.Empty, "15 % off a hit of 10", string.Empty }));
            Assert.That(CharacterStatsPresentation.ExampleText(catalog.Texts, -3, 4), Is.Empty);
            Assert.That(CharacterStatsPresentation.ExampleHit, Is.EqualTo(10));
            Assert.That(CharacterStatsPresentation.ExampleText(catalog.Texts, 7, 0), Is.Empty);
        }

        [Test]
        public void TheGearPowerShowsAsAWholeNumber()
        {
            var texts = FixtureTexts.Ui();

            // Half rounds away from zero.
            Assert.That(CharacterStatsPresentation.GearPowerText(texts, 440), Is.EqualTo("Gear Power 44"));
            Assert.That(CharacterStatsPresentation.GearPowerText(texts, 1433), Is.EqualTo("Gear Power 143"));
            Assert.That(CharacterStatsPresentation.GearPowerText(texts, 1435), Is.EqualTo("Gear Power 144"));
            Assert.That(CharacterStatsPresentation.GearPowerText(texts, -55), Is.EqualTo("Gear Power -6"));
            Assert.That(CharacterStatsPresentation.GearPowerText(texts, 4), Is.EqualTo("Gear Power 0"));
            Assert.That(CharacterStatsPresentation.GearPowerText(texts, 0), Is.EqualTo("Gear Power 0"));
        }

        // Before the first sheet, or without a catalog, the block has no line.
        [Test]
        public void NoSheetOrNoCatalogGivesNoLines()
        {
            Assert.That(CharacterStatsPresentation.Lines(catalog, null), Is.Empty);
            Assert.That(CharacterStatsPresentation.Lines(null, Sheet(("health", 100))), Is.Empty);
        }

        private static RealtimeOwnerCharacterStats Sheet(params (string StatId, int Value)[] stats)
        {
            return new RealtimeOwnerCharacterStats(
                stats.Select(stat => new RealtimeCharacterStat(stat.StatId, stat.Value)).ToArray(),
                0);
        }
    }
}
