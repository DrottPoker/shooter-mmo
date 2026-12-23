using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Sessions;
using Mmorpg.SimulationWorker.WorldActors;
using Mmorpg.WorldData.Quests;

namespace Mmorpg.SimulationWorker.Quests;

// The quest route's operation kinds, as GameService names them.
public static class QuestOperationKinds
{
    public const string Accept = "accept_quest";
    public const string Abandon = "abandon_quest";
    public const string RegrantItems = "regrant_quest_items";
    public const string TalkTo = "talk_to_quest_npc";
    public const string Deliver = "deliver_quest_items";
    public const string TurnIn = "turn_in_quest";
    public const string CreditMobKill = "credit_mob_kill";

    // The development quest tools of the Admin menu, which only a Development GameService runs.
    public const string AdminAccept = "admin_accept_quest";
    public const string AdminCompleteObjective = "admin_complete_quest_objective";
    public const string AdminCompleteStep = "admin_complete_quest_step";
    public const string AdminMakeReady = "admin_make_quest_ready";
    public const string AdminReset = "admin_reset_quest";
    public const string AdminResetChain = "admin_reset_quest_chain";
    public const string AdminResetAll = "admin_reset_quests";

    // The development progression and currency tools of the Admin menu, which run on the quest
    // route too.
    public const string AdminSetLevel = "admin_set_character_level";
    public const string AdminGrantExperience = "admin_grant_experience";
    public const string AdminGrantCurrency = "admin_grant_currency";
}

// One quest action of a live character. QuestNpcActorId is the actor definition of the NPC whose
// quests capability the open interaction validated, or null outside an interaction. A Mob kill
// credit names the credited Mob's actor definition, tags, level, and experience percent instead of
// a quest, and since no client intent caused it, its quest log change names no operation. The
// Admin menu's progression tools name a Level or an Experience instead of a quest, and its
// currency tool a Currency amount.
public sealed record QuestOperation(
    Guid OperationId,
    string OperationKind,
    string? QuestId,
    string? QuestNpcActorId = null,
    string? ObjectiveId = null,
    string? RewardChoiceDefinitionId = null,
    string? MobActorId = null,
    IReadOnlyList<string>? MobTags = null,
    bool ClientIntent = true,
    int? MobLevel = null,
    int? MobExperiencePercent = null,
    int? Level = null,
    long? Experience = null,
    long? Currency = null,
    int CreditedPlayers = 1,
    int MobGold = 0)
{
    public Guid ReportedOperationId => ClientIntent ? OperationId : Guid.Empty;
}

// What a quest action committed for the client: the item-state revision after it, the item and
// quest log changes to patch with, the character's progression after a committed grant with why it
// changed, or why it failed and whether the session ends. An uncertain failure may have committed
// or never reached GameService, so a system operation such as a kill credit asks again later with
// the same operation id.
public sealed record QuestOperationOutcome(
    bool Succeeded,
    string Code,
    string Message,
    long ItemStateRevision = 0,
    bool ShouldDisconnect = false,
    RealtimeOwnerItemStateChanged? ItemStateChange = null,
    RealtimeQuestLogChanged? QuestLogChange = null,
    bool Uncertain = false,
    SimulationProgressionChange? Progression = null,
    RealtimeProgressionChangeReason ProgressionReason = RealtimeProgressionChangeReason.QuestReward)
{
    public static QuestOperationOutcome Rejected(string code, string message, bool shouldDisconnect = false)
    {
        return new QuestOperationOutcome(false, code, message, ShouldDisconnect: shouldDisconnect);
    }
}

