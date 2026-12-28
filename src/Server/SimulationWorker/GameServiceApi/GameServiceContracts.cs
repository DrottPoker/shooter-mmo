using System.Net;
using System.Text.Json.Serialization;

namespace Mmorpg.SimulationWorker.GameServiceApi;

// The ticket id, the client's nonce, and its proof from the join request, with the protocol
// version of the request. GameService checks the proof before it consumes the ticket.
public sealed record ConsumeSimulationJoinTicketRequest(
    Guid TicketId,
    byte[] ClientNonce,
    byte[] Proof,
    int ProtocolVersion,
    string WorkerId,
    string RuntimeId,
    string ShardId);

public sealed record ConsumedSimulationJoinTicketResponse(
    Guid AccountId,
    Guid CharacterId,
    string CharacterName,
    string ShardId,
    string WorldId,
    string WorkerId,
    string WorkerRuntimeId,
    Guid SimulationSessionId,
    string SimulationSessionToken,
    DateTime SessionExpiresAt,
    long ItemStateRevision,
    long CarriedWeight,
    long CarryCapacity,
    bool IsReconnect)
{
    public bool IsSyntheticBot { get; init; }

    public SyntheticPlayerSpawn? SyntheticSpawn { get; init; }

    public DateTime? AccountCreatedAt { get; init; }

    public long BlockRevision { get; init; }

    public Guid[]? BlockedAccounts { get; init; }

    public DateTime? ChatMutedUntil { get; init; }

    public string? ChatMuteReason { get; init; }

    // The epoch of the worker runtime's session lease that the session lives on, as
    // SimulationWorkerHeartbeatResponse carries it. Null for a development bot, which GameService
    // keeps in memory and answers only in the session comparison.
    public long? SessionLeaseEpoch { get; init; }

    // How many times GameService issued the session's token: it grows with every reconnect's
    // consumption of a ticket, which rotates the token, so of two joins of one session the one with
    // the higher number consumed last, whatever order their answers arrive in. 0 when GameService
    // gives none, as for a development bot, and then the join is not ordered.
    public long SessionGeneration { get; init; }

    // What the character has equipped at ItemStateRevision.
    public IReadOnlyList<SimulationEquippedItem> Equipment { get; init; } = [];

    // How the character looks; null for a development bot, which the worker dresses itself.
    public SimulationAppearance? Appearance { get; init; }

    // The character's stored ability bar, or null when it never stored one, as a new character or
    // a development bot; the worker then gives it the default bar.
    public SimulationAbilityBar? AbilityBar { get; init; }

    // The character's stored action bar, or null when it never stored one, as a new character or
    // a development bot; the worker then gives it an empty bar.
    public SimulationActionBar? ActionBar { get; init; }

    // The character's saved place and vitals, or null when it has none, as a development bot.
    public SimulationSavedCharacterState? SavedState { get; init; }

    // The character's level and experience at the consume; null for a development bot.
    public SimulationProgression? Progression { get; init; }

    // The ticket's transport key, from which the worker derives the keys of the peer's sealed
    // datagrams. The join zeroes it once it derived them.
    public byte[] TransportKey { get; init; } = [];
}

// Optional nonpersistent start supplied by the stress authority.
public sealed record SyntheticPlayerSpawn(string CollisionRevision, float X, float Z);

// A character's saved place and vitals: the World and its collision revision when the state was
// saved, the position and facing as the simulation's floats, and health and mana.
public sealed record SimulationSavedCharacterState(
    string WorldId,
    string CollisionRevision,
    float PositionX,
    float PositionY,
    float PositionZ,
    float YawDegrees,
    int Health,
    int Mana);

// A character's level, the experience it gathered inside that level, what the level needs, and the
// highest Mob level that gives it no experience, as GameService computed them. That level is
// int.MaxValue at the highest level, where no Mob gives any.
public sealed record SimulationProgression(
    int Level,
    long Experience,
    long ExperienceToNextLevel,
    int HighestMobLevelWithoutExperience);

// A character's place and vitals as the worker sends them, numbered within its simulation session.
public sealed record SimulationCharacterStateRequest(
    long Sequence,
    float PositionX,
    float PositionY,
    float PositionZ,
    float YawDegrees,
    int Health,
    int Mana);

