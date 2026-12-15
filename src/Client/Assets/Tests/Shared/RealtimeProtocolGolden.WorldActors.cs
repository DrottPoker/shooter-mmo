#nullable disable
using System;
using System.Linq;
using Mmorpg.GameProtocol;

namespace Mmorpg.SharedTests
{
    // World actor presence and NPC interaction.
    public static partial class RealtimeProtocolGolden
    {
        private const ulong ActorEntityId = 0x2122232425262728;

        private static void RegisterWorldActors(Registry r)
        {
            const RealtimeMessageType spawn = RealtimeMessageType.WorldActorSpawn;
            const RealtimeMessageType state = RealtimeMessageType.WorldActorState;
            const RealtimeMessageType despawn = RealtimeMessageType.WorldActorDespawn;
            const RealtimeMessageType opened = RealtimeMessageType.WorldInteractionOpened;
            const RealtimeMessageType result = RealtimeMessageType.WorldInteractionResult;
            const RealtimeMessageType closed = RealtimeMessageType.WorldInteractionClosed;

            r.Vector("WorldActors/WorldActorSpawn/npc", spawn, () => RealtimeProtocol.EncodeWorldActorSpawn(WorldActorSpawnModel()));
            r.Vector(
                "WorldActors/WorldActorSpawn/mob",
                spawn,
                () => RealtimeProtocol.EncodeWorldActorSpawn(WorldActorSpawnModel(
                    kind: RealtimeWorldActorKind.Mob,
                    disposition: RealtimeWorldActorDisposition.Hostile,
                    level: 10_000,
                    aggression: RealtimeWorldActorAggression.Aggressive,
                    stateRevision: long.MaxValue,
                    isActive: false,
                    activityTier: RealtimeWorldActorActivityTier.Active,
                    menuOptions: new RealtimeWorldActorMenuOption[0])));
            r.Vector(
                "WorldActors/WorldActorSpawn/defensive mob",
                spawn,
                () => RealtimeProtocol.EncodeWorldActorSpawn(WorldActorSpawnModel(
                    kind: RealtimeWorldActorKind.Mob,
                    disposition: RealtimeWorldActorDisposition.Neutral,
                    level: 1,
                    aggression: RealtimeWorldActorAggression.Defensive,
                    menuOptions: new RealtimeWorldActorMenuOption[0])));
            r.Vector(
                "WorldActors/WorldActorSpawn/passive mob",
                spawn,
                () => RealtimeProtocol.EncodeWorldActorSpawn(WorldActorSpawnModel(
                    kind: RealtimeWorldActorKind.Mob,
                    disposition: RealtimeWorldActorDisposition.Neutral,
                    level: 1,
                    aggression: RealtimeWorldActorAggression.Passive,
                    menuOptions: new RealtimeWorldActorMenuOption[0])));
            r.Vector(
                "WorldActors/WorldActorSpawn/walking mob",
                spawn,
                () => RealtimeProtocol.EncodeWorldActorSpawn(WorldActorSpawnModel(
                    kind: RealtimeWorldActorKind.Mob,
                    disposition: RealtimeWorldActorDisposition.Hostile,
                    level: 2,
                    aggression: RealtimeWorldActorAggression.Aggressive,
                    activityTier: RealtimeWorldActorActivityTier.Active,
                    poseTick: 0x01020304,
                    isMoving: true,
                    menuOptions: new RealtimeWorldActorMenuOption[0])));
            r.Vector(
                "WorldActors/WorldActorState/typical",
                state,
                () => RealtimeProtocol.EncodeWorldActorState(new RealtimeWorldActorState(
                    entityId: ActorEntityId,
                    stateRevision: 3,
                    interactionRevision: 4,
                    isActive: true,
                    positionX: 10.5f,
                    positionY: 0.25f,
                    positionZ: -20.75f,
                    yawDegrees: 90f,
                    activityTier: RealtimeWorldActorActivityTier.EventDriven)));
            r.Vector(
                "WorldActors/WorldActorState/dormant",
                state,
                () => RealtimeProtocol.EncodeWorldActorState(new RealtimeWorldActorState(
                    entityId: 1,
                    stateRevision: long.MaxValue,
                    interactionRevision: 1,
                    isActive: false,
                    positionX: -0f,
                    positionY: float.MaxValue,
                    positionZ: float.Epsilon,
                    yawDegrees: -180f,
                    activityTier: RealtimeWorldActorActivityTier.Dormant)));
            r.Vector(
                "WorldActors/WorldActorDespawn/typical",
                despawn,
                () => RealtimeProtocol.EncodeWorldActorDespawn(new RealtimeWorldActorDespawn(
                    entityId: ActorEntityId,
                    runtimeActorId: G(6),
                    reason: "despawned")));

            RegisterWorldInteractionIntentVectors(r);

            r.Vector(
                "WorldActors/WorldInteractionOpened/no capabilities",
                opened,
                () => RealtimeProtocol.EncodeWorldInteractionOpened(OpenedModel(Array.Empty<RealtimeWorldActorCapability>())));
            r.Vector(
                "WorldActors/WorldInteractionOpened/three capabilities",
                opened,
                () => RealtimeProtocol.EncodeWorldInteractionOpened(OpenedModel(new[]
                {
                    new RealtimeWorldActorCapability("dialogue.greeting", RealtimeWorldActorCapabilityKind.Dialogue, string.Empty, true, 2),
                    new RealtimeWorldActorCapability("insurance.basic", RealtimeWorldActorCapabilityKind.Insurance, null, false, 3),
                    new RealtimeWorldActorCapability("vendor.trade", RealtimeWorldActorCapabilityKind.Vendor, "vendor.general_store", true, long.MaxValue)
                })));
            r.Vector(
                "WorldActors/WorldInteractionOpened/sixteen capabilities",
                opened,
                () => RealtimeProtocol.EncodeWorldInteractionOpened(OpenedModel(Enumerable.Range(0, 16)
                    .Select(index => new RealtimeWorldActorCapability(
                        "capability." + index.ToString("00"),
                        CapabilityKinds[index % CapabilityKinds.Length],
                        index % 3 == 0 ? "profile." + index.ToString("00") : string.Empty,
                        index % 2 == 0,
                        1 + index))
                    .ToArray())));
            r.Vector(
                "WorldActors/WorldInteractionResult/close succeeded",
                result,
                () => RealtimeProtocol.EncodeWorldInteractionResult(new RealtimeWorldInteractionResult(
                    operationId: G(7),
                    interactionSessionId: G(9),
                    operationKind: RealtimeWorldInteractionOperationKind.Close,
                    succeeded: true,
                    targetRevision: 4,
                    error: null,
                    noticeCode: "interaction_opened",
                    arguments: new[]
                    {
                        RealtimeMessageArgument.TextKey("capability", "actor/npc.smed/capability/smith.trade/name")
                    },
                    itemStateRevision: 0)));
            r.Vector(
                "WorldActors/WorldInteractionResult/capability succeeded",
                result,
                () => RealtimeProtocol.EncodeWorldInteractionResult(new RealtimeWorldInteractionResult(
                    operationId: G(7),
                    interactionSessionId: G(9),
                    operationKind: RealtimeWorldInteractionOperationKind.CapabilityAction,
                    succeeded: true,
                    targetRevision: long.MaxValue,
                    error: null,
                    noticeCode: "",
                    arguments: null,
                    itemStateRevision: 77)));
            r.Vector(
                "WorldActors/WorldInteractionResult/open failed",
                result,
                () => RealtimeProtocol.EncodeWorldInteractionResult(new RealtimeWorldInteractionResult(
                    operationId: G(7),
                    interactionSessionId: Guid.Empty,
                    operationKind: RealtimeWorldInteractionOperationKind.Open,
                    succeeded: false,
                    targetRevision: 0,
                    error: new RealtimeError("interaction_out_of_range", "Move closer to talk."),
                    noticeCode: "",
                    arguments: null,
                    itemStateRevision: 0)));
            r.Vector(
                "WorldActors/WorldInteractionResult/capability failed with arguments",
                result,
                () => RealtimeProtocol.EncodeWorldInteractionResult(new RealtimeWorldInteractionResult(
                    operationId: G(7),
                    interactionSessionId: G(9),
                    operationKind: RealtimeWorldInteractionOperationKind.CapabilityAction,
                    succeeded: false,
                    targetRevision: 4,
                    error: new RealtimeError("gathering_tool_required", "A tool of the kind 'pickaxe' is required."),
                    noticeCode: null,
                    arguments: new[]
                    {
                        RealtimeMessageArgument.TextKey("toolKind", "tool-kind/pickaxe/name"),
                        RealtimeMessageArgument.Text("level", "12 ✓")
                    },
                    itemStateRevision: 12)));
            r.Vector(
                "WorldActors/WorldInteractionClosed/typical",
                closed,
                () => RealtimeProtocol.EncodeWorldInteractionClosed(new RealtimeWorldInteractionClosed(
                    interactionSessionId: G(9),
                    targetKind: RealtimeWorldInteractionTargetKind.Corpse,
                    targetEntityId: ActorEntityId,
                    targetRuntimeId: G(6),
                    code: "target_despawned",
                    message: "The target is gone.")));

            RegisterGatheringStateVectors(r);
            RegisterWorldActorPresenceCases(r);
            RegisterWorldInteractionIntentCases(r);
            RegisterWorldInteractionResponseCases(r);
            RegisterGatheringStateCases(r);
        }

