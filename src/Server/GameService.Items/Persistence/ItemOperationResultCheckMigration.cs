namespace Mmorpg.GameService.Items.Persistence;

internal static class ItemOperationResultCheckMigration
{
    public const string Id = "202612271001_item_operation_result_check";

    // Reads the whole table, and nobody waits for it: item operations go on meanwhile.
    public const string Sql = """
        alter table item_operations
            validate constraint ck_item_operations_completion;
        """;
}