// The release of a session, with the final state of its character when the worker has one.
public sealed record SimulationSessionReleaseRequest(
    string WorkerRuntimeId,
    string SessionToken,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SimulationCharacterStateRequest? FinalState = null);

// One character state of a checkpoint.
public sealed record SimulationCharacterCheckpointEntry(
    Guid SimulationSessionId,
    long Sequence,
    float PositionX,
    float PositionY,
    float PositionZ,
    float YawDegrees,
    int Health,
    int Mana);

// The changed character states of this worker runtime's sessions.
public sealed record SimulationCharacterCheckpointRequest(
    string RuntimeId,
    IReadOnlyList<SimulationCharacterCheckpointEntry> States);

// How many states a checkpoint saved, and how many it skipped because their session was no
// longer the character's active session here or a newer state of that session was stored.
public sealed record SimulationCharacterCheckpointResponse(int Accepted, int Skipped);

// A character's body model, the choices of its look, and whether it lowered its headwear.
public sealed record SimulationAppearance(
    string BodyModel,
    IReadOnlyList<SimulationAppearanceChoice> Choices,
    bool HeadwearLowered);

public sealed record SimulationAppearanceChoice(string Kind, string Slot, string Option);

// A change of the look of a session's character: "headwear" with HeadwearLowered, or in
// Development "development_look" with a body model and choices.
public sealed record SimulationAppearanceChangeRequest(
    string WorkerRuntimeId,
    string SessionToken,
    string Change,
    bool? HeadwearLowered,
    string? BodyModel,
    IReadOnlyList<SimulationAppearanceChoice>? Choices);

// A character's ability bar: its slots in order, each an ability id or null for an empty slot.
public sealed record SimulationAbilityBar(IReadOnlyList<string?> Slots);

// The whole new ability bar of a session's character, every ability of which the worker found in
// its ability catalog.
public sealed record SimulationAbilityBarChangeRequest(
    string WorkerRuntimeId,
    string SessionToken,
    IReadOnlyList<string?> Slots);

// A character's action bar: its slots in order, each an item definition id or null for an empty
// slot.
public sealed record SimulationActionBar(IReadOnlyList<string?> Slots);

// The whole new action bar of a session's character, every item of which the worker found to be a
// consumable of its ability catalog.
public sealed record SimulationActionBarChangeRequest(
    string WorkerRuntimeId,
    string SessionToken,
    IReadOnlyList<string?> Slots);

// One occupied equipment slot, such as the equipped weapon or the arrow stack.
public sealed record SimulationEquippedItem(
    string EquipmentSlotId,
    Guid ItemInstanceId,
    string DefinitionId,
    int Quantity,
    long Revision);

// The acting character's carry state and equipment after an operation, at one revision.
public sealed record SimulationCharacterState(
    Guid CharacterId,
    long ItemStateRevision,
    long CarriedWeight,
    long CarryCapacity,
    IReadOnlyList<SimulationEquippedItem> Equipment);

// The complete list of the sessions this worker runtime holds, each with the token that proves it
// and what the worker knows about it.
public sealed record SimulationSessionComparisonRequest(
    string RuntimeId,
    IReadOnlyList<SimulationSessionComparisonEntry> Sessions);

public sealed record SimulationSessionComparisonEntry(Guid SimulationSessionId, string SessionToken)
{
    public long ItemStateRevision { get; init; }

    public long BlockRevision { get; init; }

    public DateTime? ChatMutedUntil { get; init; }

    public bool AccountSessionEnded { get; init; }
}

// The sessions of the list that the worker must change; a session that agrees is not named.
public sealed record SimulationSessionComparisonResponse(IReadOnlyList<SimulationSessionDifference> Differences);

// Error says that GameService holds no such session. Otherwise Facts and ItemState hold what
// differs.
public sealed record SimulationSessionDifference(Guid SimulationSessionId)
{
    public SimulationWorkerErrorResponse? Error { get; init; }

    public SimulationSessionFacts? Facts { get; init; }

    public SimulationSessionItemState? ItemState { get; init; }
}

public sealed record SimulationSessionItemState(
    long ItemStateRevision,
    long CarriedWeight,
    long CarryCapacity,
    IReadOnlyList<SimulationEquippedItem> Equipment);