// Runs one quest action of a live character through GameService and applies what it committed:
// the character's item state and its quest log. An answer that may have been lost after the
// commit, such as a timeout, asks once more with the same operation id, which replays a committed
// result. When that is uncertain too and the action can have changed the quest log, the worker reads
// the log again and the client reloads its own; a log that cannot be read is read before the next
// quest action. It follows the quest log changes of gathering yields the same way. It runs off the
// realtime loop and touches only the synchronized stores.
public sealed class QuestOperationExecutor(
    GameServiceClient gameServiceClient,
    CharacterItemStateStore itemStateStore,
    ActiveSimulationSessionStore sessionStore,
    CharacterQuestLogStore questLogs,
    QuestCatalogRuntimeDocument questCatalog)
{
    private readonly CommittedCarryApplier carryApplier = new(itemStateStore, sessionStore);
    private readonly Dictionary<string, QuestDefinition> questsById =
        questCatalog.Quests.ToDictionary(quest => quest.Id, StringComparer.Ordinal);
    private readonly QuestProgressFilter progress = new(questLogs, questCatalog);

    public async Task<QuestOperationOutcome> ExecuteAsync(
        ActiveSimulationSession session,
        QuestOperation operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(operation);
        if (session.IsSyntheticBot)
        {
            return QuestOperationOutcome.Rejected(
                "quests_unavailable",
                "Synthetic development sessions never take part in quests.");
        }

        // The log the action builds on must hold every committed change.
        long? reloadFrom = null;
        if (questLogs.IsStale(session.CharacterId, session.SimulationSessionId))
        {
            var reread = await ReadAgainAsync(session, cancellationToken);
            if (reread.Error is { } error && EndsConnection(operation, error.Code))
            {
                return QuestOperationOutcome.Rejected(error.Code, error.Message, shouldDisconnect: true);
            }

            reloadFrom = reread.ReplacedRevision;
            if (reloadFrom is null)
            {
                return QuestOperationOutcome.Rejected(
                    "quest_log_unavailable",
                    "The quest log could not be read from GameService. Try again shortly.") with
                {
                    Uncertain = true
                };
            }
        }

        // What the worker's own catalog and log already refuse never reaches GameService, so a
        // client intent with any id costs no stored operation. A log that the read above moved on
        // may hold a change the client missed, so the client reads its own again.
        if (operation.ClientIntent && Refuse(session, operation) is { } refused)
        {
            return refused with
            {
                QuestLogChange = ReloadNotice(session, operation.ReportedOperationId, reloadFrom)
            };
        }

        var request = new SimulationQuestOperationRequest(
            operation.OperationId,
            session.AccountId,
            session.CharacterId,
            session.WorkerId,
            session.WorkerRuntimeId,
            session.ShardId,
            session.SimulationSessionToken,
            questCatalog.Revision,
            operation.OperationKind,
            operation.QuestId,
            operation.QuestNpcActorId,
            operation.ObjectiveId,
            operation.RewardChoiceDefinitionId,
            operation.MobActorId,
            operation.MobTags,
            operation.MobLevel,
            operation.MobExperiencePercent,
            operation.Level,
            operation.Experience,
            operation.Currency,
            operation.CreditedPlayers,
            operation.MobGold);
        var result = await gameServiceClient.MutateSimulationQuestsAsync(
            session.SimulationSessionId,
            request,
            cancellationToken);
        if (IsUncertain(result))
        {
            result = await gameServiceClient.MutateSimulationQuestsAsync(
                session.SimulationSessionId,
                request,
                cancellationToken);
        }

        if (!result.Succeeded)
        {
            var uncertain = IsUncertain(result);
            if (uncertain && MayChangeQuestLog(session, operation))
            {
                questLogs.MarkStale(session.CharacterId, session.SimulationSessionId);
                reloadFrom ??= CurrentRevision(session);
                await ReadAgainAsync(session, cancellationToken);
            }

            return QuestOperationOutcome.Rejected(
                result.Error!.Code,
                result.Error.Message,
                EndsConnection(operation, result.Error.Code)) with
            {
                QuestLogChange = ReloadNotice(session, operation.ReportedOperationId, reloadFrom),
                Uncertain = uncertain
            };
        }

        // An action that moved no item, such as a talk or a kill credit, leaves the item state as
        // the worker holds it, also for a session whose player already left. A kill credit that
        // changed no quest leaves the quest log at its revision, so it sends the client nothing.
        // The progression that a grant reports goes to the realtime loop with the outcome.
        var transaction = result.Value!;
        var itemStateRevision = transaction.CharacterState!.ItemStateRevision;
        RealtimeOwnerItemStateChanged? itemChange = null;
        if (transaction.CharacterRevisions.Count > 0)
        {
            if (!CommittedCarryApplier.TryGetCommittedState(transaction, out var committed))
            {
                return Diverged();
            }

            var applied = carryApplier.Apply(session, committed, out var current);
            if (CommittedCarryApplier.IsDiverged(applied))
            {
                return Diverged();
            }

            itemStateRevision = current.ItemStateRevision;
            itemChange = applied == ItemStateApplyResult.Applied
                ? OwnerItemStateChangeMapper.TryCreate(operation.ReportedOperationId, session.CharacterId, transaction)
                : null;
        }

        var questChange = transaction.QuestLog is { } log
            && questLogs.TryApply(session.CharacterId, session.SimulationSessionId, log, out var previousRevision)
            && reloadFrom is null
                ? QuestLogChangeMapper.Create(operation.ReportedOperationId, previousRevision, log)
                : ReloadNotice(session, operation.ReportedOperationId, reloadFrom);
        return new QuestOperationOutcome(
            true,
            NoticeCode(operation.OperationKind),
            string.Empty,
            itemStateRevision,
            ItemStateChange: itemChange,
            QuestLogChange: questChange,
            Progression: transaction.Progression,
            ProgressionReason: ProgressionReasonOf(operation.OperationKind));
    }

    // Why the owner's progression changed: a kill credit's experience, an admin tool, or a quest's
    // reward.
    internal static RealtimeProgressionChangeReason ProgressionReasonOf(string operationKind)
    {
        return operationKind switch
        {
            QuestOperationKinds.CreditMobKill => RealtimeProgressionChangeReason.MobKill,
            QuestOperationKinds.AdminSetLevel or QuestOperationKinds.AdminGrantExperience => RealtimeProgressionChangeReason.Admin,
            _ => RealtimeProgressionChangeReason.QuestReward
        };
    }

    // A committed gathering yield, with the quest log change it made when it counted for a quest.
    // The change patches the log and the client like a quest action; a stale log, which may miss
    // an earlier change, is read again instead, and the client reloads its own.
    public async Task<RealtimeQuestLogChanged?> FollowAsync(
        ActiveSimulationSession session,
        SimulationQuestLogChange? change,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (change is not null
            && questLogs.TryApply(session.CharacterId, session.SimulationSessionId, change, out var previousRevision))
        {
            return QuestLogChangeMapper.Create(Guid.Empty, previousRevision, change);
        }

        if (!questLogs.IsStale(session.CharacterId, session.SimulationSessionId))
        {
            return null;
        }

        var reloadFrom = (await ReadAgainAsync(session, cancellationToken)).ReplacedRevision;
        return ReloadNotice(session, Guid.Empty, reloadFrom);
    }

    // A gathering yield that may have counted for a quest before its answer was lost leaves the
    // log stale until GameService's replaces it, and the client reloads its own once it did.
    public async Task<RealtimeQuestLogChanged?> RecoverAsync(
        ActiveSimulationSession session,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!questLogs.TryGet(session.CharacterId, session.SimulationSessionId, out var log))
        {
            return null;
        }

        questLogs.MarkStale(session.CharacterId, session.SimulationSessionId);
        await ReadAgainAsync(session, cancellationToken);
        return ReloadNotice(session, Guid.Empty, log!.Revision);
    }

    // An answer that ends the session ends the player's connection. One that says the account
    // session ended does so only for what a client asked for; a kill credit is the body's work,
    // which GameService still runs, so such an answer to it is a plain rejection.
    private static bool EndsConnection(QuestOperation operation, string code)
    {
        return GameServiceOutcome.EndsItemSession(code)
            || (operation.ClientIntent && GameServiceOutcome.EndsAccountSession(code));
    }

    // A lost answer, a failure after the commit such as a read of the committed state, or a
    // transaction that concurrent database work rolled back. The same operation id asks again, and
    // after a second such answer the action is uncertain, since the first may have committed.
    private static bool IsUncertain(GameServiceResult<SimulationItemTransactionResponse> result)
    {
        return !result.Succeeded && GameServiceOutcome.IsRetryable(result.Error!.Code, result.StatusCode);
    }

    // Whether the action can have changed the quest log, asked while the log still holds every change
    // before it. Most kills are credited for their experience alone, and a log that went stale for
    // one of those would make the player's next corpse ask GameService about quest drops.
    private bool MayChangeQuestLog(ActiveSimulationSession session, QuestOperation operation)
    {
        return operation.OperationKind != QuestOperationKinds.CreditMobKill
            || progress.CountsKill(session, operation.MobActorId!, operation.MobTags ?? []);
    }

    // Replaces a stale log with GameService's and returns the revision it replaced, which is null
    // when GameService could not be read and the log stays stale, with GameService's error.
    private async Task<QuestLogReread> ReadAgainAsync(ActiveSimulationSession session, CancellationToken cancellationToken)
    {
        var result = await gameServiceClient.ReadSimulationQuestLogAsync(
            session.SimulationSessionId,
            new SimulationQuestLogRequest(
                session.AccountId,
                session.CharacterId,
                session.WorkerId,
                session.WorkerRuntimeId,
                session.ShardId,
                session.SimulationSessionToken,
                questCatalog.Revision),
            cancellationToken);
        if (!result.Succeeded)
        {
            return new QuestLogReread(null, result.Error);
        }

        return new QuestLogReread(
            questLogs.TryReplace(
                session.CharacterId,
                session.SimulationSessionId,
                CharacterQuestLog.From(result.Value!),
                out var replaced)
                ? replaced
                : null,
            null);
    }

    private long CurrentRevision(ActiveSimulationSession session)
    {
        return questLogs.TryGet(session.CharacterId, session.SimulationSessionId, out var log) ? log!.Revision : 0;
    }

    // Tells the client to read its quest log again once the worker's moved past the revision it
    // last sent, because the client may have missed what came between.
    private RealtimeQuestLogChanged? ReloadNotice(ActiveSimulationSession session, Guid operationId, long? reloadFrom)
    {
        var current = CurrentRevision(session);
        return reloadFrom is { } previous && current > previous
            ? new RealtimeQuestLogChanged(operationId, previous, current, true, [])
            : null;
    }

    // The refusals GameService would answer for an id the quest catalog does not hold, an action on
    // a quest the read log does not have active, an objective of another quest or kind, and a
    // reward the quest does not offer, with GameService's codes. The actions that name no quest,
    // resetting every quest and the progression and currency tools, leave the refusals to
    // GameService.
    private QuestOperationOutcome? Refuse(ActiveSimulationSession session, QuestOperation operation)
    {
        if (operation.OperationKind is QuestOperationKinds.AdminResetAll
            or QuestOperationKinds.AdminSetLevel
            or QuestOperationKinds.AdminGrantExperience
            or QuestOperationKinds.AdminGrantCurrency)
        {
            return null;
        }

        if (operation.QuestId is null || !questsById.TryGetValue(operation.QuestId, out var quest))
        {
            return QuestOperationOutcome.Rejected("quest_not_found", "The quest catalog holds no such quest.");
        }

        if (RequiresActiveQuest(operation.OperationKind)
            && questLogs.TryGet(session.CharacterId, session.SimulationSessionId, out var log)
            && !log!.ActiveQuests.ContainsKey(quest.Id))
        {
            return QuestOperationOutcome.Rejected("quest_not_active", "The character does not have this quest active.");
        }

        var objectiveKind = operation.OperationKind switch
        {
            QuestOperationKinds.TalkTo => QuestObjectiveKindIds.TalkTo,
            QuestOperationKinds.Deliver => QuestObjectiveKindIds.Deliver,
            _ => null
        };
        if (operation.ObjectiveId is { } objectiveId
            && !quest.Steps.SelectMany(step => step.Objectives).Any(objective =>
                string.Equals(objective.Id, objectiveId, StringComparison.Ordinal)
                && (objectiveKind is null || string.Equals(objective.Kind, objectiveKind, StringComparison.Ordinal))))
        {
            return QuestOperationOutcome.Rejected("quest_objective_invalid", "The quest has no such objective of this kind.");
        }

        if (operation.RewardChoiceDefinitionId is { } choice
            && !quest.RewardChoiceItems.Any(item => string.Equals(item.DefinitionId, choice, StringComparison.Ordinal)))
        {
            return QuestOperationOutcome.Rejected("quest_reward_choice_invalid", "The quest does not offer this reward.");
        }

        return null;
    }

    private static bool RequiresActiveQuest(string operationKind)
    {
        return operationKind is QuestOperationKinds.Abandon
            or QuestOperationKinds.RegrantItems
            or QuestOperationKinds.TalkTo
            or QuestOperationKinds.Deliver
            or QuestOperationKinds.TurnIn
            or QuestOperationKinds.AdminCompleteObjective
            or QuestOperationKinds.AdminCompleteStep
            or QuestOperationKinds.AdminMakeReady;
    }

    private sealed record QuestLogReread(long? ReplacedRevision, SimulationWorkerErrorResponse? Error);

    private static QuestOperationOutcome Diverged()
    {
        return QuestOperationOutcome.Rejected(
            "item_state_diverged",
            "The committed quest action diverged from the active simulation state.",
            shouldDisconnect: true);
    }

    // The notice the client shows for a committed quest operation.
    private static string NoticeCode(string operationKind)
    {
        return operationKind switch
        {
            QuestOperationKinds.Accept => WorldInteractionNoticeCodes.QuestAccepted,
            QuestOperationKinds.Abandon => WorldInteractionNoticeCodes.QuestAbandoned,
            QuestOperationKinds.RegrantItems => WorldInteractionNoticeCodes.QuestItemsRegranted,
            QuestOperationKinds.TalkTo => WorldInteractionNoticeCodes.QuestObjectiveCompleted,
            QuestOperationKinds.Deliver => WorldInteractionNoticeCodes.QuestItemsDelivered,
            QuestOperationKinds.TurnIn => WorldInteractionNoticeCodes.QuestCompleted,
            QuestOperationKinds.CreditMobKill => WorldInteractionNoticeCodes.QuestKillCounted,
            _ => string.Empty
        };
    }
}

// Turns a committed quest log change into the message the client patches its quest log with. A
// change that one packet cannot list asks the client to read its quest log again.
internal static class QuestLogChangeMapper
{
    public static RealtimeQuestLogChanged Create(
        Guid operationId,
        long previousRevision,
        SimulationQuestLogChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var quests = change.Quests
            .Select(quest => new RealtimeQuestChange(
                quest.QuestId,
                quest.StepId ?? string.Empty,
                quest.Objectives
                    .Select(objective => new RealtimeQuestObjectiveProgress(objective.ObjectiveId, objective.Progress))
                    .ToArray(),
                quest.CompletionCount))
            .ToArray();
        var listed = new RealtimeQuestLogChanged(operationId, previousRevision, change.Revision, false, quests);
        return quests.Length > 0 && RealtimeProtocol.CanEncodeQuestLogChanged(listed)
            ? listed
            : new RealtimeQuestLogChanged(operationId, previousRevision, change.Revision, true, []);
    }
}