        private static void RegisterWorldInteractionIntentVectors(Registry r)
        {
            const RealtimeMessageType intent = RealtimeMessageType.WorldInteractionIntent;
            const RealtimeWorldInteractionTargetKind actor = RealtimeWorldInteractionTargetKind.WorldActor;

            r.Vector(
                "WorldActors/WorldInteractionIntent/open actor",
                intent,
                () => RealtimeProtocol.EncodeWorldInteractionIntent(
                    RealtimeWorldInteractionIntent.CreateOpen(G(7), G(8), actor, ActorEntityId, G(6), 4)));
            r.Vector(
                "WorldActors/WorldInteractionIntent/open corpse",
                intent,
                () => RealtimeProtocol.EncodeWorldInteractionIntent(RealtimeWorldInteractionIntent.CreateOpen(
                    G(7),
                    G(8),
                    RealtimeWorldInteractionTargetKind.Corpse,
                    ulong.MaxValue,
                    G(6),
                    long.MaxValue)));
            r.Vector(
                "WorldActors/WorldInteractionIntent/close",
                intent,
                () => RealtimeProtocol.EncodeWorldInteractionIntent(
                    RealtimeWorldInteractionIntent.CreateClose(G(7), G(8), G(9), actor, ActorEntityId, G(6), 4)));
            r.Vector(
                "WorldActors/WorldInteractionIntent/dialogue",
                intent,
                () => RealtimeProtocol.EncodeWorldInteractionIntent(RealtimeWorldInteractionIntent.CreateCapabilityAction(
                    G(7),
                    G(8),
                    G(9),
                    actor,
                    ActorEntityId,
                    G(6),
                    4,
                    "dialogue.greeting",
                    RealtimeWorldActorCapabilityKind.Dialogue,
                    2)));
            foreach (var lifecycle in new[]
                {
                    RealtimeCapabilityActionKind.ApplyInsurance,
                    RealtimeCapabilityActionKind.RemoveInsurance
                })
            {
                r.Vector(
                    "WorldActors/WorldInteractionIntent/" + lifecycle,
                    intent,
                    () => RealtimeProtocol.EncodeWorldInteractionIntent(RealtimeWorldInteractionIntent.CreateCapabilityAction(
                        G(7),
                        G(8),
                        G(9),
                        actor,
                        ActorEntityId,
                        G(6),
                        4,
                        "insurance.basic",
                        RealtimeWorldActorCapabilityKind.Insurance,
                        3,
                        lifecycle,
                        11,
                        G(2),
                        6)));
            }

            foreach (var quest in new[]
                {
                    (RealtimeCapabilityActionKind.AcceptQuest, "", ""),
                    (RealtimeCapabilityActionKind.RegrantQuestItems, "", ""),
                    (RealtimeCapabilityActionKind.TalkToQuestNpc, "report", ""),
                    (RealtimeCapabilityActionKind.DeliverQuestItems, "letter", ""),
                    (RealtimeCapabilityActionKind.TurnInQuest, "", "clothing.leather_gloves")
                })
            {
                r.Vector(
                    "WorldActors/WorldInteractionIntent/" + quest.Item1,
                    intent,
                    () => RealtimeProtocol.EncodeWorldInteractionIntent(RealtimeWorldInteractionIntent.CreateCapabilityAction(
                        G(7),
                        G(8),
                        G(9),
                        actor,
                        ActorEntityId,
                        G(6),
                        4,
                        "services.quests",
                        RealtimeWorldActorCapabilityKind.Quests,
                        5,
                        quest.Item1,
                        questId: "quest.wolves_at_the_gate",
                        questObjectiveId: quest.Item2,
                        rewardChoiceDefinitionId: quest.Item3)));
            }
            r.Vector(
                "WorldActors/WorldInteractionIntent/VendorPurchase",
                intent,
                () => RealtimeProtocol.EncodeWorldInteractionIntent(RealtimeWorldInteractionIntent.CreateCapabilityAction(
                    G(7),
                    G(8),
                    G(9),
                    actor,
                    ActorEntityId,
                    G(6),
                    4,
                    "vendor.trade",
                    RealtimeWorldActorCapabilityKind.Vendor,
                    6,
                    RealtimeCapabilityActionKind.VendorPurchase,
                    12,
                    offerDefinitionId: "potion.minor_healing",
                    quantity: 3,
                    expectedPrice: 75)));
            r.Vector(
                "WorldActors/WorldInteractionIntent/VendorSale",
                intent,
                () => RealtimeProtocol.EncodeWorldInteractionIntent(RealtimeWorldInteractionIntent.CreateCapabilityAction(
                    G(7),
                    G(8),
                    G(9),
                    actor,
                    ActorEntityId,
                    G(6),
                    4,
                    "vendor.trade",
                    RealtimeWorldActorCapabilityKind.Vendor,
                    6,
                    RealtimeCapabilityActionKind.VendorSale,
                    12,
                    G(2),
                    7,
                    quantity: 100,
                    expectedPrice: long.MaxValue)));
            r.Vector(
                "WorldActors/WorldInteractionIntent/StartGathering",
                intent,
                () => RealtimeProtocol.EncodeWorldInteractionIntent(RealtimeWorldInteractionIntent.CreateCapabilityAction(
                    G(7),
                    G(8),
                    G(9),
                    actor,
                    ActorEntityId,
                    G(6),
                    4,
                    "resource.mine",
                    RealtimeWorldActorCapabilityKind.Gathering,
                    2,
                    RealtimeCapabilityActionKind.StartGathering)));
        }

        private static void RegisterGatheringStateVectors(Registry r)
        {
            const RealtimeMessageType gathering = RealtimeMessageType.GatheringState;
            r.Vector(
                "WorldActors/GatheringState/started",
                gathering,
                () => RealtimeProtocol.EncodeGatheringState(
                    RealtimeGatheringState.CreateStarted(G(9), ActorEntityId, G(6), 3000)));
            r.Vector(
                "WorldActors/GatheringState/yielded",
                gathering,
                () => RealtimeProtocol.EncodeGatheringState(
                    RealtimeGatheringState.CreateYielded(G(9), ActorEntityId, G(6), 600000, "material.iron_ore", 1, long.MaxValue)));
            r.Vector(
                "WorldActors/GatheringState/stopped",
                gathering,
                () => RealtimeProtocol.EncodeGatheringState(RealtimeGatheringState.CreateStopped(
                    G(9),
                    ActorEntityId,
                    G(6),
                    "resource_node_depleted",
                    "Ådern är tom ✓",
                    RealtimeMessageArgument.None)));
            r.Vector(
                "WorldActors/GatheringState/stopped with an argument",
                gathering,
                () => RealtimeProtocol.EncodeGatheringState(RealtimeGatheringState.CreateStopped(
                    G(9),
                    ActorEntityId,
                    G(6),
                    "gathering_tool_required",
                    "A tool of the kind 'pickaxe' is required.",
                    new[] { RealtimeMessageArgument.TextKey("toolKind", "tool-kind/pickaxe/name") })));
        }