// What GameService decides about a session and the worker cannot see itself.
public sealed record SimulationSessionFacts(
    // The code for how the session's account session ended, account_session_replaced or
    // account_session_ended, or null while it is valid. The session goes on for the body.
    string? AccountSessionEnded,
    DateTime? ChatMutedUntil,
    string? ChatMuteReason,
    long BlockRevision,
    // Null when the worker already has this revision.
    Guid[]? BlockedAccounts);

// The current facts of one generation of a session, which GameService repeats with every registry
// heartbeat until the worker confirms the revision.
public sealed record SimulationSessionChange(
    Guid SimulationSessionId,
    long Revision,
    long SessionGeneration,
    SimulationSessionFacts Facts);

// What the order says stays at GameService, which carries it out when the worker asks.
public sealed record SimulationCharacterOrder(Guid OrderId, Guid SimulationSessionId);

public sealed record SimulationOperatorOrderRequest(
    Guid AccountId,
    Guid CharacterId,
    string WorkerId,
    string WorkerRuntimeId,
    string ShardId,
    string SessionToken);

public sealed record SimulationSessionChangeConfirmation(Guid SimulationSessionId, long Revision);

public sealed record SimulationSessionLeaseResponse(
    Guid SimulationSessionId,
    Guid CharacterId,
    string ShardId,
    string WorkerId,
    string WorkerRuntimeId,
    DateTime ExpiresAt,
    long ItemStateRevision,
    long CarriedWeight,
    long CarryCapacity,
    bool Released)
{
    // What the character has equipped at ItemStateRevision.
    public IReadOnlyList<SimulationEquippedItem> Equipment { get; init; } = [];

    // Whether a release stored the final state it carried.
    public bool FinalStateSaved { get; init; }
}

// VendorProfileId is the vendor profile of the validated vendor capability, or null.
public sealed record SimulationItemAccessRequest(
    bool Bank,
    bool RecoveryStorage,
    bool InsuranceNpc,
    string? VendorProfileId = null);

public sealed record SimulationItemRevisionExpectation(
    Guid ItemInstanceId,
    long Revision);

public sealed record SimulationItemOperationRequest(
    Guid OperationId,
    Guid AccountId,
    Guid CharacterId,
    string WorkerId,
    string WorkerRuntimeId,
    string ShardId,
    string SessionToken,
    SimulationItemAccessRequest Access,
    string OperationKind,
    long ExpectedCharacterRevision,
    Guid? ItemInstanceId = null,
    long? ExpectedItemRevision = null,
    Guid? TargetItemInstanceId = null,
    long? ExpectedTargetItemRevision = null,
    Guid? DestinationContainerId = null,
    int? DestinationSlotIndex = null,
    int? Quantity = null,
    string? EquipmentSlotId = null,
    Guid? RecoveryDeliveryId = null,
    long? ExpectedRecoveryDeliveryRevision = null,
    IReadOnlyList<SimulationItemRevisionExpectation>? Items = null,
    Guid? InteractionSessionId = null,
    string? CapabilityId = null,
    string? DefinitionId = null,
    long? ExpectedPrice = null,
    string? ResourceProfileId = null,
    string? ResourceNodeId = null,
    string? RequiredToolKind = null,
    string? ResourceActorId = null);

public sealed record SimulationPlayerDeathRequest(
    Guid OperationId,
    Guid DeathEventId,
    Guid AccountId,
    Guid CharacterId,
    string WorkerId,
    string WorkerRuntimeId,
    string ShardId,
    string SessionToken,
    long ExpectedCharacterRevision,
    double PositionX,
    double PositionY,
    double PositionZ,
    double RotationX,
    double RotationY,
    double RotationZ,
    double RotationW,
    string PresentationKey,
    SimulationDeathAmmunitionRequest? AmmunitionConsumption = null,
    SimulationDeathKillerRequest? Killer = null);

// The shots the worker had not committed yet when the character died.
public sealed record SimulationDeathAmmunitionRequest(
    Guid ItemInstanceId,
    long ExpectedItemRevision,
    int Quantity);

// The killer kind is mob or character, and the id is its actor definition or character id.
public sealed record SimulationDeathKillerRequest(string Kind, string Id);

public sealed record PlayerDeathPartitionResponse(
    Guid OperationId,
    Guid DeathEventId,
    DurableCorpseResponse Corpse,
    SimulationItemCharacterRevision CharacterRevision,
    IReadOnlyList<Guid> RecoveryDeliveryIds,
    SimulationCharacterState? CharacterState = null);

