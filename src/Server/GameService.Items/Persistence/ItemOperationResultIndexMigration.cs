namespace Mmorpg.GameService.Items.Persistence;

internal static class ItemOperationResultIndexMigration
{
    public const string Id = "202612271002_item_operation_result_index";

    public const string IndexName = "ix_item_operations_kept_result";

    // Only the operations that still hold their result, in the order in which retention removes the
    // results. The table is large and play writes to it all the time, so the index is built beside it.
    public const string Sql = """
        create index concurrently ix_item_operations_kept_result on item_operations (completed_at, operation_id) where result_payload is not null;
        """;
}
