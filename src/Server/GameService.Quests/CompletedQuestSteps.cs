using Dapper;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Quests.Contracts;
using Mmorpg.WorldData.Quests;

namespace Mmorpg.GameService.Quests;

// Only new progress moves a quest to its next step, so a step that a lowered count completes
// would wait forever. Such a quest moves on here, as the progress that completed the step
// would have moved it. A step before the last holds counted objectives only, so the stored
// progress decides, and the next step starts without progress, so one move is enough.
//
// This runs for every character when a changed catalog is mirrored, and for one character that comes
// from a Shard Group whose catalog was another one.
internal sealed class CompletedQuestSteps(QuestDefinitions catalog, ICharacterQuestLog questLog)
{
    // Returns how many quests moved on.
    public async Task<int> AdvanceAsync(
        PostgresTransactionScope scope,
        Guid? characterId,
        CancellationToken cancellationToken)
    {
        var questsWithSteps = catalog.Quests.Where(quest => quest.Steps.Length > 1).ToArray();
        if (questsWithSteps.Length == 0)
        {
            return 0;
        }

        // One character is found by its index, so this is a condition of its own.
        var ofCharacter = characterId is null ? string.Empty : "and active.character_id = @CharacterId";
        var rows = await scope.Connection.QueryAsync<ActiveStepProgressRow>(new CommandDefinition(
            $"""
            select active.character_id as "CharacterId",
                   active.quest_id as "QuestId",
                   active.step_id as "StepId",
                   progress.objective_id as "ObjectiveId",
                   coalesce(progress.progress, 0) as "Progress"
            from character_active_quests active
            join unnest(@QuestIds::text[], @LastStepIds::text[]) as quests(quest_id, last_step_id)
              on quests.quest_id = active.quest_id
            left join character_quest_progress progress
              on progress.character_id = active.character_id
             and progress.quest_id = active.quest_id
            where active.step_id <> quests.last_step_id
              {ofCharacter}
            order by active.character_id, active.quest_id, progress.objective_id;
            """,
            new
            {
                CharacterId = characterId,
                QuestIds = questsWithSteps.Select(quest => quest.Id).ToArray(),
                LastStepIds = questsWithSteps.Select(quest => quest.Steps[^1].Id).ToArray()
            },
            scope.Transaction,
            cancellationToken: cancellationToken));
        var advanced = 0;
        foreach (var active in rows.GroupBy(row => (row.CharacterId, row.QuestId, row.StepId)))
        {
            var quest = catalog.Find(active.Key.QuestId);
            var stepIndex = quest is null
                ? -1
                : Array.FindIndex(quest.Steps, step => string.Equals(step.Id, active.Key.StepId, StringComparison.Ordinal));
            if (quest is null || stepIndex < 0 || stepIndex == quest.Steps.Length - 1)
            {
                continue;
            }

            var progress = active
                .Where(row => row.ObjectiveId is not null)
                .ToDictionary(row => row.ObjectiveId!, row => row.Progress, StringComparer.Ordinal);
            if (!QuestRules.IsStepComplete(quest.Steps[stepIndex], objectiveId => progress.GetValueOrDefault(objectiveId)))
            {
                continue;
            }

            var next = quest.Steps[stepIndex + 1];
            await questLog.AdvanceAsync(
                scope,
                active.Key.CharacterId,
                quest.Id,
                next.Id,
                next.Objectives.Where(QuestRules.StoresProgress).Select(objective => objective.Id).ToArray(),
                cancellationToken);
            advanced++;
        }

        return advanced;
    }

    private sealed record ActiveStepProgressRow(
        Guid CharacterId,
        string QuestId,
        string StepId,
        string? ObjectiveId,
        int Progress);
}