// QuestId names the quest whose lineage a quest drop gets; ordinary loot names none.
public sealed record MobCorpseLootEntryRequest(
    Guid GrantId,
    string DefinitionId,
    int Quantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? QuestId = null);

public sealed record CreatePersistentMobCorpseRequest(
    Guid OperationId,
    Guid CorpseId,
    string WorkerId,
    string WorkerRuntimeId,
    string ShardId,
    string SourceActorDefinitionId,
    double PositionX,
    double PositionY,
    double PositionZ,
    double RotationX,
    double RotationY,
    double RotationZ,
    double RotationW,
    string PresentationKey,
    double LifetimeSeconds,
    IReadOnlyList<MobCorpseLootEntryRequest> Loot)
{
    // The player the Mob credited, who alone may loot the corpse, or null when everyone may.
    public Guid? OwnerCharacterId { get; init; }

    // The corpses of one Mob death share it, so a viewer sees one body.
    public Guid? LootGroupId { get; init; }
}

// QuestDrops are the quest drops that the corpse keeps for its owner, in corpse order.
public sealed record PersistentMobCorpseResponse(
    Guid OperationId,
    DurableCorpseResponse Corpse)
{
    public IReadOnlyList<SimulationQuestDrop>? QuestDrops { get; init; }
}

public sealed record SimulationMobLootGrantRequest(
    Guid GrantId,
    Guid AccountId,
    Guid CharacterId,
    long ExpectedCharacterRevision,
    string WorkerId,
    string WorkerRuntimeId,
    string ShardId,
    string SessionToken,
    Guid SourceCorpseId,
    string SourceActorDefinitionId,
    string DefinitionId,
    int Quantity,
    Guid DestinationContainerId,
    long ExpectedDestinationContainerRevision,
    int DestinationSlotIndex,
    string? EquipmentSlotId = null,
    Guid? TargetItemInstanceId = null,
    long? ExpectedTargetItemRevision = null,
    string? QuestId = null);

// The quest drops that a dying Mob rolled for the owner of a live corpse.
public sealed record SimulationQuestDropRequest(
    Guid AccountId,
    Guid CharacterId,
    string WorkerId,
    string WorkerRuntimeId,
    string ShardId,
    string SessionToken,
    string QuestCatalogRevision,
    string SourceActorDefinitionId,
    IReadOnlyList<SimulationQuestDrop> Drops);

public sealed record SimulationQuestDrop(string QuestId, string DefinitionId, int Quantity);

// The drops that the owner's quests still need, each at most what they need, in request order;
// a drop that no quest needs is left out.
public sealed record SimulationQuestDropResponse(IReadOnlyList<SimulationQuestDrop> Drops);

// Loot all on a live Mob corpse: every loot entry still in the corpse, in its slot order.
public sealed record SimulationMobLootAllRequest(
    Guid OperationId,
    Guid AccountId,
    Guid CharacterId,
    long ExpectedCharacterRevision,
    string WorkerId,
    string WorkerRuntimeId,
    string ShardId,
    string SessionToken,
    Guid SourceCorpseId,
    string SourceActorDefinitionId,
    IReadOnlyList<MobCorpseLootEntryRequest> Loot);

// The committed transaction and the grants that left the corpse, including any that an earlier
// operation had already granted.
public sealed record SimulationMobLootAllResponse(
    SimulationItemTransactionResponse Transaction,
    IReadOnlyList<Guid> GrantedGrantIds);

public sealed record SimulationItemTransactionResponse(
    Guid OperationId,
    string OperationKind,
    bool Succeeded,
    SimulationItemTransactionError? Error,
    IReadOnlyList<SimulationItemCharacterRevision> CharacterRevisions,
    IReadOnlyList<SimulationItemContainerRevision> ContainerRevisions,
    IReadOnlyList<SimulationItemInstanceRevision> ItemRevisions,
    IReadOnlyList<Guid> RecoveryDeliveryIds,
    SimulationCharacterState? CharacterState = null,
    IReadOnlyList<SimulationItemChange>? ItemChanges = null,
    SimulationQuestLogChange? QuestLog = null,
    SimulationProgressionChange? Progression = null);

