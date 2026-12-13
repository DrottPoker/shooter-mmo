namespace Mmorpg.GameService.Characters.Persistence;

internal static class AdminGrantCurrencyMigration
{
    public const string Id = "202612131200_admin_grant_currency";

    // The Admin menu's currency tool credits gold with an admin_grant ledger row.
    public const string Sql = """
        alter table character_currency_ledger
            drop constraint ck_character_currency_ledger_source_kind,
            add constraint ck_character_currency_ledger_source_kind
                check (source_kind in (
                    'opening_balance',
                    'starting_balance',
                    'vendor_purchase',
                    'vendor_sale',
                    'insurance',
                    'development',
                    'quest_reward',
                    'admin_grant'));
        """;
}
