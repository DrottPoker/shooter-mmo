namespace Mmorpg.GameService.Items.Persistence;

internal static class MovedItemEndIndexMigration
{
    public const string Id = "202612251422_moved_item_end_index";

    public const string IndexName = "ix_item_destructions_moved";

    // Only the item ends that have moved between groups, for the opening check that compares the
    // groups. The table is large and play writes to it all the time, so the index is built beside it.
    public const string Sql = """
        create index concurrently ix_item_destructions_moved on item_destructions (item_instance_id) where move_count > 0;
        """;
}