// The character's progression after a committed transaction that granted experience or set its
// level, with the experience that counted and the levels it gained, which a set level may make
// negative. HighestMobLevelWithoutExperience is int.MaxValue at the highest level, where no Mob
// gives any. A transaction without one has no progression key.
public sealed record SimulationProgressionChange(
    Guid CharacterId,
    int Level,
    long Experience,
    long ExperienceToNextLevel,
    int HighestMobLevelWithoutExperience,
    long ExperienceGained,
    int LevelsGained);

// The quests a committed transaction changed, as the quest log holds them after it, with the
// quest log revision after it. A quest without a step is no longer active.
public sealed record SimulationQuestLogChange(
    Guid CharacterId,
    long Revision,
    IReadOnlyList<SimulationQuestChange> Quests);

public sealed record SimulationQuestChange(
    string QuestId,
    string? StepId,
    IReadOnlyList<SimulationQuestObjectiveProgress> Objectives,
    int CompletionCount);

public sealed record SimulationQuestObjectiveProgress(string ObjectiveId, int Progress);

// A quest action of a live character on GameService's quest route, which answers like the
// item route. QuestNpcActorId is the actor definition of the NPC whose quests capability the
// worker validated; abandoning needs none, and a Mob kill credit names the Mob with its level and
// experience percent instead. The Admin menu's progression tools name a Level or an Experience.
// Every quest request names the revision of the quest catalog the worker runs, which GameService
// refuses with simulation_worker_quest_catalog_mismatch when it runs another.
public sealed record SimulationQuestOperationRequest(
    Guid OperationId,
    Guid AccountId,
    Guid CharacterId,
    string WorkerId,
    string WorkerRuntimeId,
    string ShardId,
    string SessionToken,
    string QuestCatalogRevision,
    string OperationKind,
    string? QuestId,
    string? QuestNpcActorId = null,
    string? ObjectiveId = null,
    string? RewardChoiceDefinitionId = null,
    string? MobActorId = null,
    IReadOnlyList<string>? MobTags = null,
    int? MobLevel = null,
    int? MobExperiencePercent = null,
    int? Level = null,
    long? Experience = null,
    long? Currency = null,
    int CreditedPlayers = 1,
    int MobGold = 0);

public sealed record SimulationQuestLogRequest(
    Guid AccountId,
    Guid CharacterId,
    string WorkerId,
    string WorkerRuntimeId,
    string ShardId,
    string SessionToken,
    string QuestCatalogRevision);

// A joining character's quest log with the revision of the quest catalog GameService runs.
public sealed record SimulationQuestLogResponse(
    Guid CharacterId,
    string QuestCatalogRevision,
    long QuestLogRevision,
    IReadOnlyList<SimulationActiveQuest> ActiveQuests,
    IReadOnlyList<SimulationCompletedQuest> CompletedQuests);

public sealed record SimulationActiveQuest(
    string QuestId,
    string StepId,
    DateTime AcceptedAt,
    IReadOnlyList<SimulationQuestObjectiveProgress> Objectives);

public sealed record SimulationCompletedQuest(
    string QuestId,
    int CompletionCount,
    DateTime LastCompletedAt);

// The final state of one item a transaction changed. GameService leaves the list out when
// the transaction changed too many items, and a removed item has no definition. A Bag in
// the Bag slot names its contents container.
public sealed record SimulationItemChange(
    Guid ItemInstanceId,
    bool Removed,
    string? DefinitionId,
    int Quantity,
    long Revision,
    Guid? ContainerId,
    int? ContainerSlotIndex,
    Guid? EquippedCharacterId,
    string? EquipmentSlotId,
    IReadOnlyList<SimulationItemPolicySummary>? Policies,
    Guid? BagContentsContainerId = null,
    long? BagContentsRevision = null);

public sealed record SimulationItemPolicySummary(
    string PolicyKind,
    string Status,
    string ProtectionSource);

public sealed record SimulationItemTransactionError(string Code, string Message);

// One batch of shots from the equipped ammunition stack. The operation id is the batch
// id, so a retry replays the stored result instead of consuming twice.
public sealed record SimulationAmmunitionConsumptionRequest(
    Guid OperationId,
    Guid AccountId,
    Guid CharacterId,
    string WorkerId,
    string WorkerRuntimeId,
    string ShardId,
    string SessionToken,
    long ExpectedCharacterRevision,
    Guid ItemInstanceId,
    long ExpectedItemRevision,
    int Quantity);

