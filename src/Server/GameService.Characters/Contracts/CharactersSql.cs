namespace Mmorpg.GameService.Characters.Contracts;

// Read-only SQL fragments over the characters table for other modules' statements.
// Each argument is a trusted SQL expression from the caller's own statement, never a
// user value. The fragments use their own aliases so they never collide with the
// caller's.
public static class CharactersSql
{
    // A derived table of every character that is not deleted, with the columns other
    // modules may read. Use it in a from or join clause with the caller's own alias.
    public const string ActiveCharactersByName =
        "(select account_id, name, normalized_name from characters where deleted_at is null)";

    public const string ActiveCharacters =
        "(select id, account_id, name from characters where deleted_at is null)";

    // A derived table of every gold ledger row that an item operation committed: its id, its
    // character, and the operation, for the economy audit. Use it in a from or join clause with
    // the caller's own alias.
    public const string CurrencyLedgerItemOperations =
        "(select id, character_id, item_operation_id from character_currency_ledger where item_operation_id is not null)";

    // The level of the character, or null when it does not exist.
    public static string LevelOf(string characterIdExpression)
    {
        return $"""
            (select characters_sql_level.level
             from characters characters_sql_level
             where characters_sql_level.id = {characterIdExpression})
            """;
    }

    // The currency balance of a character.
    public static string CurrencyOf(string characterIdExpression)
    {
        return $"""
            (select characters_sql_currency.currency
             from characters characters_sql_currency
             where characters_sql_currency.id = {characterIdExpression})
            """;
    }

    // The character id when the character exists, deleted or not, otherwise null.
    public static string ExistingIdOrNull(string characterIdExpression)
    {
        return $"""
            (select characters_sql_character.id
             from characters characters_sql_character
             where characters_sql_character.id = {characterIdExpression})
            """;
    }
}
