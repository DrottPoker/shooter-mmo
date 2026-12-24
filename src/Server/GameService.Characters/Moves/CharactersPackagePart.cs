using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Characters.Moves;

// The look, the bars, and the saved place and vitals. The character's own row is not a table of the
// package: it stays in the group, and CharacterPackages packs its level, experience and gold.
internal sealed class CharactersPackagePart : ICharacterPackagePart
{
    private const string OfCharacter = "character_id = @CharacterId";

    public IReadOnlyList<PackedTable> Tables { get; } =
    [
        // The corpses that the character leaves behind show its look.
        new("character_appearances",
            ["character_id"],
            ["character_id", "body_model", "choices", "headwear_lowered", "updated_at"],
            OfCharacter) { StaysToo = true },
        new("character_ability_bars", ["character_id"], ["character_id", "slots", "updated_at"], OfCharacter),
        new("character_action_bars", ["character_id"], ["character_id", "slots", "updated_at"], OfCharacter),
        new("character_simulation_states",
            ["character_id"],
            [
                "character_id", "world_id", "collision_revision", "position_x", "position_y", "position_z",
                "yaw_degrees", "health", "mana", "simulation_session_id", "session_sequence", "saved_at"
            ],
            OfCharacter)
    ];

    public IReadOnlyList<PackedCatalog> Catalogs { get; } = [];

    public Task OnSealingAsync(
        PostgresTransactionScope scope,
        MovingCharacter character,
        CancellationToken cancellationToken) => Task.CompletedTask;

    public Task OnUnpackedAsync(
        PostgresTransactionScope scope,
        MovingCharacter character,
        CancellationToken cancellationToken) => Task.CompletedTask;
}
