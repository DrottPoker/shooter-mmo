using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.WorldData.Content
{
    // One authored definition file below a content domain's definitions directory.
    public sealed class ContentDefinitionFile
    {
        public ContentDefinitionFile(string id, string path)
        {
            Id = id;
            Path = path;
        }

        public string Id { get; }

        public string Path { get; }
    }

    // Repository layout of authored content and the generated data compiled from it.
    // Unity tools, .NET tools, and tests share these locations and naming rules.
    public static class ContentLayout
    {
        public const string SolutionFileName = "Mmorpg.slnx";
        public const string CatalogFileName = "catalog.json";
        public const string DefinitionsDirectoryName = "definitions";
        public const string VendorsDirectoryName = "vendors";
        public const string ActorSpawnsFileName = "actor-spawns.json";
        public const string CollisionSourceFileName = "collision.json";
        public const string ItemCatalogFileName = "core.item-catalog.json";
        public const string ActorCatalogFileName = "core.actor-catalog.json";
        public const string WorldActorSpawnsFileName = "world-actor-spawns.json";
        public const string CollisionManifestFileName = "manifest.json";

        // Unity loads collision as Addressables whose addresses mirror this directory:
        // "WorldCollision/<world>/manifest.json" and "WorldCollision/<world>/<chunk>.bytes".
        public const string CollisionDirectoryName = "WorldCollision";

        public const int MaximumDefinitionIdLength = 128;

        // GameService serves a catalog below /api/content under its catalog id, so a catalog id
        // follows the id rule of that route. A GameService test pins the two rules to each other.
        public const int MaximumCatalogIdLength = 64;

        // The catalog id rule as the compilers state it in their errors.
        public const string CatalogIdRule =
            "a lowercase letter followed by at most 63 lowercase letters, digits, '-', '_', or '.'";

        private const string DefinitionFileExtension = ".json";

        // Every World directory holds these authored files. The SimulationWorker needs the
        // manifest and the data compiled from the other two at startup.
        public static readonly IReadOnlyList<string> RequiredWorldFileNames = Array.AsReadOnly(
            new[]
            {
                WorldManifestFormat.FileName,
                ActorSpawnsFileName,
                CollisionSourceFileName
            });

        private static readonly HashSet<string> ReservedFileNames = new HashSet<string>(
            new[]
            {
                "con", "prn", "aux", "nul",
                "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
                "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9"
            },
            StringComparer.Ordinal);

        public static string FindRepositoryRoot(string startDirectory)
        {
            if (string.IsNullOrWhiteSpace(startDirectory))
            {
                throw new ArgumentException("A start directory is required.", nameof(startDirectory));
            }

            var directory = new DirectoryInfo(Path.GetFullPath(startDirectory));
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, SolutionFileName)))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException(
                "Could not locate " + SolutionFileName + " above '" + startDirectory + "'.");
        }

        public static string ContentRoot(string repositoryRoot)
        {
            return Path.Combine(repositoryRoot, "content");
        }

        public static string GeneratedRoot(string repositoryRoot)
        {
            return Path.Combine(repositoryRoot, "src", "Shared", "WorldData", "Generated");
        }

        public static string ItemsDirectory(string contentRoot)
        {
            return Path.Combine(contentRoot, "items");
        }

        public static string ActorsDirectory(string contentRoot)
        {
            return Path.Combine(contentRoot, "actors");
        }

        // The text that is written by hand, one file per table: "text/<table>.json".
        public static string TextSourceDirectory(string contentRoot)
        {
            return Path.Combine(contentRoot, Text.TextSourceFormat.DirectoryName);
        }

        public static string TextSourcePath(string contentRoot, string tableId)
        {
            if (!Text.TextSource.TableIds.Contains(tableId, StringComparer.Ordinal))
            {
                throw new InvalidDataException(
                    "Text table '" + tableId + "' is not a table that is written by hand.");
            }

            return Path.Combine(
                TextSourceDirectory(contentRoot),
                tableId + Text.TextSourceFormat.FileSuffix);
        }

        public static string QuestsDirectory(string contentRoot)
        {
            return Path.Combine(contentRoot, Quests.QuestCatalogFormat.QuestsDirectoryName);
        }

        public static string AbilitiesDirectory(string contentRoot)
        {
            return Path.Combine(contentRoot, Abilities.AbilityCatalogFormat.AbilitiesDirectoryName);
        }

        // The character appearance content: the kinds of a look and what every body model offers.
        public static string CharacterAppearancePath(string contentRoot)
        {
            return Path.Combine(contentRoot, "characters", "appearance.json");
        }

        // The progression rules: the level curve, Mob experience, and the level difference rails.
        public static string ProgressionDirectory(string contentRoot)
        {
            return Path.Combine(contentRoot, Progression.ProgressionRulesFormat.DirectoryName);
        }

        public static string ProgressionRulesPath(string contentRoot)
        {
            return Path.Combine(ProgressionDirectory(contentRoot), Progression.ProgressionRulesFormat.FileName);
        }

        // Development-only data, such as the item packages of the development item tool.
        public static string DevelopmentDirectory(string contentRoot)
        {
            return Path.Combine(contentRoot, "development");
        }

        public static string DevelopmentItemPackagesPath(string contentRoot)
        {
            return Path.Combine(DevelopmentDirectory(contentRoot), "item-packages.json");
        }

        public static string WorldsDirectory(string contentRoot)
        {
            return Path.Combine(contentRoot, "worlds");
        }

        public static string WorldDirectory(string contentRoot, string worldId)
        {
            return Path.Combine(WorldsDirectory(contentRoot), RequireWorldId(worldId));
        }

        public static string ActorSpawnsPath(string contentRoot, string worldId)
        {
            return Path.Combine(WorldDirectory(contentRoot, worldId), ActorSpawnsFileName);
        }

        public static string CollisionSourcePath(string contentRoot, string worldId)
        {
            return Path.Combine(
                WorldDirectory(contentRoot, worldId),
                CollisionSourceFileName);
        }

        public static string GeneratedItemCatalogPath(string generatedRoot)
        {
            return Path.Combine(generatedRoot, "Items", ItemCatalogFileName);
        }

        public static string GeneratedWorldsDirectory(string generatedRoot)
        {
            return Path.Combine(generatedRoot, "Worlds");
        }

        // The compiled actor catalog that every World shares, outside Worlds/ because every
        // directory there is a World.
        public static string GeneratedActorsDirectory(string generatedRoot)
        {
            return Path.Combine(generatedRoot, "Actors");
        }

        public static string GeneratedActorCatalogPath(string generatedRoot)
        {
            return Path.Combine(GeneratedActorsDirectory(generatedRoot), ActorCatalogFileName);
        }

        public static string GeneratedQuestCatalogPath(string generatedRoot)
        {
            return Path.Combine(generatedRoot, "Quests", Quests.QuestCatalogFormat.CatalogFileName);
        }

        public static string GeneratedAbilityCatalogPath(string generatedRoot)
        {
            return Path.Combine(generatedRoot, "Abilities", Abilities.AbilityCatalogFormat.CatalogFileName);
        }

        public static string GeneratedWorldActorSpawnsPath(string generatedRoot, string worldId)
        {
            return Path.Combine(
                GeneratedWorldsDirectory(generatedRoot),
                RequireWorldId(worldId),
                WorldActorSpawnsFileName);
        }

        // The text tables of one locale: "Text/<locale>/<table>.text-table.json".
        public static string GeneratedTextDirectory(string generatedRoot, string locale)
        {
            if (!Text.TextTable.IsValidLocale(locale))
            {
                throw new InvalidDataException("Locale '" + locale + "' is invalid.");
            }

            return Path.Combine(generatedRoot, Text.TextTableFormat.DirectoryName, locale);
        }

        public static string GeneratedTextTablePath(string generatedRoot, string locale, string tableId)
        {
            if (!Text.TextTableIds.All.Contains(tableId, StringComparer.Ordinal))
            {
                throw new InvalidDataException("Text table '" + tableId + "' is not a known table.");
            }

            return Path.Combine(
                GeneratedTextDirectory(generatedRoot, locale),
                tableId + Text.TextTableFormat.FileSuffix);
        }

        public static string GeneratedCollisionRoot(string generatedRoot)
        {
            return Path.Combine(generatedRoot, CollisionDirectoryName);
        }

        public static string GeneratedCollisionDirectory(string generatedRoot, string worldId)
        {
            return Path.Combine(GeneratedCollisionRoot(generatedRoot), RequireWorldId(worldId));
        }

        public static string CatalogPath(string domainDirectory)
        {
            return Path.Combine(domainDirectory, CatalogFileName);
        }

        public static string DefinitionsDirectory(string domainDirectory)
        {
            return Path.Combine(domainDirectory, DefinitionsDirectoryName);
        }

        // Vendor profiles live next to the item definitions they offer and buy.
        public static string VendorsDirectory(string itemsDirectory)
        {
            return Path.Combine(itemsDirectory, VendorsDirectoryName);
        }

        public static string VendorPath(string itemsDirectory, string vendorId)
        {
            return Path.Combine(VendorsDirectory(itemsDirectory), DefinitionFileName(vendorId));
        }

        public static string DefinitionPath(string domainDirectory, string definitionId)
        {
            return Path.Combine(
                DefinitionsDirectory(domainDirectory),
                DefinitionFileName(definitionId));
        }

        public static string DefinitionFileName(string definitionId)
        {
            if (!IsValidDefinitionId(definitionId))
            {
                throw new InvalidDataException(
                    "Definition id '" + definitionId + "' cannot name a content file. Use "
                    + "lowercase letters, digits, '.', '_', or '-', starting and ending with "
                    + "a letter or digit.");
            }

            return definitionId + DefinitionFileExtension;
        }

        // Definition ids name their files, so they must be portable file names on every
        // platform and can never reach outside the definitions directory.
        public static bool IsValidDefinitionId(string definitionId)
        {
            if (string.IsNullOrEmpty(definitionId)
                || definitionId.Length > MaximumDefinitionIdLength
                || !IsLowerAsciiLetterOrDigit(definitionId[0])
                || !IsLowerAsciiLetterOrDigit(definitionId[definitionId.Length - 1]))
            {
                return false;
            }

            foreach (var character in definitionId)
            {
                if (!IsLowerAsciiLetterOrDigit(character)
                    && character != '.'
                    && character != '_'
                    && character != '-')
                {
                    return false;
                }
            }

            var baseName = definitionId.Split('.')[0];
            return !ReservedFileNames.Contains(baseName);
        }

        // The id of the item, quest, or ability catalog: a lowercase ASCII letter, then lowercase
        // letters, digits, '-', '_', or '.', at most MaximumCatalogIdLength characters.
        public static bool IsValidCatalogId(string catalogId)
        {
            if (string.IsNullOrEmpty(catalogId)
                || catalogId.Length > MaximumCatalogIdLength
                || !(catalogId[0] >= 'a' && catalogId[0] <= 'z'))
            {
                return false;
            }

            foreach (var character in catalogId)
            {
                if (!IsLowerAsciiLetterOrDigit(character)
                    && character != '-'
                    && character != '_'
                    && character != '.')
                {
                    return false;
                }
            }

            return true;
        }

        // Lists definition files in id order. Hidden files are ignored; anything else that
        // is not <definition-id>.json fails, so a misplaced file never drops out silently.
        public static ContentDefinitionFile[] ListDefinitionFiles(string domainDirectory)
        {
            var directory = DefinitionsDirectory(domainDirectory);
            if (!Directory.Exists(directory))
            {
                throw new DirectoryNotFoundException(
                    "Content definitions directory does not exist at '" + directory + "'.");
            }

            return ListIdFiles(directory);
        }

        // The consumables of the ability catalog, one file per item id, next to the ability
        // definitions.
        public static string ConsumablesDirectory(string abilitiesDirectory)
        {
            return Path.Combine(abilitiesDirectory, Abilities.AbilityCatalogFormat.ConsumablesDirectoryName);
        }

        // Lists consumable files under the same naming rules. A catalog without consumables has
        // no consumables directory.
        public static ContentDefinitionFile[] ListConsumableFiles(string abilitiesDirectory)
        {
            var directory = ConsumablesDirectory(abilitiesDirectory);
            return Directory.Exists(directory)
                ? ListIdFiles(directory)
                : Array.Empty<ContentDefinitionFile>();
        }

        // Lists vendor profile files under the same naming rules. A catalog without vendors
        // has no vendors directory.
        public static ContentDefinitionFile[] ListVendorFiles(string itemsDirectory)
        {
            var directory = VendorsDirectory(itemsDirectory);
            return Directory.Exists(directory)
                ? ListIdFiles(directory)
                : Array.Empty<ContentDefinitionFile>();
        }

        private static ContentDefinitionFile[] ListIdFiles(string directory)
        {
            var files = new List<ContentDefinitionFile>();
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
            {
                var name = Path.GetFileName(entry);
                if (name.StartsWith(".", StringComparison.Ordinal))
                {
                    continue;
                }

                if (Directory.Exists(entry))
                {
                    throw new InvalidDataException(
                        "Content definitions directory '" + directory
                        + "' must not contain subdirectories, found '" + name + "'.");
                }

                if (!name.EndsWith(DefinitionFileExtension, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        "Content definition file '" + entry + "' must use the "
                        + DefinitionFileExtension + " extension.");
                }

                var id = name.Substring(0, name.Length - DefinitionFileExtension.Length);
                if (!IsValidDefinitionId(id))
                {
                    throw new InvalidDataException(
                        "Content definition file '" + entry
                        + "' must be named after a valid definition id.");
                }

                files.Add(new ContentDefinitionFile(id, entry));
            }

            return files.OrderBy(file => file.Id, StringComparer.Ordinal).ToArray();
        }

        // Lists world ids below a world root in id order. Every directory except hidden ones
        // is a World and must contain every required World file, so an incomplete World
        // fails instead of dropping out of compilation silently.
        public static string[] ListWorldIds(string worldsDirectory)
        {
            if (!Directory.Exists(worldsDirectory))
            {
                return Array.Empty<string>();
            }

            var worldIds = new List<string>();
            foreach (var directory in Directory.EnumerateDirectories(worldsDirectory))
            {
                var name = Path.GetFileName(directory);
                if (name.StartsWith(".", StringComparison.Ordinal))
                {
                    continue;
                }

                var worldId = RequireWorldId(name);
                foreach (var fileName in RequiredWorldFileNames)
                {
                    if (!File.Exists(Path.Combine(directory, fileName)))
                    {
                        throw new InvalidDataException(
                            "World '" + worldId + "' at '" + directory + "' is missing "
                            + fileName + ".");
                    }
                }

                worldIds.Add(worldId);
            }

            return worldIds.OrderBy(worldId => worldId, StringComparer.Ordinal).ToArray();
        }

        public static bool IsValidWorldId(string worldId)
        {
            if (string.IsNullOrEmpty(worldId) || worldId.Length > MaximumDefinitionIdLength)
            {
                return false;
            }

            foreach (var character in worldId)
            {
                if (!IsAsciiLetterOrDigit(character) && character != '-' && character != '_')
                {
                    return false;
                }
            }

            return true;
        }

        private static string RequireWorldId(string worldId)
        {
            if (!IsValidWorldId(worldId))
            {
                throw new InvalidDataException("World id '" + worldId + "' is invalid.");
            }

            return worldId;
        }

        private static bool IsLowerAsciiLetterOrDigit(char value)
        {
            return (value >= 'a' && value <= 'z') || (value >= '0' && value <= '9');
        }

        private static bool IsAsciiLetterOrDigit(char value)
        {
            return IsLowerAsciiLetterOrDigit(value) || (value >= 'A' && value <= 'Z');
        }
    }
}