// Currency is the balance after the commit, or null in a result stored before it existed.
public sealed record SimulationItemCharacterRevision(
    Guid CharacterId,
    long Revision,
    long CarriedWeight,
    long CarryCapacity,
    long? Currency = null);

public sealed record SimulationItemContainerRevision(Guid ContainerId, long Revision);

public sealed record SimulationItemInstanceRevision(Guid ItemInstanceId, long Revision);

public sealed record SimulationWorkerHeartbeatResponse(
    string WorkerId,
    string RuntimeId,
    string FleetId,
    string NodeId,
    string ShardId,
    string WorldId,
    string RuleSet,
    string Host,
    int UdpPort,
    int MaxConnections,
    int ActiveConnections,
    int ProtocolVersion,
    string SimulationRevision,
    string CollisionRevision,
    string ItemCatalogRevision,
    string QuestCatalogRevision,
    string AbilityCatalogRevision,
    DateTime LastHeartbeatAt,
    DateTime OnlineUntil,
    // How long the one lease that all the runtime's simulation sessions live on lasts from this
    // heartbeat, which renewed it.
    int SessionLeaseSeconds,
    // Which lease that is. A lease that ran out is never renewed: GameService released its
    // sessions and granted the next epoch, so every session of an earlier epoch is over.
    long SessionLeaseEpoch)
{
    // What changed for the runtime's sessions and the worker has not confirmed, the oldest first.
    public IReadOnlyList<SimulationSessionChange> SessionChanges { get; init; } = [];

    // The open operator orders for characters that the runtime simulates, the oldest first. A
    // GameService from before them sends none.
    public IReadOnlyList<SimulationCharacterOrder> CharacterOrders { get; init; } = [];
}

public sealed record SimulationWorkerHeartbeatRequest(
    string FleetId,
    string NodeId,
    string ShardId,
    string WorldId,
    string RuntimeId,
    DateTime StartedAt,
    string Host,
    int UdpPort,
    int MaxConnections,
    int ActiveConnections,
    int ProtocolVersion,
    string SimulationRevision,
    string CollisionRevision,
    string ItemCatalogRevision,
    string QuestCatalogRevision,
    string AbilityCatalogRevision,
    // ServiceContract.Version of the worker; GameService refuses a heartbeat of another version.
    int ServiceContractVersion,
    int? CompatibleProtocolVersion = null)
{
    // The session changes of earlier answers that the worker applied.
    public IReadOnlyList<SimulationSessionChangeConfirmation>? ConfirmedSessionChanges { get; init; }
}

public sealed record SimulationWorkerOfflineRequest(string RuntimeId);

public sealed record SimulationWorkerOfflineResponse(
    string WorkerId,
    string RuntimeId,
    DateTime OfflineAt);

public sealed record CorpseRestoreResponse(
    DateTime DatabaseTime,
    IReadOnlyList<DurableCorpseResponse> Corpses);

public sealed record DurableCorpseResponse(
    Guid CorpseId,
    Guid? SourceCharacterId,
    string? SourceCharacterName,
    string ShardId,
    double PositionX,
    double PositionY,
    double PositionZ,
    double RotationX,
    double RotationY,
    double RotationZ,
    double RotationW,
    string PresentationKey,
    long Revision,
    DateTime CreatedAt,
    DateTime ExpiresAt,
    bool IsEmpty,
    IReadOnlyList<CorpseSectionResponse> Sections)
{
    // The actor definition of the Mob that left the corpse; null for a character's corpse,
    // which has SourceCharacterName instead.
    public string? SourceActorDefinitionId { get; init; }

    // How a player corpse looks; null for a Mob corpse.
    public CorpseLookResponse? Look { get; init; }

    // The character that alone may loot a Mob's corpse, or null when everyone may.
    public Guid? OwnerCharacterId { get; init; }

    // The corpses of one Mob death share it; null for every other corpse.
    public Guid? LootGroupId { get; init; }
}

// The dead character's body model, look, and headwear, and the items still in the corpse's
// equipment section, which the corpse wears until someone loots them.
public sealed record CorpseLookResponse(
    string BodyModel,
    IReadOnlyList<SimulationAppearanceChoice> Choices,
    IReadOnlyList<CorpseLookEquipmentResponse> Equipment,
    bool HeadwearLowered);

public sealed record CorpseLookEquipmentResponse(string EquipmentSlotId, string DefinitionId);

