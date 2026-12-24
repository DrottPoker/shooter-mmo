using System;

namespace Mmorpg.Client.Api
{
    [Serializable]
    public sealed class RegisterAccountRequest
    {
        public string email;
        public string username;
        public string password;
    }

    [Serializable]
    public sealed class LoginAccountRequest
    {
        public string login;
        public string password;
    }

    [Serializable]
    public sealed class AuthResponse
    {
        public string accountId;
        public string username;
        public string sessionId;
        public string sessionToken;
        public string expiresAt;
    }

    [Serializable]
    public sealed class AccountProfileResponse
    {
        public string accountId;
        public string email;
        public string username;
        public string createdAt;
    }

    [Serializable]
    public sealed class CreateCharacterRequest
    {
        public string name;
        public CharacterAppearanceRequest appearance;
    }

    // The body model and the look a new character is created with.
    [Serializable]
    public sealed class CharacterAppearanceRequest
    {
        public string bodyModel;
        public CharacterAppearanceChoiceRequest[] choices;
    }

    [Serializable]
    public sealed class CharacterAppearanceChoiceRequest
    {
        public string kind;
        public string slot;
        public string option;
    }

    [Serializable]
    public sealed class CharacterResponse
    {
        public string id;
        public string name;
        public long currency;
        public string createdAt;
        public string bodyModel;
        public int level;
        public CharacterPreviewResponse preview;
    }

    [Serializable]
    public sealed class CharacterPreviewResponse
    {
        public CharacterAppearanceChoiceRequest[] choices;
        public bool headwearLowered;
        public CharacterPreviewItemResponse[] equipment;
    }

    [Serializable]
    public sealed class CharacterPreviewItemResponse
    {
        public string equipmentSlotId;
        public string definitionId;
    }

    // A character's quest log at one quest log revision, for the bundled quest catalog of the
    // named revision, which holds every quest text and rule.
    [Serializable]
    public sealed class CharacterQuestLogResponse
    {
        public string characterId;
        public string questCatalogRevision;
        public long questLogRevision;
        public ActiveQuestResponse[] activeQuests;
        public CompletedQuestResponse[] completedQuests;
    }

    // An active quest at its current step, with the progress of the step's counted objectives.
    [Serializable]
    public sealed class ActiveQuestResponse
    {
        public string questId;
        public string stepId;
        public string acceptedAt;
        public QuestObjectiveProgressResponse[] objectives;
    }

    [Serializable]
    public sealed class QuestObjectiveProgressResponse
    {
        public string objectiveId;
        public int progress;
    }

    [Serializable]
    public sealed class CompletedQuestResponse
    {
        public string questId;
        public int completionCount;
        public string lastCompletedAt;
    }

    // What character creation offers: the kinds of a look with their rules, and every body model,
    // the default first, with its options per kind and slot, the first option of each its default.
    [Serializable]
    public sealed class CharacterAppearanceCatalogResponse
    {
        public CharacterAppearanceKindResponse[] kinds;
        public CharacterBodyModelResponse[] bodyModels;
    }

    [Serializable]
    public sealed class CharacterAppearanceKindResponse
    {
        public string id;
        public bool required;
        public bool changesInGame;
    }

    [Serializable]
    public sealed class CharacterBodyModelResponse
    {
        public string id;
        public CharacterAppearanceOfferResponse[] offers;
    }

    [Serializable]
    public sealed class CharacterAppearanceOfferResponse
    {
        public string kind;
        public string slot;
        public string[] options;
    }

    [Serializable]
    public sealed class ShardResponse
    {
        public string id;
        public string displayName;
        public string worldId;
        public string fleetId;
        public string fleetDisplayName;
        public string regionCode;
        public string ruleSet;
        public bool isOnline;
        public int activePlayers;
        public int capacity;

        // Where the service of the Shard's group answers. ShardGroupAddress reads it.
        public string gameServiceAddress;
    }

    [Serializable]
    public sealed class SimulationEndpointResponse
    {
        public string workerId;
        public string runtimeId;
        public string host;
        public int udpPort;
        public int protocolVersion;
        public string simulationRevision;
        public string collisionRevision;
    }