        private static void RegisterWorldActorPresenceCases(Registry r)
        {
            r.Accepts("WorldActors/WorldActorSpawn/baseline", WorldActorSpawnWire());
            r.Rejects("WorldActors/WorldActorSpawn/entity zero", WorldActorSpawnWire(entityId: 0));
            r.Rejects("WorldActors/WorldActorSpawn/empty runtime id", WorldActorSpawnWire(runtimeActorId: Guid.Empty));
            r.Rejects("WorldActors/WorldActorSpawn/whitespace actor definition", WorldActorSpawnWire(actorDefinitionId: " "));
            r.Accepts("WorldActors/WorldActorSpawn/128 character spawn definition", WorldActorSpawnWire(spawnDefinitionId: Repeat("s", 128)));
            r.Rejects("WorldActors/WorldActorSpawn/129 character spawn definition", WorldActorSpawnWire(spawnDefinitionId: Repeat("s", 129)));
            r.Rejects("WorldActors/WorldActorSpawn/kind 0", WorldActorSpawnWire(kind: 0));
            r.Accepts("WorldActors/WorldActorSpawn/resource node", WorldActorSpawnWire(kind: 3));
            r.Rejects("WorldActors/WorldActorSpawn/kind 4", WorldActorSpawnWire(kind: 4));
            r.Rejects("WorldActors/WorldActorSpawn/whitespace faction", WorldActorSpawnWire(factionId: " "));
            r.Rejects("WorldActors/WorldActorSpawn/disposition 0", WorldActorSpawnWire(disposition: 0));
            r.Rejects("WorldActors/WorldActorSpawn/disposition 4", WorldActorSpawnWire(disposition: 4));
            r.Accepts("WorldActors/WorldActorSpawn/level 10000", WorldActorSpawnWire(level: 10_000));
            r.Rejects("WorldActors/WorldActorSpawn/level 10001", WorldActorSpawnWire(level: 10_001));
            r.Accepts("WorldActors/WorldActorSpawn/aggressive", WorldActorSpawnWire(aggression: 1));
            r.Accepts("WorldActors/WorldActorSpawn/defensive", WorldActorSpawnWire(aggression: 2));
            r.Accepts("WorldActors/WorldActorSpawn/passive", WorldActorSpawnWire(aggression: 3));
            r.Rejects("WorldActors/WorldActorSpawn/aggression 4", WorldActorSpawnWire(aggression: 4));
            r.Rejects("WorldActors/WorldActorSpawn/whitespace presentation", WorldActorSpawnWire(presentationArchetypeId: " "));
            r.Rejects("WorldActors/WorldActorSpawn/state revision 0", WorldActorSpawnWire(payload: ActorStatePayloadWire(stateRevision: 0)));
            r.Rejects(
                "WorldActors/WorldActorSpawn/interaction revision 0",
                WorldActorSpawnWire(payload: ActorStatePayloadWire(interactionRevision: 0)));
            r.Rejects("WorldActors/WorldActorSpawn/activity tier 0", WorldActorSpawnWire(payload: ActorStatePayloadWire(activityTier: 0)));
            r.Rejects("WorldActors/WorldActorSpawn/activity tier 4", WorldActorSpawnWire(payload: ActorStatePayloadWire(activityTier: 4)));
            r.Rejects("WorldActors/WorldActorSpawn/NaN position", WorldActorSpawnWire(payload: ActorStatePayloadWire(positionXBits: QuietNaNBits)));
            r.Accepts("WorldActors/WorldActorSpawn/largest pose tick", WorldActorSpawnWire(poseTick: uint.MaxValue));
            r.Accepts("WorldActors/WorldActorSpawn/moving mob", WorldActorSpawnWire(kind: 2, isMoving: 1));
            r.AcceptsAs(
                "WorldActors/WorldActorSpawn/moving byte 2 reads as true",
                WorldActorSpawnWire(kind: 2, isMoving: 2),
                WorldActorSpawnWire(kind: 2, isMoving: 1));
            r.Rejects("WorldActors/WorldActorSpawn/walking npc", WorldActorSpawnWire(isMoving: 1));
            r.Rejects("WorldActors/WorldActorSpawn/walking resource node", WorldActorSpawnWire(kind: 3, isMoving: 1));
            r.Rejects(
                "WorldActors/WorldActorSpawn/walking hidden mob",
                WorldActorSpawnWire(kind: 2, payload: ActorStatePayloadWire(isActive: 0), isMoving: 1));
            r.Rejects("WorldActors/WorldActorSpawn/bounds width 0", WorldActorSpawnWire(boundsSizeX: 0f));
            r.Rejects("WorldActors/WorldActorSpawn/negative bounds height", WorldActorSpawnWire(boundsSizeY: -1f));
            r.Rejects("WorldActors/WorldActorSpawn/NaN bounds depth", WorldActorSpawnWire(boundsSizeZBits: QuietNaNBits));
            r.Rejects("WorldActors/WorldActorSpawn/infinite bounds center", WorldActorSpawnWire(boundsCenterXBits: PositiveInfinityBits));
            r.Accepts("WorldActors/WorldActorSpawn/negative bounds center", WorldActorSpawnWire(boundsCenterX: -500f));
            r.AcceptsAs(
                "WorldActors/WorldActorSpawn/active byte 2 reads as true",
                WorldActorSpawnWire(payload: ActorStatePayloadWire(isActive: 2)),
                WorldActorSpawnWire());
            r.Accepts("WorldActors/WorldActorSpawn/no menu options", WorldActorSpawnWire(menuOptions: new Wire[0]));
            r.Accepts(
                "WorldActors/WorldActorSpawn/16 menu options",
                WorldActorSpawnWire(menuOptions: Enumerable.Range(0, 16).Select(index => MenuOptionWire(capabilityId: "c" + index)).ToArray()));
            r.Rejects(
                "WorldActors/WorldActorSpawn/17 menu options",
                WorldActorSpawnWire(menuOptions: Enumerable.Range(0, 17).Select(index => MenuOptionWire(capabilityId: "c" + index)).ToArray()));
            r.Rejects(
                "WorldActors/WorldActorSpawn/duplicate menu option capability",
                WorldActorSpawnWire(menuOptions: new[] { MenuOptionWire(), MenuOptionWire(kind: 2) }));
            r.Rejects("WorldActors/WorldActorSpawn/whitespace menu option capability", WorldActorSpawnWire(menuOptions: new[] { MenuOptionWire(capabilityId: " ") }));
            r.Rejects("WorldActors/WorldActorSpawn/menu option kind 0", WorldActorSpawnWire(menuOptions: new[] { MenuOptionWire(kind: 0) }));
            r.Accepts("WorldActors/WorldActorSpawn/gathering menu option", WorldActorSpawnWire(menuOptions: new[] { MenuOptionWire(kind: 10) }));
            r.Accepts("WorldActors/WorldActorSpawn/menu option kind 11", WorldActorSpawnWire(menuOptions: new[] { MenuOptionWire(kind: 11) }));
            r.Rejects("WorldActors/WorldActorSpawn/menu option kind 12", WorldActorSpawnWire(menuOptions: new[] { MenuOptionWire(kind: 12) }));
            r.Rejects("WorldActors/WorldActorSpawn/menu option retired kind 3", WorldActorSpawnWire(menuOptions: new[] { MenuOptionWire(kind: 3) }));
            r.Rejects("WorldActors/WorldActorSpawn/menu option retired kind 4", WorldActorSpawnWire(menuOptions: new[] { MenuOptionWire(kind: 4) }));

            r.Accepts("WorldActors/WorldActorState/baseline", WorldActorStateWire());
            r.Rejects("WorldActors/WorldActorState/entity zero", WorldActorStateWire(entityId: 0));
            r.Rejects("WorldActors/WorldActorState/state revision 0", WorldActorStateWire(payload: ActorStatePayloadWire(stateRevision: 0)));
            r.Rejects(
                "WorldActors/WorldActorState/negative interaction revision",
                WorldActorStateWire(payload: ActorStatePayloadWire(interactionRevision: -1)));
            r.Rejects("WorldActors/WorldActorState/activity tier 0", WorldActorStateWire(payload: ActorStatePayloadWire(activityTier: 0)));
            r.Accepts("WorldActors/WorldActorState/dormant", WorldActorStateWire(payload: ActorStatePayloadWire(activityTier: 2)));
            r.Rejects(
                "WorldActors/WorldActorState/infinite position",
                WorldActorStateWire(payload: ActorStatePayloadWire(positionXBits: NegativeInfinityBits)));
            r.AcceptsAs(
                "WorldActors/WorldActorState/active byte 9 reads as true",
                WorldActorStateWire(payload: ActorStatePayloadWire(isActive: 9)),
                WorldActorStateWire());

            r.Accepts("WorldActors/WorldActorDespawn/baseline", WorldActorDespawnWire());
            r.Rejects("WorldActors/WorldActorDespawn/entity zero", WorldActorDespawnWire(entityId: 0));
            r.Rejects("WorldActors/WorldActorDespawn/empty runtime id", WorldActorDespawnWire(runtimeActorId: Guid.Empty));
            r.Rejects("WorldActors/WorldActorDespawn/whitespace reason", WorldActorDespawnWire(reason: " "));
            r.Rejects("WorldActors/WorldActorDespawn/empty reason", WorldActorDespawnWire(reason: ""));
            r.Rejects("WorldActors/WorldActorDespawn/65 character reason", WorldActorDespawnWire(reason: Repeat("r", 65)));

            r.RejectsEncode("WorldActors/WorldActorSpawn/null", () => RealtimeProtocol.EncodeWorldActorSpawn(null));
            r.RejectsEncode("WorldActors/WorldActorSpawn/entity zero", () => RealtimeProtocol.EncodeWorldActorSpawn(WorldActorSpawnModel(entityId: 0)));
            r.RejectsEncode(
                "WorldActors/WorldActorSpawn/empty runtime id",
                () => RealtimeProtocol.EncodeWorldActorSpawn(WorldActorSpawnModel(runtimeActorId: Guid.Empty)));
            r.RejectsEncode(
                "WorldActors/WorldActorSpawn/undefined kind",
                () => RealtimeProtocol.EncodeWorldActorSpawn(WorldActorSpawnModel(kind: (RealtimeWorldActorKind)4)));
            r.RejectsEncode(
                "WorldActors/WorldActorSpawn/undefined disposition",
                () => RealtimeProtocol.EncodeWorldActorSpawn(WorldActorSpawnModel(disposition: 0)));
            r.RejectsEncode(
                "WorldActors/WorldActorSpawn/state revision 0",
                () => RealtimeProtocol.EncodeWorldActorSpawn(WorldActorSpawnModel(stateRevision: 0)));
            r.RejectsEncode(
                "WorldActors/WorldActorSpawn/bounds width 0",
                () => RealtimeProtocol.EncodeWorldActorSpawn(WorldActorSpawnModel(boundsSizeX: 0f)));
            r.RejectsEncode(
                "WorldActors/WorldActorSpawn/NaN position",
                () => RealtimeProtocol.EncodeWorldActorSpawn(WorldActorSpawnModel(positionX: float.NaN)));
            r.RejectsEncode(
                "WorldActors/WorldActorSpawn/undefined activity tier",
                () => RealtimeProtocol.EncodeWorldActorSpawn(WorldActorSpawnModel(activityTier: 0)));
            r.RejectsEncode(
                "WorldActors/WorldActorSpawn/walking npc",
                () => RealtimeProtocol.EncodeWorldActorSpawn(WorldActorSpawnModel(isMoving: true)));
            r.RejectsEncode(
                "WorldActors/WorldActorSpawn/walking hidden mob",
                () => RealtimeProtocol.EncodeWorldActorSpawn(WorldActorSpawnModel(
                    kind: RealtimeWorldActorKind.Mob,
                    isActive: false,
                    isMoving: true)));
            r.RejectsEncode("WorldActors/WorldActorState/null", () => RealtimeProtocol.EncodeWorldActorState(null));
            r.RejectsEncode(
                "WorldActors/WorldActorState/interaction revision 0",
                () => RealtimeProtocol.EncodeWorldActorState(new RealtimeWorldActorState(
                    1,
                    1,
                    0,
                    true,
                    0f,
                    0f,
                    0f,
                    0f,
                    RealtimeWorldActorActivityTier.Active)));
            r.RejectsEncode(
                "WorldActors/WorldActorState/undefined activity tier",
                () => RealtimeProtocol.EncodeWorldActorState(new RealtimeWorldActorState(1, 1, 1, true, 0f, 0f, 0f, 0f, 0)));
            r.RejectsEncode("WorldActors/WorldActorDespawn/null", () => RealtimeProtocol.EncodeWorldActorDespawn(null));
            r.RejectsEncode(
                "WorldActors/WorldActorDespawn/empty runtime id",
                () => RealtimeProtocol.EncodeWorldActorDespawn(new RealtimeWorldActorDespawn(1, Guid.Empty, "reason")));
            r.RejectsEncode(
                "WorldActors/WorldActorDespawn/whitespace reason",
                () => RealtimeProtocol.EncodeWorldActorDespawn(new RealtimeWorldActorDespawn(1, G(6), " ")));
        }

