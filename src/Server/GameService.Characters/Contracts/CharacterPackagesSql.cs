namespace Mmorpg.GameService.Characters.Contracts;

// Read-only SQL fragments over the packages that the group keeps, for the checks that stop a
// release from breaking what characters have. A package may be unpacked again, so it counts like
// the rows of a character that lives here. One that was set aside never is, so it does not.
public static class CharacterPackagesSql
{
    // A derived table of every package that is kept, with its text.
    private const string Kept = """
        (select content, needs from character_departures where needs is not null and not is_set_aside
         union all
         select content, needs from character_arrivals where needs is not null)
        """;

    // A derived table of every package that the group keeps for a move, with its move_id and its
    // content as jsonb: what left, what was set aside, and what arrived.
    public const string ByMove = """
        (select move_id, content::jsonb as content from character_departures where content is not null
         union all
         select move_id, content::jsonb from character_arrivals where content is not null and kind = 'full')
        """;

    // A derived table of the looks in the packages, with their body_model and choices.
    public const string Looks = $"""
        (select distinct needs -> 'look' ->> 'bodyModel' as body_model, needs -> 'look' -> 'choices' as choices
         from {Kept} kept)
        """;

    // A derived table of the definitions of a catalog that packages need, with their id and
    // fingerprint. The name is that of a PackedCatalog.
    public static string Definitions(string catalogName)
    {
        return $"""
            (select distinct needed.key as id, needed.value as fingerprint
             from {Kept} kept
             cross join lateral jsonb_each_text(kept.needs -> 'definitions' -> '{catalogName}') needed)
            """;
    }

    // A derived table of the packed rows of a table, each as the jsonb column packed. It reads the
    // whole text of every package, so it is for a question that a release asks rarely.
    public static string Rows(string tableName)
    {
        return $"""
            (select packed
             from {Kept} kept
             cross join lateral jsonb_array_elements(kept.content::jsonb -> 'tables' -> '{tableName}') packed)
            """;
    }
}
