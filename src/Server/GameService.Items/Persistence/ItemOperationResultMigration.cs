namespace Mmorpg.GameService.Items.Persistence;

internal static class ItemOperationResultMigration
{
    public const string Id = "202612271000_item_operation_results";

    // Nothing reads the request: its hash recognizes a repeated call. The result leaves a completed
    // operation before its row does, so a completed row may lack one. The wider check stays not valid:
    // the narrower one before it held for every old row and PostgreSQL checks every new one, so reading
    // the whole table would prove nothing. The table is vacuumed more often than the default, because
    // the space of the results is free for new rows only after a vacuum.
    public const string Sql = """
        alter table item_operations
            alter column request_payload drop not null;

        alter table item_operations
            drop constraint ck_item_operations_completion;

        alter table item_operations
            add constraint ck_item_operations_completion
                check (
                    (status = 'pending' and completed_at is null and result_payload is null)
                    or
                    (status in ('committed', 'rejected') and completed_at is not null)) not valid;

        alter table item_operations
            set (autovacuum_vacuum_scale_factor = 0.05);
        """;
}
