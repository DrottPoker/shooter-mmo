namespace Mmorpg.GameService.Items.Persistence;

internal static class ItemOperationActorAccountMigration
{
    public const string Id = "202612240930_item_operation_actor_account";

    // Accounts are the directory's, so an operation keeps the id of the account that asked for it
    // without a foreign key, also after the account is gone.
    public const string Sql = """
        alter table item_operations drop constraint item_operations_actor_account_id_fkey;
        """;
}
