namespace Mmorpg.GameService.Items.Persistence;

internal static class ItemEndMigration
{
    public const string Id = "202612251200_item_ends";

    // How often an item moved between Shard Groups, which its end record keeps. The copy with the
    // highest count is the true one when a database came back from an earlier moment. No item has
    // moved yet, so the default is right for every item, also one that the version before stores.
    public const string Sql = """
        alter table item_instances
            add column move_count integer not null default 0;

        alter table item_destructions
            add column move_count integer not null default 0;
        """;
}
