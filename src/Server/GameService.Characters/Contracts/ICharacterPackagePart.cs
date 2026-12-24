using System.Collections.Frozen;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Characters.Contracts;

// What one module adds to the package of a character that moves to another Shard Group, as
// docs/GAME_SERVICE_MODULES.md describes under Moves. Every module whose tables hold something of a
// character registers one, and CharacterTableTests fails for a table that nobody has decided about.
// Everything runs in the transaction that seals or unpacks the character, with its row locked.
public interface ICharacterPackagePart
{
    // Parents before children: they are inserted in this order and deleted in the opposite one.
    IReadOnlyList<PackedTable> Tables { get; }

    // The catalogs whose definitions the rows name.
    IReadOnlyList<PackedCatalog> Catalogs { get; }

    // Before the rows are deleted.
    Task OnSealingAsync(PostgresTransactionScope scope, MovingCharacter character, CancellationToken cancellationToken);

    // After the rows were inserted.
    Task OnUnpackedAsync(PostgresTransactionScope scope, MovingCharacter character, CancellationToken cancellationToken);
}

// A character on its way. MoveId is the move that seals or unpacks it here.
public sealed record MovingCharacter(Guid CharacterId, Guid AccountId, Guid MoveId);

// A table whose rows move with their character. Rows is the condition that finds them, with the
// parameter @CharacterId. The columns are the format of the package: a table with another list
// needs a new format, which CharacterTableTests pins.
public sealed record PackedTable(
    string Name,
    IReadOnlyList<string> Key,
    IReadOnlyList<string> Columns,
    string Rows)
{
    // Columns that get another value when they arrive, as SQL over the row, whose alias is packed.
    public IReadOnlyDictionary<string, string> OnArrival { get; init; } = FrozenDictionary<string, string>.Empty;

    // The group that the character leaves keeps the rows, because something else there shows them.
    public bool StaysToo { get; init; }
}

// A catalog that rows of a character name. Used reads the definitions that the character with
// @CharacterId uses, as an "Id" and a "Fingerprint" that says how it uses them, or null when only the
// id must exist. Offered returns those ids of the pairs in @Ids and @Fingerprints that a character
// can have in that way here. A release that the catalog's seeder lets through must never make it say
// no to a character that lives here already.
public sealed record PackedCatalog(string Name, string Used, string Offered);