    // DirectoryService requires the protocol, simulation, World, collision and content fields for a ticket.
    [Serializable]
    public sealed class JoinShardRequest
    {
        public string characterId;
        public int protocolVersion;
        public string simulationRevision;
        public string worldId;
        public string collisionRevision;
        public string contentRevision;
    }

    [Serializable]
    // A join ticket: its public id, which the join request carries over UDP, and the transport
    // key in base64, which never leaves this HTTPS response.
    public sealed class JoinShardResponse
    {
        public ShardResponse shard;
        public SimulationEndpointResponse endpoint;
        public string characterId;
        public string joinTicketId;
        public string transportKey;
        public string expiresAt;
        public long serverTimeUnixMilliseconds;
        public bool isReconnect;
    }

    [Serializable]
    public sealed class ActiveSimulationSessionResponse
    {
        public string simulationSessionId;
        public string accountId;
        public string characterId;
        public string characterName;
        public string shardId;
        public string worldId;
        public string workerId;
        public string workerRuntimeId;
        public string joinedAt;
        public string sessionExpiresAt;
        public bool isReconnect;

        // The accepted ticket's clock sample, independent of the worker's session lifetime.
        [NonSerialized] public long serverTimeUnixMilliseconds;
        [NonSerialized] public double sampledAtRealtime;
    }

    [Serializable]
    public sealed class CharacterInventorySnapshotResponse
    {
        public string characterId;
        public string catalogRevision;
        public long itemStateRevision;
        public ItemContainerSnapshotResponse permanentInventory;
        public EquipmentSlotSnapshotResponse[] equipment;
        public EquippedBagSnapshotResponse equippedBag;
        public ItemContainerSnapshotResponse bank;
        public RecoveryStorageSnapshotResponse recoveryStorage;
        public long carriedWeight;
        public long carryCapacity;
        public int loadRatioBasisPoints;
        public int movementMultiplierBasisPoints;
        public long currency;
    }

    [Serializable]
    public sealed class ItemContainerSnapshotResponse
    {
        public string containerId;
        public string containerType;
        public long revision;
        public int slotCapacity;
        public ItemSlotSnapshotResponse[] slots;
    }

    [Serializable]
    public sealed class ItemSlotSnapshotResponse
    {
        public int slotIndex;
        public string slotKind;
        public string[] acceptedTags;
        public ItemInstanceSnapshotResponse item;
    }

    [Serializable]
    public sealed class EquipmentSlotSnapshotResponse
    {
        public string equipmentSlotId;
        public int sortOrder;
        public ItemInstanceSnapshotResponse item;
    }

    [Serializable]
    public sealed class ItemInstanceSnapshotResponse
    {
        public string itemInstanceId;
        public string definitionId;
        public int quantity;
        public long revision;
        public ItemPolicySummaryResponse[] policies;
    }

    [Serializable]
    public sealed class ItemPolicySummaryResponse
    {
        public string policyKind;
        public string status;
        public string protectionSource;
    }

    [Serializable]
    public sealed class EquippedBagSnapshotResponse
    {
        public ItemInstanceSnapshotResponse item;
        public ItemContainerSnapshotResponse contents;
    }

    [Serializable]
    public sealed class CharacterBankSnapshotResponse
    {
        public string characterId;
        public string catalogRevision;
        public long itemStateRevision;
        public ItemContainerSnapshotResponse bank;
    }

    [Serializable]
    public sealed class CharacterRecoverySnapshotResponse
    {
        public string characterId;
        public string catalogRevision;
        public long itemStateRevision;
        public RecoveryStorageSnapshotResponse recoveryStorage;
    }

    [Serializable]
    public sealed class RecoveryStorageSnapshotResponse
    {
        public string containerId;
        public long revision;
        public RecoveryDeliverySnapshotResponse[] deliveries;
    }

    [Serializable]
    public sealed class RecoveryDeliverySnapshotResponse
    {
        public string deliveryId;
        public long revision;
        public string sourceKind;
        public string createdAt;
        public string availableAt;
        public string expiresAt;
        public string claimedAt;
        public RecoveryDeliveryItemSnapshotResponse[] items;
    }

    [Serializable]
    public sealed class RecoveryDeliveryItemSnapshotResponse
    {
        public int itemOrder;
        public int containerSlotIndex;
        public ItemInstanceSnapshotResponse item;
    }
}
