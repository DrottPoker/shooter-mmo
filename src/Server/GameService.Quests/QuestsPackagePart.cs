using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Quests;

// The quest log of a character: its active quests with their progress, and what it completed.
internal sealed class QuestsPackagePart(CompletedQuestSteps completedSteps) : ICharacterPackagePart
{
    public const string CatalogName = "quests";

    private const string OfCharacter = "character_id = @CharacterId";

    public IReadOnlyList<PackedTable> Tables { get; } =
    [
        new("character_quest_logs", ["character_id"], ["character_id", "revision"], OfCharacter),
        new("character_active_quests",
            ["character_id", "quest_id"],
            ["character_id", "quest_id", "step_id", "accepted_at"],
            OfCharacter),
        new("character_quest_progress",
            ["character_id", "quest_id", "objective_id"],
            ["character_id", "quest_id", "objective_id", "progress"],
            OfCharacter),
        new("character_completed_quests",
            ["character_id", "quest_id"],
            ["character_id", "quest_id", "completion_count", "last_completed_at"],
            OfCharacter)
    ];

    // The progress of an active quest names its steps and objectives, so their structure must fit. A
    // completed quest is only an id, also when the quest is retired.
    public IReadOnlyList<PackedCatalog> Catalogs { get; } =
    [
        new(CatalogName,
            """
            select definition.id as "Id", definition.structural_fingerprint as "Fingerprint"
            from character_active_quests active
            join quest_definitions definition on definition.id = active.quest_id
            where active.character_id = @CharacterId
            union all
            select completed.quest_id, null
            from character_completed_quests completed
            where completed.character_id = @CharacterId
              and not exists (
                  select 1 from character_active_quests active
                  where active.character_id = completed.character_id and active.quest_id = completed.quest_id);
            """,
            """
            select definition.id
            from unnest(@Ids::text[], @Fingerprints::text[]) as needed(id, fingerprint)
            join quest_definitions definition on definition.id = needed.id
            where needed.fingerprint is null
               or (definition.retired_at is null and definition.structural_fingerprint = needed.fingerprint);
            """)
    ];

    public Task OnSealingAsync(
        PostgresTransactionScope scope,
        MovingCharacter character,
        CancellationToken cancellationToken) => Task.CompletedTask;

    public Task OnUnpackedAsync(
        PostgresTransactionScope scope,
        MovingCharacter character,
        CancellationToken cancellationToken)
    {
        return completedSteps.AdvanceAsync(scope, character.CharacterId, cancellationToken);
    }
}
