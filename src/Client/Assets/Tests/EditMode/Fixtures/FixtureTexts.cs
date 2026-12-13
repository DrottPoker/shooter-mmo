using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mmorpg.Client.Core;
using Mmorpg.Client.WorldActors;
using Mmorpg.WorldData.Text;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // Text catalogs for tests: the bundled one that the client configuration lists, and ones
    // built from a test catalog's own texts, as the content compilers build the real tables.
    internal static class FixtureTexts
    {
        public static TextCatalog Bundled(ClientConfig config)
        {
            Assert.That(ClientTexts.TryLoad(BundledTables(config), out var texts, out var error), Is.True, error);
            return texts;
        }

        // The JSON of the text tables that the client configuration bundles.
        public static string[] BundledTables(ClientConfig config)
        {
            return config.TextTables.Select(asset => asset.text).ToArray();
        }

        // A quest text table with the development actors, which name the Mob of a quest drop,
        // the client's own texts, and any more tables a test adds.
        public static TextCatalog WithDevelopmentActors(TextTableDocument table, params TextTableDocument[] moreTables)
        {
            return TextCatalog.Create(
                new[] { table, DevelopmentActorTexts().BuildTable(), UiTable() }.Concat(moreTables));
        }

        // The client's own texts as they are checked in, so a test reads the sentences that
        // a player reads.
        public static TextTableDocument UiTable()
        {
            return CommittedTable(TextTableIds.Ui);
        }

        // A source-locale text table as it is checked in.
        public static TextTableDocument CommittedTable(string tableId)
        {
            var path = Path.GetFullPath(Path.Combine(
                Application.dataPath,
                "..",
                "..",
                "Shared",
                "WorldData",
                "Generated",
                "Text",
                TextTableFormat.SourceLocale,
                tableId + TextTableFormat.FileSuffix));
            Assert.That(ClientTexts.TryParse(File.ReadAllText(path), out var table, out var error), Is.True, error);
            return table;
        }

        // The texts of the combat HUD as they are checked in: the client's own, the messages of
        // the worker's codes, the abilities' names and descriptions, and the stat names.
        public static TextCatalog CombatHud()
        {
            return TextCatalog.Create(new[]
            {
                UiTable(),
                CommittedTable(TextTableIds.Messages),
                CommittedTable(TextTableIds.Abilities),
                CommittedTable(TextTableIds.Items)
            });
        }

        public static TextCatalog Ui()
        {
            return TextCatalog.Create(new[] { UiTable() });
        }

        // The actors that the client tests spawn, named as the tests expect: Mira of the city
        // services, the Feral Wolf, and the Iron Vein.
        public static TextCatalog DevelopmentActors()
        {
            return DevelopmentActorTexts().Build();
        }

        private static ActorTexts DevelopmentActorTexts()
        {
            return new ActorTexts()
                .Actor("npc.city_services", "Mira", "She keeps the city's stores.")
                .Capability("npc.city_services", "services.dialogue", "Talk", "Talk-to")
                .Capability("npc.city_services", "services.vendor", "Trade", "Trade")
                .Capability("npc.city_services", "services.bank", "Character Bank", "Bank")
                .Actor("mob.feral_wolf", "Feral Wolf", "A lean, hungry wolf.")
                .Actor("resource.iron_vein", "Iron Vein", "A seam of iron ore runs through the rock.")
                .Capability("resource.iron_vein", "resource.mine", "Mine", "Mine");
        }

        // An actor state that names its actors from DevelopmentActors.
        public static WorldActorClientState ActorState()
        {
            var state = new WorldActorClientState();
            state.UseTexts(DevelopmentActors());
            return state;
        }

        // Builds the actor text table of a test, as the actor compiler builds the real one.
        public sealed class ActorTexts
        {
            private readonly List<(string Key, string Text)> entries = new List<(string Key, string Text)>();

            public ActorTexts Actor(string actorId, string name, string examine)
            {
                entries.Add((TextKeys.ActorName(actorId), name));
                entries.Add((TextKeys.ActorExamine(actorId), examine));
                return this;
            }

            public ActorTexts Capability(string actorId, string capabilityId, string name, string menuOption)
            {
                entries.Add((TextKeys.ActorCapabilityName(actorId, capabilityId), name));
                entries.Add((TextKeys.ActorCapabilityMenuOption(actorId, capabilityId), menuOption));
                return this;
            }

            public TextCatalog Build()
            {
                return TextCatalog.Create(new[] { BuildTable() });
            }

            public TextTableDocument BuildTable()
            {
                return TextTable.Create(
                    TextTableIds.Actors,
                    TextTableFormat.SourceLocale,
                    entries.Select(entry => new TextTableEntry { Key = entry.Key, Text = entry.Text }));
            }
        }

        // The texts of the corpse tests: the development actors, which name a Mob's corpse, and
        // the messages of the closures that the tests expect to read.
        public static TextCatalog Corpses()
        {
            return TextCatalog.Create(new[]
            {
                DevelopmentActorTexts().BuildTable(),
                MessageTable(
                    ("corpse_emptied", "The corpse is empty."),
                    ("corpse_expired", "The corpse expired and is no longer available."),
                    ("combat_character_dead", "The character died."))
            });
        }

        // One table whose texts the test chooses, for a catalog of several tables.
        public static TextTableDocument TableOf(string tableId, params (string Key, string Text)[] entries)
        {
            return TextTable.Create(
                tableId,
                TextTableFormat.SourceLocale,
                entries.Select(entry => new TextTableEntry { Key = entry.Key, Text = entry.Text }));
        }

        // The messages of a test: the text of each code it names, and the text for every other
        // code, as the real messages table has them.
        public const string UnlistedMessage = "That did not work. [{code}]";

        public static TextCatalog Messages(params (string Code, string Text)[] messages)
        {
            return TextCatalog.Create(new[] { MessageTable(messages) });
        }

        public static TextTableDocument MessageTable(params (string Code, string Text)[] messages)
        {
            var entries = new List<TextTableEntry>
            {
                new TextTableEntry { Key = TextKeys.UnlistedMessage(), Text = UnlistedMessage }
            };
            entries.AddRange(messages.Select(message => new TextTableEntry
            {
                Key = TextKeys.Message(message.Code),
                Text = message.Text
            }));
            return TextTable.Create(TextTableIds.Messages, TextTableFormat.SourceLocale, entries);
        }

        // A catalog of one table whose texts the test chooses, to prove where a text comes from.
        public static TextCatalog Of(string tableId, params (string Key, string Text)[] entries)
        {
            return TextCatalog.Create(new[]
            {
                TextTable.Create(
                    tableId,
                    TextTableFormat.SourceLocale,
                    entries.Select(entry => new TextTableEntry { Key = entry.Key, Text = entry.Text }))
            });
        }
    }
}