        private static void RegisterWorldInteractionIntentCases(Registry r)
        {
            const byte open = 1;
            const byte close = 2;
            const byte action = 3;

            r.Accepts("WorldActors/WorldInteractionIntent/open baseline", InteractionIntentWire(open));
            r.Accepts("WorldActors/WorldInteractionIntent/open corpse", InteractionIntentWire(open, targetKind: 2));
            r.AcceptsAs(
                "WorldActors/WorldInteractionIntent/open ignores the interaction session",
                InteractionIntentWire(open, interactionSessionId: G(9)),
                InteractionIntentWire(open));
            r.Rejects(
                "WorldActors/WorldInteractionIntent/open with a capability payload",
                InteractionIntentWire(open, capability: CapabilityPayloadWire()));
            r.Rejects("WorldActors/WorldInteractionIntent/empty operation id", InteractionIntentWire(open, operationId: Guid.Empty));
            r.Rejects("WorldActors/WorldInteractionIntent/empty simulation session", InteractionIntentWire(open, simulationSessionId: Guid.Empty));
            r.Rejects("WorldActors/WorldInteractionIntent/target kind 0", InteractionIntentWire(open, targetKind: 0));
            r.Rejects("WorldActors/WorldInteractionIntent/target kind 3", InteractionIntentWire(open, targetKind: 3));
            r.Rejects("WorldActors/WorldInteractionIntent/target entity zero", InteractionIntentWire(open, targetEntityId: 0));
            r.Rejects("WorldActors/WorldInteractionIntent/empty target runtime id", InteractionIntentWire(open, targetRuntimeId: Guid.Empty));
            r.Rejects("WorldActors/WorldInteractionIntent/target revision 0", InteractionIntentWire(open, expectedTargetRevision: 0));
            r.Rejects("WorldActors/WorldInteractionIntent/operation kind 0", InteractionIntentWire(0, interactionSessionId: G(9)));
            r.Rejects("WorldActors/WorldInteractionIntent/operation kind 4", InteractionIntentWire(4, interactionSessionId: G(9)));

            r.Accepts("WorldActors/WorldInteractionIntent/close baseline", InteractionIntentWire(close, interactionSessionId: G(9)));
            r.Rejects("WorldActors/WorldInteractionIntent/close without session", InteractionIntentWire(close));

            Wire ActionWire(Wire capability, Guid? interactionSessionId = null)
            {
                return InteractionIntentWire(action, interactionSessionId: interactionSessionId ?? G(9), capability: capability);
            }

            r.Accepts("WorldActors/WorldInteractionIntent/action baseline", ActionWire(CapabilityPayloadWire()));
            r.Rejects("WorldActors/WorldInteractionIntent/action without session", ActionWire(CapabilityPayloadWire(), Guid.Empty));
            r.Rejects("WorldActors/WorldInteractionIntent/action without payload", InteractionIntentWire(action, interactionSessionId: G(9)));
            r.Rejects("WorldActors/WorldInteractionIntent/action whitespace capability", ActionWire(CapabilityPayloadWire(capabilityId: " ")));
            r.Rejects("WorldActors/WorldInteractionIntent/action empty capability", ActionWire(CapabilityPayloadWire(capabilityId: "")));
            r.Accepts("WorldActors/WorldInteractionIntent/action 128 character capability", ActionWire(CapabilityPayloadWire(capabilityId: Repeat("c", 128))));
            r.Rejects("WorldActors/WorldInteractionIntent/action 129 character capability", ActionWire(CapabilityPayloadWire(capabilityId: Repeat("c", 129))));
            r.Rejects("WorldActors/WorldInteractionIntent/action capability kind 0", ActionWire(CapabilityPayloadWire(capabilityKind: 0)));
            r.Rejects("WorldActors/WorldInteractionIntent/action capability kind 12", ActionWire(CapabilityPayloadWire(capabilityKind: 12)));
            r.Rejects("WorldActors/WorldInteractionIntent/action retired capability kind 3", ActionWire(CapabilityPayloadWire(capabilityKind: 3)));
            r.Rejects("WorldActors/WorldInteractionIntent/action retired capability kind 4", ActionWire(CapabilityPayloadWire(capabilityKind: 4)));
            r.Rejects("WorldActors/WorldInteractionIntent/action capability revision 0", ActionWire(CapabilityPayloadWire(capabilityRevision: 0)));
            r.Rejects("WorldActors/WorldInteractionIntent/action kind 12", ActionWire(CapabilityPayloadWire(lifecycle: 12)));
            r.Rejects("WorldActors/WorldInteractionIntent/retired action kind 4", ActionWire(CapabilityPayloadWire(lifecycle: 4)));
            r.Rejects("WorldActors/WorldInteractionIntent/no action with quest", ActionWire(CapabilityPayloadWire(quest: "quest.first")));
            r.Rejects("WorldActors/WorldInteractionIntent/no action with objective", ActionWire(CapabilityPayloadWire(objective: "report")));
            r.Rejects(
                "WorldActors/WorldInteractionIntent/no action with reward choice",
                ActionWire(CapabilityPayloadWire(rewardChoice: "clothing.leather_gloves")));
            r.Rejects("WorldActors/WorldInteractionIntent/no action with offer", ActionWire(CapabilityPayloadWire(offer: "potion.minor_healing")));
            r.Rejects("WorldActors/WorldInteractionIntent/no action with quantity", ActionWire(CapabilityPayloadWire(quantity: 1)));
            r.Rejects("WorldActors/WorldInteractionIntent/no action with price", ActionWire(CapabilityPayloadWire(price: 1)));
            r.Rejects("WorldActors/WorldInteractionIntent/no lifecycle with character revision", ActionWire(CapabilityPayloadWire(characterRevision: 1)));
            r.Rejects("WorldActors/WorldInteractionIntent/no lifecycle with item", ActionWire(CapabilityPayloadWire(item: G(2))));
            r.Rejects("WorldActors/WorldInteractionIntent/no lifecycle with destination", ActionWire(CapabilityPayloadWire(destination: G(3))));
            r.Rejects("WorldActors/WorldInteractionIntent/no lifecycle with slot 0", ActionWire(CapabilityPayloadWire(slot: 0)));

            foreach (var lifecycle in new byte[] { 1, 2 })
            {
                var prefix = "WorldActors/WorldInteractionIntent/insurance " + lifecycle + " ";
                Wire Insurance(
                    byte capabilityKind = 6,
                    long characterRevision = 11,
                    Guid? item = null,
                    long itemRevision = 6,
                    Guid? destination = null,
                    int slot = -1)
                {
                    return ActionWire(CapabilityPayloadWire(
                        capabilityId: "insurance.basic",
                        capabilityKind: capabilityKind,
                        capabilityRevision: 3,
                        lifecycle: lifecycle,
                        characterRevision: characterRevision,
                        item: item ?? G(2),
                        itemRevision: itemRevision,
                        destination: destination,
                        slot: slot));
                }

                r.Accepts(prefix + "baseline", Insurance());
                r.Accepts(prefix + "character revision 0", Insurance(characterRevision: 0));
                r.Rejects(prefix + "dialogue capability", Insurance(capabilityKind: 1));
                r.Rejects(prefix + "negative character revision", Insurance(characterRevision: -1));
                r.Rejects(prefix + "without item", Insurance(item: Guid.Empty));
                r.Rejects(prefix + "negative item revision", Insurance(itemRevision: -1));
                r.Rejects(prefix + "with destination", Insurance(destination: G(3)));
                r.Rejects(prefix + "with slot 0", Insurance(slot: 0));
            }

            Wire Quest(
                byte action,
                byte capabilityKind = 11,
                long characterRevision = 0,
                Guid? item = null,
                long itemRevision = 0,
                Guid? destination = null,
                int slot = -1,
                WireText offer = null,
                WireText quest = null,
                WireText objective = null,
                WireText rewardChoice = null)
            {
                return ActionWire(CapabilityPayloadWire(
                    capabilityId: "services.quests",
                    capabilityKind: capabilityKind,
                    capabilityRevision: 5,
                    lifecycle: action,
                    characterRevision: characterRevision,
                    item: item,
                    itemRevision: itemRevision,
                    destination: destination,
                    slot: slot,
                    offer: offer,
                    quest: quest ?? "quest.wolves_at_the_gate",
                    objective: objective,
                    rewardChoice: rewardChoice));
            }

            foreach (var questAction in new byte[] { 3, 8 })
            {
                var prefix = "WorldActors/WorldInteractionIntent/quest action " + questAction + " ";
                r.Accepts(prefix + "baseline", Quest(questAction));
                r.Accepts(prefix + "128 character quest", Quest(questAction, quest: Repeat("q", 128)));
                r.Rejects(prefix + "129 character quest", Quest(questAction, quest: Repeat("q", 129)));
                r.Rejects(prefix + "without quest", Quest(questAction, quest: ""));
                r.Rejects(prefix + "whitespace quest", Quest(questAction, quest: " "));
                r.Rejects(prefix + "with objective", Quest(questAction, objective: "report"));
                r.Rejects(prefix + "with reward choice", Quest(questAction, rewardChoice: "clothing.leather_gloves"));
                r.Rejects(prefix + "at insurance", Quest(questAction, capabilityKind: 6));
                r.Rejects(prefix + "with character revision", Quest(questAction, characterRevision: 1));
                r.Rejects(prefix + "with item", Quest(questAction, item: G(2)));
                r.Rejects(prefix + "with item revision", Quest(questAction, itemRevision: 1));
                r.Rejects(prefix + "with destination", Quest(questAction, destination: G(3)));
                r.Rejects(prefix + "with slot 0", Quest(questAction, slot: 0));
                r.Rejects(prefix + "with offer", Quest(questAction, offer: "potion.minor_healing"));
            }

            foreach (var questAction in new byte[] { 9, 10 })
            {
                var prefix = "WorldActors/WorldInteractionIntent/quest action " + questAction + " ";
                r.Accepts(prefix + "baseline", Quest(questAction, objective: "report"));
                r.Accepts(prefix + "128 character objective", Quest(questAction, objective: Repeat("o", 128)));
                r.Rejects(prefix + "129 character objective", Quest(questAction, objective: Repeat("o", 129)));
                r.Rejects(prefix + "without objective", Quest(questAction));
                r.Rejects(prefix + "whitespace objective", Quest(questAction, objective: " "));
                r.Rejects(prefix + "without quest", Quest(questAction, quest: "", objective: "report"));
                r.Rejects(prefix + "with reward choice", Quest(questAction, objective: "report", rewardChoice: "clothing.leather_gloves"));
                r.Rejects(prefix + "at a vendor", Quest(questAction, capabilityKind: 2, objective: "report"));
            }

            r.Accepts("WorldActors/WorldInteractionIntent/turn in baseline", Quest(11));
            r.Accepts("WorldActors/WorldInteractionIntent/turn in with reward choice", Quest(11, rewardChoice: "clothing.leather_gloves"));
            r.Rejects("WorldActors/WorldInteractionIntent/turn in whitespace reward choice", Quest(11, rewardChoice: " "));
            r.Rejects(
                "WorldActors/WorldInteractionIntent/turn in 129 character reward choice",
                Quest(11, rewardChoice: Repeat("r", 129)));
            r.Rejects("WorldActors/WorldInteractionIntent/turn in with objective", Quest(11, objective: "report"));
            r.Rejects("WorldActors/WorldInteractionIntent/turn in without quest", Quest(11, quest: ""));
            r.Rejects("WorldActors/WorldInteractionIntent/turn in with destination", Quest(11, destination: G(3)));
            r.Rejects(
                "WorldActors/WorldInteractionIntent/insurance with quest",
                ActionWire(CapabilityPayloadWire(
                    capabilityId: "insurance.basic",
                    capabilityKind: 6,
                    capabilityRevision: 3,
                    lifecycle: 1,
                    characterRevision: 11,
                    item: G(2),
                    itemRevision: 6,
                    quest: "quest.first")));

            Wire Vendor(
                byte action,
                byte capabilityKind = 2,
                long characterRevision = 12,
                Guid? item = null,
                long itemRevision = 0,
                Guid? destination = null,
                WireText offer = null,
                int quantity = 3,
                long price = 75)
            {
                return ActionWire(CapabilityPayloadWire(
                    capabilityId: "vendor.trade",
                    capabilityKind: capabilityKind,
                    capabilityRevision: 6,
                    lifecycle: action,
                    characterRevision: characterRevision,
                    item: item,
                    itemRevision: itemRevision,
                    destination: destination,
                    offer: offer,
                    quantity: quantity,
                    price: price));
            }

            r.Accepts("WorldActors/WorldInteractionIntent/purchase baseline", Vendor(5, offer: "potion.minor_healing"));
            r.Accepts("WorldActors/WorldInteractionIntent/purchase free price", Vendor(5, offer: "potion.minor_healing", price: 0));
            r.Accepts(
                "WorldActors/WorldInteractionIntent/purchase 128 character offer",
                Vendor(5, offer: Repeat("o", 128)));
            r.Rejects(
                "WorldActors/WorldInteractionIntent/purchase 129 character offer",
                Vendor(5, offer: Repeat("o", 129)));
            r.Rejects("WorldActors/WorldInteractionIntent/purchase without offer", Vendor(5));
            r.Rejects("WorldActors/WorldInteractionIntent/purchase whitespace offer", Vendor(5, offer: " "));
            r.Rejects("WorldActors/WorldInteractionIntent/purchase quantity 0", Vendor(5, offer: "potion.minor_healing", quantity: 0));
            r.Rejects("WorldActors/WorldInteractionIntent/purchase negative price", Vendor(5, offer: "potion.minor_healing", price: -1));
            r.Rejects("WorldActors/WorldInteractionIntent/purchase with item", Vendor(5, offer: "potion.minor_healing", item: G(2)));
            r.Rejects("WorldActors/WorldInteractionIntent/purchase at insurance", Vendor(5, capabilityKind: 6, offer: "potion.minor_healing"));
            r.Rejects(
                "WorldActors/WorldInteractionIntent/purchase negative character revision",
                Vendor(5, characterRevision: -1, offer: "potion.minor_healing"));
            r.Accepts("WorldActors/WorldInteractionIntent/sale baseline", Vendor(6, item: G(2), itemRevision: 7));
            r.Rejects("WorldActors/WorldInteractionIntent/sale without item", Vendor(6));
            r.Rejects("WorldActors/WorldInteractionIntent/sale with offer", Vendor(6, item: G(2), offer: "potion.minor_healing"));
            r.Rejects("WorldActors/WorldInteractionIntent/sale with destination", Vendor(6, item: G(2), destination: G(3)));
            r.Rejects("WorldActors/WorldInteractionIntent/sale quantity 0", Vendor(6, item: G(2), quantity: 0));
            r.Accepts(
                "WorldActors/WorldInteractionIntent/start gathering baseline",
                Vendor(7, capabilityKind: 10, characterRevision: 0, quantity: 0, price: 0));
            r.Rejects(
                "WorldActors/WorldInteractionIntent/start gathering at a vendor",
                Vendor(7, characterRevision: 0, quantity: 0, price: 0));
            r.Rejects(
                "WorldActors/WorldInteractionIntent/start gathering with quantity",
                Vendor(7, capabilityKind: 10, characterRevision: 0, price: 0));
            r.Rejects(
                "WorldActors/WorldInteractionIntent/start gathering with character revision",
                Vendor(7, capabilityKind: 10, quantity: 0, price: 0));
            r.Rejects(
                "WorldActors/WorldInteractionIntent/purchase with quest",
                ActionWire(CapabilityPayloadWire(
                    capabilityId: "vendor.trade",
                    capabilityKind: 2,
                    capabilityRevision: 6,
                    lifecycle: 5,
                    characterRevision: 12,
                    offer: "potion.minor_healing",
                    quantity: 3,
                    price: 75,
                    quest: "quest.first")));

            r.RejectsEncode("WorldActors/WorldInteractionIntent/null", () => RealtimeProtocol.EncodeWorldInteractionIntent(null));
            r.RejectsEncode(
                "WorldActors/WorldInteractionIntent/accept quest without quest",
                () => RealtimeProtocol.EncodeWorldInteractionIntent(RealtimeWorldInteractionIntent.CreateCapabilityAction(
                    G(7),
                    G(8),
                    G(9),
                    RealtimeWorldInteractionTargetKind.WorldActor,
                    ActorEntityId,
                    G(6),
                    4,
                    "services.quests",
                    RealtimeWorldActorCapabilityKind.Quests,
                    5,
                    RealtimeCapabilityActionKind.AcceptQuest)));
            r.RejectsOversize(
                "WorldActors/WorldInteractionIntent/action with every text at its limit",
                () => RealtimeProtocol.EncodeWorldInteractionIntent(RealtimeWorldInteractionIntent.CreateCapabilityAction(
                    G(7),
                    G(8),
                    G(9),
                    RealtimeWorldInteractionTargetKind.WorldActor,
                    ActorEntityId,
                    G(6),
                    4,
                    Repeat("\u20ac", 128),
                    RealtimeWorldActorCapabilityKind.Quests,
                    5,
                    RealtimeCapabilityActionKind.TurnInQuest,
                    questId: Repeat("\u20ac", 128),
                    rewardChoiceDefinitionId: Repeat("\u20ac", 128))));
            r.RejectsEncode(
                "WorldActors/WorldInteractionIntent/purchase without offer",
                () => RealtimeProtocol.EncodeWorldInteractionIntent(RealtimeWorldInteractionIntent.CreateCapabilityAction(
                    G(7),
                    G(8),
                    G(9),
                    RealtimeWorldInteractionTargetKind.WorldActor,
                    ActorEntityId,
                    G(6),
                    4,
                    "vendor.trade",
                    RealtimeWorldActorCapabilityKind.Vendor,
                    6,
                    RealtimeCapabilityActionKind.VendorPurchase,
                    12,
                    quantity: 1,
                    expectedPrice: 25)));
            r.RejectsEncode(
                "WorldActors/WorldInteractionIntent/open without simulation session",
                () => RealtimeProtocol.EncodeWorldInteractionIntent(RealtimeWorldInteractionIntent.CreateOpen(
                    G(7),
                    Guid.Empty,
                    RealtimeWorldInteractionTargetKind.WorldActor,
                    ActorEntityId,
                    G(6),
                    4)));
            r.RejectsEncode(
                "WorldActors/WorldInteractionIntent/open undefined target kind",
                () => RealtimeProtocol.EncodeWorldInteractionIntent(
                    RealtimeWorldInteractionIntent.CreateOpen(G(7), G(8), 0, ActorEntityId, G(6), 4)));
            r.RejectsEncode(
                "WorldActors/WorldInteractionIntent/close without interaction session",
                () => RealtimeProtocol.EncodeWorldInteractionIntent(RealtimeWorldInteractionIntent.CreateClose(
                    G(7),
                    G(8),
                    Guid.Empty,
                    RealtimeWorldInteractionTargetKind.WorldActor,
                    ActorEntityId,
                    G(6),
                    4)));
            r.RejectsEncode(
                "WorldActors/WorldInteractionIntent/action whitespace capability",
                () => RealtimeProtocol.EncodeWorldInteractionIntent(RealtimeWorldInteractionIntent.CreateCapabilityAction(
                    G(7),
                    G(8),
                    G(9),
                    RealtimeWorldInteractionTargetKind.WorldActor,
                    ActorEntityId,
                    G(6),
                    4,
                    " ",
                    RealtimeWorldActorCapabilityKind.Dialogue,
                    2)));
            r.RejectsEncode(
                "WorldActors/WorldInteractionIntent/insurance at a dialogue capability",
                () => RealtimeProtocol.EncodeWorldInteractionIntent(RealtimeWorldInteractionIntent.CreateCapabilityAction(
                    G(7),
                    G(8),
                    G(9),
                    RealtimeWorldInteractionTargetKind.WorldActor,
                    ActorEntityId,
                    G(6),
                    4,
                    "dialogue.greeting",
                    RealtimeWorldActorCapabilityKind.Dialogue,
                    2,
                    RealtimeCapabilityActionKind.ApplyInsurance,
                    1,
                    G(2),
                    1)));
            r.RejectsEncode(
                "WorldActors/WorldInteractionIntent/action capability revision 0",
                () => RealtimeProtocol.EncodeWorldInteractionIntent(RealtimeWorldInteractionIntent.CreateCapabilityAction(
                    G(7),
                    G(8),
                    G(9),
                    RealtimeWorldInteractionTargetKind.WorldActor,
                    ActorEntityId,
                    G(6),
                    4,
                    "dialogue.greeting",
                    RealtimeWorldActorCapabilityKind.Dialogue,
                    0)));
        }