public sealed record CorpseSectionResponse(
    string SectionKind,
    Guid ContainerId,
    long ContainerRevision,
    int ItemCount);

public sealed record SimulationCorpseOpenRequest(
    Guid AccountId,
    Guid CharacterId,
    string WorkerId,
    string WorkerRuntimeId,
    string ShardId,
    string SessionToken);

public sealed record SimulationCorpseMutationRequest(
    Guid OperationId,
    Guid AccountId,
    Guid CharacterId,
    string WorkerId,
    string WorkerRuntimeId,
    string ShardId,
    string SessionToken,
    string OperationKind,
    long ExpectedCorpseRevision,
    Guid? ItemInstanceId = null,
    long? ExpectedItemRevision = null,
    int? Quantity = null,
    Guid? DestinationContainerId = null,
    long? ExpectedDestinationContainerRevision = null,
    int? DestinationSlotIndex = null,
    Guid? TargetItemInstanceId = null,
    long? ExpectedTargetItemRevision = null,
    Guid? CorpseBagContentsContainerId = null,
    long? ExpectedCorpseBagContentsRevision = null,
    Guid? PlayerBagItemInstanceId = null,
    long? ExpectedPlayerBagRevision = null,
    Guid? PlayerBagContentsContainerId = null,
    long? ExpectedPlayerBagContentsRevision = null,
    string? EquipmentSlotId = null);

public sealed record CorpseMutationResponse(
    SimulationItemTransactionResponse Transaction,
    CorpseViewSnapshotResponse? Corpse,
    SimulationCharacterState? CharacterState = null);

public sealed record CorpseViewSnapshotResponse(
    Guid CorpseId,
    Guid? SourceCharacterId,
    string? SourceCharacterName,
    string ShardId,
    double PositionX,
    double PositionY,
    double PositionZ,
    string PresentationKey,
    long Revision,
    DateTime CreatedAt,
    DateTime ExpiresAt,
    IReadOnlyList<CorpseViewSectionResponse> Sections,
    IReadOnlyList<CorpsePresentationSnapshotResponse> PresentationSnapshots)
{
    // The actor definition of the Mob that left the corpse; null for a character's corpse,
    // which has SourceCharacterName instead.
    public string? SourceActorDefinitionId { get; init; }

    // The character that alone may loot a Mob's corpse, or null when everyone may.
    public Guid? OwnerCharacterId { get; init; }

    // The corpses of one Mob death share it; null for every other corpse.
    public Guid? LootGroupId { get; init; }
}

public sealed record CorpseViewSectionResponse(
    string SectionKind,
    Guid ContainerId,
    string ContainerType,
    long ContainerRevision,
    int SlotCapacity,
    IReadOnlyList<CorpseViewSlotResponse> Slots);

public sealed record CorpseViewSlotResponse(
    int SlotIndex,
    string SlotKind,
    IReadOnlyList<string> AcceptedTags,
    CorpseViewItemResponse? Item,
    string EquipmentSlotId = "");

public sealed record CorpseViewItemResponse(
    Guid ItemInstanceId,
    string DefinitionId,
    int Quantity,
    long Revision,
    Guid? BagContentsContainerId,
    long? BagContentsRevision);

public sealed record CorpsePresentationSnapshotResponse(
    string SnapshotKind,
    int SortOrder,
    string? DefinitionId,
    string? EquipmentSlotId,
    string? PolicyKind,
    string PresentationPayload);

public sealed record GameServiceProblemDetails(string? Code, string? Detail, string? Message);

public sealed record GameServiceResult<T>(T? Value, SimulationWorkerErrorResponse? Error, int StatusCode)
{
    public bool Succeeded => Error is null;

    // Set when the call failed for a reason of the channel and not by a refusal of GameService's
    // own; one of the reasons of GameServiceCallMetrics, which counts it.
    public string? FailureReason { get; init; }

    public static GameServiceResult<T> Success(T value)
    {
        return new GameServiceResult<T>(value, null, (int)HttpStatusCode.OK);
    }

    public static GameServiceResult<T> Failure(int statusCode, string code, string message)
    {
        return new GameServiceResult<T>(
            default,
            new SimulationWorkerErrorResponse(code, message),
            statusCode);
    }
}

public sealed record SimulationWorkerErrorResponse(string Code, string Message);
