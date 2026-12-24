using System.Text.RegularExpressions;
using Mmorpg.GameService.Testing;

namespace Mmorpg.GameService.Items.Tests.ItemTransactions;

// An item never ends without an end record, as docs/GAME_SERVICE_MODULES.md describes under Item
// Ends, so only one place deletes items and writes the records. An item also goes with its
// container, and a container with its character, so whoever deletes those answers for the items.
public sealed partial class ItemEndBoundaryTests
{
    private static readonly IReadOnlyDictionary<string, string> Known =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GameService.Items/Transactions/Domain/ItemDestructions.cs"] = "Ends items and writes their records.",
            ["GameService.Items/Integration/OlderItemCopies.cs"] = "Takes copies whose item goes on elsewhere, and keeps them.",
            ["GameService.Items/Retention/ClosedCorpseRetentionTask.cs"] = "Deletes only empty containers.",
            ["GameService.Items/Persistence/PlaceholderQuestItemRemovalMigration.cs"] = "Wrote the records itself.",
            ["GameService.Items/Persistence/SecureContainerRemovalMigration.cs"] = "Stopped when a container held an item."
        };

    [Fact]
    public void OnlyOnePlaceEndsItems()
    {
        var deleting = GameServiceSourceMap
            .LoadSourceFiles()
            .Where(file => EndsItems().IsMatch(file.Text))
            .Select(file => file.RelativePath);

        Assert.Equal(Known.Keys.Order(StringComparer.Ordinal), deleting.Order(StringComparer.Ordinal));
    }

    [GeneratedRegex(
        @"delete\s+from\s+(item_instances|item_containers|characters|accounts)\b|insert\s+into\s+item_destructions\b|\btruncate\s+(table\s+)?\w+",
        RegexOptions.IgnoreCase)]
    private static partial Regex EndsItems();
}