        private static void RegisterWorldInteractionResponseCases(Registry r)
        {
            r.Accepts("WorldActors/WorldInteractionOpened/baseline", OpenedWire());
            r.Accepts("WorldActors/WorldInteractionOpened/no capabilities", OpenedWire(capabilities: new Wire[0]));
            r.Accepts(
                "WorldActors/WorldInteractionOpened/16 capabilities",
                OpenedWire(capabilities: Enumerable.Range(0, 16).Select(index => CapabilityWire()).ToArray()));
            r.Rejects(
                "WorldActors/WorldInteractionOpened/17 capabilities",
                OpenedWire(capabilities: Enumerable.Range(0, 17).Select(index => CapabilityWire()).ToArray()));
            r.Rejects("WorldActors/WorldInteractionOpened/empty operation id", OpenedWire(operationId: Guid.Empty));
            r.Rejects("WorldActors/WorldInteractionOpened/empty interaction session", OpenedWire(interactionSessionId: Guid.Empty));
            r.Rejects("WorldActors/WorldInteractionOpened/target kind 0", OpenedWire(targetKind: 0));
            r.Rejects("WorldActors/WorldInteractionOpened/target entity zero", OpenedWire(targetEntityId: 0));
            r.Rejects("WorldActors/WorldInteractionOpened/empty target runtime id", OpenedWire(targetRuntimeId: Guid.Empty));
            r.Rejects("WorldActors/WorldInteractionOpened/target revision 0", OpenedWire(targetRevision: 0));
            r.Rejects("WorldActors/WorldInteractionOpened/summary revision 0", OpenedWire(capabilitySummaryRevision: 0));
            r.Rejects("WorldActors/WorldInteractionOpened/whitespace capability id", OpenedWire(capabilities: new[] { CapabilityWire(id: " ") }));
            r.Rejects("WorldActors/WorldInteractionOpened/capability kind 0", OpenedWire(capabilities: new[] { CapabilityWire(kind: 0) }));
            r.Accepts("WorldActors/WorldInteractionOpened/gathering capability", OpenedWire(capabilities: new[] { CapabilityWire(kind: 10, profileId: "resource.iron_vein") }));
            r.Accepts("WorldActors/WorldInteractionOpened/capability kind 11", OpenedWire(capabilities: new[] { CapabilityWire(kind: 11) }));
            r.Rejects("WorldActors/WorldInteractionOpened/capability kind 12", OpenedWire(capabilities: new[] { CapabilityWire(kind: 12) }));
            r.Rejects("WorldActors/WorldInteractionOpened/retired capability kind 3", OpenedWire(capabilities: new[] { CapabilityWire(kind: 3) }));
            r.Rejects("WorldActors/WorldInteractionOpened/retired capability kind 4", OpenedWire(capabilities: new[] { CapabilityWire(kind: 4) }));
            r.Accepts(
                "WorldActors/WorldInteractionOpened/128 character profile",
                OpenedWire(capabilities: new[] { CapabilityWire(kind: 2, profileId: Repeat("p", 128)) }));
            r.Rejects(
                "WorldActors/WorldInteractionOpened/129 character profile",
                OpenedWire(capabilities: new[] { CapabilityWire(kind: 2, profileId: Repeat("p", 129)) }));
            r.AcceptsAs(
                "WorldActors/WorldInteractionOpened/present whitespace profile reads as absent",
                OpenedWire(capabilities: new[] { CapabilityWire(kind: 2, profileId: " ") }),
                OpenedWire(capabilities: new[] { CapabilityWire(kind: 2) }));
            r.Rejects("WorldActors/WorldInteractionOpened/capability revision 0", OpenedWire(capabilities: new[] { CapabilityWire(revision: 0) }));
            r.AcceptsAs(
                "WorldActors/WorldInteractionOpened/available byte 2 reads as true",
                OpenedWire(capabilities: new[] { CapabilityWire(isAvailable: 2) }),
                OpenedWire(capabilities: new[] { CapabilityWire(isAvailable: 1) }));
            r.Accepts(
                "WorldActors/WorldInteractionOpened/duplicate capability ids",
                OpenedWire(capabilities: new[] { CapabilityWire(), CapabilityWire() }));

            r.Accepts("WorldActors/WorldInteractionResult/close baseline", InteractionResultWire());
            r.Accepts("WorldActors/WorldInteractionResult/empty notice code", InteractionResultWire(noticeCode: ""));
            r.Accepts("WorldActors/WorldInteractionResult/64 character notice code", InteractionResultWire(noticeCode: Repeat("n", 64)));
            r.Rejects("WorldActors/WorldInteractionResult/65 character notice code", InteractionResultWire(noticeCode: Repeat("n", 65)));
            r.Rejects("WorldActors/WorldInteractionResult/invalid UTF-8 notice code", InteractionResultWire(noticeCode: WireText.Raw(0xFF)));
            r.Rejects(
                "WorldActors/WorldInteractionResult/notice code length above four bytes per character",
                InteractionResultWire(noticeCode: WireText.Declared(257, 0x6E)));
            r.Rejects(
                "WorldActors/WorldInteractionResult/failure with notice code",
                InteractionResultWire(succeeded: 0, noticeCode: "quest_accepted", error: ErrorFragment("code", "message")));
            r.Accepts(
                "WorldActors/WorldInteractionResult/four arguments",
                InteractionResultWire(arguments: new[]
                {
                    MessageArgumentWire("a", 1, "1"),
                    MessageArgumentWire("b", 2, "tool-kind/pickaxe/name"),
                    MessageArgumentWire("toolKind2", 1, Repeat("v", 384)),
                    MessageArgumentWire(Repeat("n", 32), 2, "x")
                }));
            r.Rejects(
                "WorldActors/WorldInteractionResult/five arguments",
                InteractionResultWire(arguments: new[]
                {
                    MessageArgumentWire("a", 1, "1"),
                    MessageArgumentWire("b", 1, "1"),
                    MessageArgumentWire("c", 1, "1"),
                    MessageArgumentWire("d", 1, "1"),
                    MessageArgumentWire("e", 1, "1")
                }));
            r.Rejects(
                "WorldActors/WorldInteractionResult/two arguments with one name",
                InteractionResultWire(arguments: new[] { MessageArgumentWire("a", 1, "1"), MessageArgumentWire("a", 1, "2") }));
            r.Rejects(
                "WorldActors/WorldInteractionResult/argument kind 0",
                InteractionResultWire(arguments: new[] { MessageArgumentWire("a", 0, "1") }));
            r.Rejects(
                "WorldActors/WorldInteractionResult/argument kind 3",
                InteractionResultWire(arguments: new[] { MessageArgumentWire("a", 3, "1") }));
            r.Rejects(
                "WorldActors/WorldInteractionResult/argument name with a dash",
                InteractionResultWire(arguments: new[] { MessageArgumentWire("tool-kind", 1, "1") }));
            r.Rejects(
                "WorldActors/WorldInteractionResult/argument name that starts with a digit",
                InteractionResultWire(arguments: new[] { MessageArgumentWire("1a", 1, "1") }));
            r.Rejects(
                "WorldActors/WorldInteractionResult/33 character argument name",
                InteractionResultWire(arguments: new[] { MessageArgumentWire(Repeat("n", 33), 1, "1") }));
            r.Rejects(
                "WorldActors/WorldInteractionResult/385 character argument value",
                InteractionResultWire(arguments: new[] { MessageArgumentWire("a", 1, Repeat("v", 385)) }));
            r.Rejects(
                "WorldActors/WorldInteractionResult/whitespace argument value",
                InteractionResultWire(arguments: new[] { MessageArgumentWire("a", 1, " ") }));
            r.Accepts(
                "WorldActors/WorldInteractionResult/open failure",
                InteractionResultWire(
                    operationKind: 1,
                    interactionSessionId: Guid.Empty,
                    succeeded: 0,
                    targetRevision: 0,
                    error: ErrorFragment("interaction_out_of_range", "Move closer.")));
            r.Rejects(
                "WorldActors/WorldInteractionResult/open success",
                InteractionResultWire(operationKind: 1, interactionSessionId: Guid.Empty));
            r.Rejects(
                "WorldActors/WorldInteractionResult/open failure with session",
                InteractionResultWire(operationKind: 1, succeeded: 0, error: ErrorFragment("code", "message")));
            r.Rejects("WorldActors/WorldInteractionResult/close without session", InteractionResultWire(interactionSessionId: Guid.Empty));
            r.Rejects("WorldActors/WorldInteractionResult/success with target revision 0", InteractionResultWire(targetRevision: 0));
            r.Accepts(
                "WorldActors/WorldInteractionResult/failure with target revision 0",
                InteractionResultWire(succeeded: 0, targetRevision: 0, error: ErrorFragment("code", "message")));
            r.Rejects(
                "WorldActors/WorldInteractionResult/negative target revision",
                InteractionResultWire(succeeded: 0, targetRevision: -1, error: ErrorFragment("code", "message")));
            r.Rejects("WorldActors/WorldInteractionResult/negative item state revision", InteractionResultWire(itemStateRevision: -1));
            r.Rejects(
                "WorldActors/WorldInteractionResult/failure with whitespace code",
                InteractionResultWire(succeeded: 0, error: ErrorFragment(" ", "message")));
            r.Rejects("WorldActors/WorldInteractionResult/operation kind 0", InteractionResultWire(operationKind: 0));
            r.Rejects("WorldActors/WorldInteractionResult/operation kind 4", InteractionResultWire(operationKind: 4));
            r.Rejects("WorldActors/WorldInteractionResult/empty operation id", InteractionResultWire(operationId: Guid.Empty));
            r.AcceptsAs(
                "WorldActors/WorldInteractionResult/succeeded byte 2 reads as true",
                InteractionResultWire(succeeded: 2),
                InteractionResultWire());

            r.Accepts("WorldActors/WorldInteractionClosed/baseline", InteractionClosedWire());
            r.Rejects("WorldActors/WorldInteractionClosed/empty session", InteractionClosedWire(interactionSessionId: Guid.Empty));
            r.Rejects("WorldActors/WorldInteractionClosed/target kind 3", InteractionClosedWire(targetKind: 3));
            r.Rejects("WorldActors/WorldInteractionClosed/target entity zero", InteractionClosedWire(targetEntityId: 0));
            r.Rejects("WorldActors/WorldInteractionClosed/empty target runtime id", InteractionClosedWire(targetRuntimeId: Guid.Empty));
            r.Rejects("WorldActors/WorldInteractionClosed/whitespace code", InteractionClosedWire(code: " "));
            r.Rejects("WorldActors/WorldInteractionClosed/whitespace message", InteractionClosedWire(message: " "));
            r.Rejects("WorldActors/WorldInteractionClosed/65 character code", InteractionClosedWire(code: Repeat("c", 65)));

            r.RejectsEncode("WorldActors/WorldInteractionOpened/null", () => RealtimeProtocol.EncodeWorldInteractionOpened(null));
            r.RejectsEncode(
                "WorldActors/WorldInteractionOpened/17 capabilities",
                () => RealtimeProtocol.EncodeWorldInteractionOpened(OpenedModel(Enumerable.Range(0, 17)
                    .Select(index => new RealtimeWorldActorCapability("c", RealtimeWorldActorCapabilityKind.Vendor, "p", true, 1))
                    .ToArray())));
            r.RejectsEncode(
                "WorldActors/WorldInteractionOpened/null capability",
                () => RealtimeProtocol.EncodeWorldInteractionOpened(OpenedModel(new RealtimeWorldActorCapability[] { null })));
            r.RejectsEncode(
                "WorldActors/WorldInteractionOpened/whitespace capability id",
                () => RealtimeProtocol.EncodeWorldInteractionOpened(OpenedModel(new[]
                {
                    new RealtimeWorldActorCapability(" ", RealtimeWorldActorCapabilityKind.Vendor, "p", true, 1)
                })));
            r.RejectsOversize(
                "WorldActors/WorldInteractionOpened/long capabilities above the packet limit",
                () => RealtimeProtocol.EncodeWorldInteractionOpened(OpenedModel(Enumerable.Range(0, 16)
                    .Select(index => new RealtimeWorldActorCapability(
                        Repeat("c", 128),
                        RealtimeWorldActorCapabilityKind.Vendor,
                        Repeat("p", 128),
                        true,
                        1))
                    .ToArray())));
            r.RejectsEncode("WorldActors/WorldInteractionResult/null", () => RealtimeProtocol.EncodeWorldInteractionResult(null));
            r.RejectsEncode(
                "WorldActors/WorldInteractionResult/open success",
                () => RealtimeProtocol.EncodeWorldInteractionResult(InteractionResultModel(
                    interactionSessionId: Guid.Empty,
                    operationKind: RealtimeWorldInteractionOperationKind.Open)));
            r.RejectsEncode(
                "WorldActors/WorldInteractionResult/failure without error",
                () => RealtimeProtocol.EncodeWorldInteractionResult(InteractionResultModel(succeeded: false)));
            r.RejectsEncode(
                "WorldActors/WorldInteractionResult/success with error",
                () => RealtimeProtocol.EncodeWorldInteractionResult(InteractionResultModel(
                    error: new RealtimeError("code", "message"))));
            r.RejectsEncode(
                "WorldActors/WorldInteractionResult/65 character notice code",
                () => RealtimeProtocol.EncodeWorldInteractionResult(InteractionResultModel(noticeCode: Repeat("n", 65))));
            r.RejectsEncode(
                "WorldActors/WorldInteractionResult/failure with notice code",
                () => RealtimeProtocol.EncodeWorldInteractionResult(InteractionResultModel(
                    succeeded: false,
                    error: new RealtimeError("code", "message"),
                    noticeCode: "quest_accepted")));
            r.RejectsEncode(
                "WorldActors/WorldInteractionResult/five arguments",
                () => RealtimeProtocol.EncodeWorldInteractionResult(InteractionResultModel(arguments: new[]
                {
                    RealtimeMessageArgument.Text("a", "1"),
                    RealtimeMessageArgument.Text("b", "1"),
                    RealtimeMessageArgument.Text("c", "1"),
                    RealtimeMessageArgument.Text("d", "1"),
                    RealtimeMessageArgument.Text("e", "1")
                })));
            r.RejectsEncode(
                "WorldActors/WorldInteractionResult/argument name with a dash",
                () => RealtimeProtocol.EncodeWorldInteractionResult(InteractionResultModel(arguments: new[]
                {
                    RealtimeMessageArgument.Text("tool-kind", "1")
                })));
            r.RejectsEncode(
                "WorldActors/WorldInteractionResult/negative item state revision",
                () => RealtimeProtocol.EncodeWorldInteractionResult(InteractionResultModel(itemStateRevision: -1)));
            r.RejectsEncode("WorldActors/WorldInteractionClosed/null", () => RealtimeProtocol.EncodeWorldInteractionClosed(null));
            r.RejectsEncode(
                "WorldActors/WorldInteractionClosed/whitespace code",
                () => RealtimeProtocol.EncodeWorldInteractionClosed(new RealtimeWorldInteractionClosed(
                    G(9),
                    RealtimeWorldInteractionTargetKind.WorldActor,
                    1,
                    G(6),
                    " ",
                    "message")));
        }

