namespace Mmorpg.GameService.Items.Persistence;

internal static class MovedItemIndexMigration
{
    public const string Id = "202612251421_moved_item_index";

    public const string IndexName = "ix_item_instances_moved";

    // Only the items that have moved between groups, for the opening check that compares the
    // groups. The table is large and play writes to it all the time, so the index is built beside it.
    public const string Sql = """
        create index concurrently ix_item_instances_moved on item_instances (id) where move_count > 0;
        """;
}
