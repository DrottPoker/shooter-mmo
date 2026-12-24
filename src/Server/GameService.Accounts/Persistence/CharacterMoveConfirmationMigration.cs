namespace Mmorpg.GameService.Accounts.Persistence;

internal static class CharacterMoveConfirmationMigration
{
    public const string Id = "202612251310_character_move_confirmations";

    // A move that did not arrive says why. When a group refused a sealed character, its package goes
    // home with a move of its own, which names the move that sealed it. The group that sealed a
    // package keeps it until the directory confirms that it arrived.
    public const string Sql = """
        alter table character_moves
            add column package_move_id uuid null,
            add column refusal_code text null,
            add column confirmed_at timestamptz null;

        create index ix_character_moves_unconfirmed on character_moves (from_group, ended_at, id)
            where has_arrived and confirmed_at is null and from_group is not null;
        """;
}