        private static void RegisterGatheringStateCases(Registry r)
        {
            r.Accepts("WorldActors/GatheringState/started baseline", GatheringStateWire(1, Wire.Fragment().I32(3000)));
            r.Rejects("WorldActors/GatheringState/started cycle 0", GatheringStateWire(1, Wire.Fragment().I32(0)));
            r.Rejects("WorldActors/GatheringState/started cycle above ten minutes", GatheringStateWire(1, Wire.Fragment().I32(600001)));
            r.Rejects("WorldActors/GatheringState/empty session", GatheringStateWire(1, Wire.Fragment().I32(3000), interactionSessionId: Guid.Empty));
            r.Rejects("WorldActors/GatheringState/target entity zero", GatheringStateWire(1, Wire.Fragment().I32(3000), targetEntityId: 0));
            r.Rejects("WorldActors/GatheringState/empty target runtime id", GatheringStateWire(1, Wire.Fragment().I32(3000), targetRuntimeId: Guid.Empty));
            r.Rejects("WorldActors/GatheringState/kind 0", GatheringStateWire(0, Wire.Fragment()));
            r.Rejects("WorldActors/GatheringState/kind 4", GatheringStateWire(4, Wire.Fragment()));
            r.Accepts("WorldActors/GatheringState/yielded baseline", GatheringStateWire(2, YieldedPayload()));
            r.Rejects("WorldActors/GatheringState/yielded quantity 0", GatheringStateWire(2, YieldedPayload(quantity: 0)));
            r.Rejects("WorldActors/GatheringState/yielded whitespace definition", GatheringStateWire(2, YieldedPayload(definitionId: " ")));
            r.Rejects("WorldActors/GatheringState/yielded negative item revision", GatheringStateWire(2, YieldedPayload(itemStateRevision: -1)));
            r.Accepts(
                "WorldActors/GatheringState/stopped baseline",
                GatheringStateWire(3, Wire.Fragment().Text("gathering_interrupted").Text("Moved away.").U8(0)));
            r.Accepts(
                "WorldActors/GatheringState/stopped with an argument",
                GatheringStateWire(
                    3,
                    MessageArgumentsWire(
                        Wire.Fragment().Text("gathering_tool_required").Text("A tool is required."),
                        new[] { MessageArgumentWire("toolKind", 2, "tool-kind/pickaxe/name") })));
            r.Rejects(
                "WorldActors/GatheringState/stopped with five arguments",
                GatheringStateWire(
                    3,
                    MessageArgumentsWire(
                        Wire.Fragment().Text("gathering_tool_required").Text("A tool is required."),
                        new[]
                        {
                            MessageArgumentWire("a", 1, "1"),
                            MessageArgumentWire("b", 1, "1"),
                            MessageArgumentWire("c", 1, "1"),
                            MessageArgumentWire("d", 1, "1"),
                            MessageArgumentWire("e", 1, "1")
                        })));
            r.Rejects(
                "WorldActors/GatheringState/stopped with two arguments with one name",
                GatheringStateWire(
                    3,
                    MessageArgumentsWire(
                        Wire.Fragment().Text("gathering_tool_required").Text("A tool is required."),
                        new[] { MessageArgumentWire("a", 1, "1"), MessageArgumentWire("a", 1, "2") })));
            r.Rejects(
                "WorldActors/GatheringState/stopped without an argument count",
                GatheringStateWire(3, Wire.Fragment().Text("gathering_interrupted").Text("Moved away.")));
            r.Rejects(
                "WorldActors/GatheringState/stopped whitespace code",
                GatheringStateWire(3, Wire.Fragment().Text(" ").Text("Moved away.").U8(0)));
            r.Rejects(
                "WorldActors/GatheringState/stopped 65 character code",
                GatheringStateWire(3, Wire.Fragment().Text(Repeat("c", 65)).Text("Moved away.").U8(0)));

            r.RejectsEncode("WorldActors/GatheringState/null", () => RealtimeProtocol.EncodeGatheringState(null));
            r.RejectsEncode(
                "WorldActors/GatheringState/started cycle 0",
                () => RealtimeProtocol.EncodeGatheringState(RealtimeGatheringState.CreateStarted(G(9), ActorEntityId, G(6), 0)));
            r.RejectsEncode(
                "WorldActors/GatheringState/stopped whitespace message",
                () => RealtimeProtocol.EncodeGatheringState(
                    RealtimeGatheringState.CreateStopped(G(9), ActorEntityId, G(6), "code", " ", RealtimeMessageArgument.None)));
            r.RejectsEncode(
                "WorldActors/GatheringState/stopped without arguments",
                () => RealtimeProtocol.EncodeGatheringState(
                    RealtimeGatheringState.CreateStopped(G(9), ActorEntityId, G(6), "code", "message", null)));

            Wire YieldedPayload(
                int cycle = 3000,
                WireText definitionId = null,
                int quantity = 1,
                long itemStateRevision = 9)
            {
                return Wire.Fragment()
                    .I32(cycle)
                    .Text(definitionId ?? "material.iron_ore")
                    .I32(quantity)
                    .I64(itemStateRevision);
            }
        }

