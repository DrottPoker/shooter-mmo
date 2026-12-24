namespace Mmorpg.GameService.Characters.Persistence;

internal static class CurrencyTransferKindMigration
{
    public const string Id = "202612251305_currency_transfer_kinds";

    // Reads the whole ledger, and nobody waits for it: players earn and spend meanwhile.
    public const string Sql = """
        alter table character_currency_ledger
            validate constraint ck_character_currency_ledger_source_kind;
        """;
}