        private static Wire GatheringStateWire(
            byte kind,
            Wire payload,
            Guid? interactionSessionId = null,
            ulong targetEntityId = ActorEntityId,
            Guid? targetRuntimeId = null)
        {
            return Wire.Message(RealtimeMessageType.GatheringState)
                .Guid(interactionSessionId ?? G(9))
                .U64(targetEntityId)
                .Guid(targetRuntimeId ?? G(6))
                .U8(kind)
                .Append(payload);
        }

        private static RealtimeWorldActorSpawn WorldActorSpawnModel(
            ulong entityId = ActorEntityId,
            Guid? runtimeActorId = null,
            RealtimeWorldActorKind kind = RealtimeWorldActorKind.Npc,
            RealtimeWorldActorDisposition disposition = RealtimeWorldActorDisposition.Friendly,
            ushort level = 0,
            RealtimeWorldActorAggression aggression = RealtimeWorldActorAggression.None,
            float positionX = 10.5f,
            long stateRevision = 3,
            bool isActive = true,
            float boundsSizeX = 0.8f,
            RealtimeWorldActorActivityTier activityTier = RealtimeWorldActorActivityTier.EventDriven,
            uint poseTick = 0x11121314,
            bool isMoving = false,
            RealtimeWorldActorMenuOption[] menuOptions = null)
        {
            return new RealtimeWorldActorSpawn(
                entityId: entityId,
                runtimeActorId: runtimeActorId ?? G(6),
                actorDefinitionId: "npc.blacksmith",
                spawnDefinitionId: "spawn.blacksmith.1",
                kind: kind,
                factionId: "faction.town",
                disposition: disposition,
                level: level,
                aggression: aggression,
                presentationArchetypeId: "presentation.blacksmith",
                positionX: positionX,
                positionY: 0.25f,
                positionZ: -20.75f,
                yawDegrees: 90f,
                stateRevision: stateRevision,
                interactionRevision: 4,
                isActive: isActive,
                boundsCenterX: 10.5f,
                boundsCenterY: 1f,
                boundsCenterZ: -20.75f,
                boundsSizeX: boundsSizeX,
                boundsSizeY: 2f,
                boundsSizeZ: 0.75f,
                activityTier: activityTier,
                poseTick: poseTick,
                isMoving: isMoving,
                menuOptions: menuOptions ?? new[]
                {
                    new RealtimeWorldActorMenuOption("smith.talk", RealtimeWorldActorCapabilityKind.Dialogue),
                    new RealtimeWorldActorMenuOption("smith.trade", RealtimeWorldActorCapabilityKind.Vendor)
                });
        }

        private static RealtimeWorldInteractionResult InteractionResultModel(
            Guid? interactionSessionId = null,
            RealtimeWorldInteractionOperationKind operationKind = RealtimeWorldInteractionOperationKind.Close,
            bool succeeded = true,
            RealtimeError error = null,
            string noticeCode = null,
            RealtimeMessageArgument[] arguments = null,
            long itemStateRevision = 0)
        {
            return new RealtimeWorldInteractionResult(
                operationId: G(7),
                interactionSessionId: interactionSessionId ?? G(9),
                operationKind: operationKind,
                succeeded: succeeded,
                targetRevision: 4,
                error: error,
                noticeCode: noticeCode ?? (succeeded ? "quest_accepted" : string.Empty),
                arguments: arguments,
                itemStateRevision: itemStateRevision);
        }

        private static RealtimeWorldInteractionOpened OpenedModel(RealtimeWorldActorCapability[] capabilities)
        {
            return new RealtimeWorldInteractionOpened(
                operationId: G(7),
                interactionSessionId: G(9),
                targetKind: RealtimeWorldInteractionTargetKind.WorldActor,
                targetEntityId: ActorEntityId,
                targetRuntimeId: G(6),
                targetRevision: 4,
                capabilitySummaryRevision: 5,
                capabilities: capabilities);
        }

        private static Wire ActorStatePayloadWire(
            long stateRevision = 3,
            long interactionRevision = 4,
            byte isActive = 1,
            uint? positionXBits = null,
            byte activityTier = 1)
        {
            return Wire.Fragment()
                .I64(stateRevision)
                .I64(interactionRevision)
                .U8(isActive)
                .F32Or(10.5f, positionXBits)
                .F32(0.25f)
                .F32(-20.75f)
                .F32(90f)
                .U8(activityTier);
        }

        private static Wire WorldActorSpawnWire(
            ulong entityId = ActorEntityId,
            Guid? runtimeActorId = null,
            WireText actorDefinitionId = null,
            WireText spawnDefinitionId = null,
            byte kind = 1,
            WireText factionId = null,
            byte disposition = 1,
            ushort level = 0,
            byte aggression = 0,
            WireText presentationArchetypeId = null,
            Wire payload = null,
            uint poseTick = 0x11121314,
            byte isMoving = 0,
            float boundsCenterX = 10.5f,
            uint? boundsCenterXBits = null,
            float boundsSizeX = 0.8f,
            float boundsSizeY = 2f,
            uint? boundsSizeZBits = null,
            Wire[] menuOptions = null)
        {
            var options = menuOptions ?? new[]
            {
                MenuOptionWire(),
                MenuOptionWire(capabilityId: "smith.trade", kind: 2)
            };
            var wire = Wire.Message(RealtimeMessageType.WorldActorSpawn)
                .U64(entityId)
                .Guid(runtimeActorId ?? G(6))
                .Text(actorDefinitionId ?? "npc.blacksmith")
                .Text(spawnDefinitionId ?? "spawn.blacksmith.1")
                .U8(kind)
                .Text(factionId ?? "faction.town")
                .U8(disposition)
                .U16(level)
                .U8(aggression)
                .Text(presentationArchetypeId ?? "presentation.blacksmith")
                .Append(payload ?? ActorStatePayloadWire())
                .U32(poseTick)
                .U8(isMoving)
                .F32Or(boundsCenterX, boundsCenterXBits)
                .F32(1f)
                .F32(-20.75f)
                .F32(boundsSizeX)
                .F32(boundsSizeY)
                .F32Or(0.75f, boundsSizeZBits)
                .U8((byte)options.Length);
            foreach (var option in options)
            {
                wire.Append(option);
            }

            return wire;
        }

        private static Wire MenuOptionWire(
            WireText capabilityId = null,
            byte kind = 1)
        {
            return Wire.Fragment()
                .Text(capabilityId ?? "smith.talk")
                .U8(kind);
        }

        private static Wire WorldActorStateWire(ulong entityId = ActorEntityId, Wire payload = null)
        {
            return Wire.Message(RealtimeMessageType.WorldActorState).U64(entityId).Append(payload ?? ActorStatePayloadWire());
        }

        private static Wire WorldActorDespawnWire(ulong entityId = ActorEntityId, Guid? runtimeActorId = null, WireText reason = null)
        {
            return Wire.Message(RealtimeMessageType.WorldActorDespawn)
                .U64(entityId)
                .Guid(runtimeActorId ?? G(6))
                .Text(reason ?? "despawned");
        }

        // Every capability kind, in value order, so a vector of sixteen covers each.
        private static readonly RealtimeWorldActorCapabilityKind[] CapabilityKinds =
            (RealtimeWorldActorCapabilityKind[])Enum.GetValues(typeof(RealtimeWorldActorCapabilityKind));

        private static Wire InteractionIntentWire(
            byte operationKind,
            Guid? operationId = null,
            Guid? simulationSessionId = null,
            Guid? interactionSessionId = null,
            byte targetKind = 1,
            ulong targetEntityId = ActorEntityId,
            Guid? targetRuntimeId = null,
            long expectedTargetRevision = 4,
            Wire capability = null)
        {
            return Wire.Message(RealtimeMessageType.WorldInteractionIntent)
                .Guid(operationId ?? G(7))
                .Guid(simulationSessionId ?? G(8))
                .Guid(interactionSessionId ?? Guid.Empty)
                .U8(operationKind)
                .U8(targetKind)
                .U64(targetEntityId)
                .Guid(targetRuntimeId ?? G(6))
                .I64(expectedTargetRevision)
                .Append(capability ?? Wire.Fragment());
        }

        private static Wire CapabilityPayloadWire(
            WireText capabilityId = null,
            byte capabilityKind = 1,
            long capabilityRevision = 2,
            byte lifecycle = 0,
            long characterRevision = 0,
            Guid? item = null,
            long itemRevision = 0,
            Guid? destination = null,
            int slot = -1,
            WireText offer = null,
            int quantity = 0,
            long price = 0,
            WireText quest = null,
            WireText objective = null,
            WireText rewardChoice = null)
        {
            return Wire.Fragment()
                .Text(capabilityId ?? "dialogue.greeting")
                .U8(capabilityKind)
                .I64(capabilityRevision)
                .U8(lifecycle)
                .I64(characterRevision)
                .Guid(item ?? Guid.Empty)
                .I64(itemRevision)
                .Guid(destination ?? Guid.Empty)
                .I32(slot)
                .Text(offer ?? "")
                .I32(quantity)
                .I64(price)
                .Text(quest ?? "")
                .Text(objective ?? "")
                .Text(rewardChoice ?? "");
        }

        private static Wire CapabilityWire(
            WireText id = null,
            byte kind = 1,
            WireText profileId = null,
            byte isAvailable = 1,
            long revision = 2)
        {
            var wire = Wire.Fragment()
                .Text(id ?? "dialogue.greeting")
                .U8(kind);
            wire = profileId is null ? wire.Bool(false) : wire.Bool(true).Text(profileId);
            return wire
                .U8(isAvailable)
                .I64(revision);
        }

        private static Wire OpenedWire(
            Guid? operationId = null,
            Guid? interactionSessionId = null,
            byte targetKind = 1,
            ulong targetEntityId = ActorEntityId,
            Guid? targetRuntimeId = null,
            long targetRevision = 4,
            long capabilitySummaryRevision = 5,
            Wire[] capabilities = null)
        {
            var list = capabilities ?? new[]
            {
                CapabilityWire(),
                CapabilityWire(id: "vendor.tools", kind: 2, profileId: "vendor.general_store", isAvailable: 0)
            };
            var wire = Wire.Message(RealtimeMessageType.WorldInteractionOpened)
                .Guid(operationId ?? G(7))
                .Guid(interactionSessionId ?? G(9))
                .U8(targetKind)
                .U64(targetEntityId)
                .Guid(targetRuntimeId ?? G(6))
                .I64(targetRevision)
                .I64(capabilitySummaryRevision)
                .U8((byte)list.Length);
            foreach (var capability in list)
            {
                wire.Append(capability);
            }

            return wire;
        }

        private static Wire InteractionResultWire(
            Guid? operationId = null,
            Guid? interactionSessionId = null,
            byte operationKind = 2,
            byte succeeded = 1,
            long targetRevision = 4,
            long itemStateRevision = 0,
            WireText noticeCode = null,
            Wire[] arguments = null,
            Wire error = null)
        {
            var wire = Wire.Message(RealtimeMessageType.WorldInteractionResult)
                .Guid(operationId ?? G(7))
                .Guid(interactionSessionId ?? G(9))
                .U8(operationKind)
                .U8(succeeded)
                .I64(targetRevision)
                .I64(itemStateRevision)
                .Text(noticeCode ?? (succeeded != 0 ? "quest_accepted" : string.Empty));
            return MessageArgumentsWire(wire, arguments).Append(error ?? Wire.Fragment());
        }

        // The named values of a message: a count and, for each, its name, kind, and value.
        private static Wire MessageArgumentsWire(Wire wire, Wire[] arguments)
        {
            arguments = arguments ?? new Wire[0];
            wire.U8((byte)arguments.Length);
            foreach (var argument in arguments)
            {
                wire.Append(argument);
            }

            return wire;
        }

        private static Wire MessageArgumentWire(WireText name, byte kind, WireText value)
        {
            return Wire.Fragment().Text(name).U8(kind).Text(value);
        }

        private static Wire InteractionClosedWire(
            Guid? interactionSessionId = null,
            byte targetKind = 1,
            ulong targetEntityId = ActorEntityId,
            Guid? targetRuntimeId = null,
            WireText code = null,
            WireText message = null)
        {
            return Wire.Message(RealtimeMessageType.WorldInteractionClosed)
                .Guid(interactionSessionId ?? G(9))
                .U8(targetKind)
                .U64(targetEntityId)
                .Guid(targetRuntimeId ?? G(6))
                .Text(code ?? "target_despawned")
                .Text(message ?? "The target is gone.");
        }
    }
}
