#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Mmorpg.GameProtocol;

namespace Mmorpg.SharedTests
{
    // Golden wire cases for the pinned realtime protocol version. Compiled into both the Unity
    // EditMode tests and the .NET backend tests, so both runtimes must produce and accept
    // exactly these bytes. Change a vector only together with an intended protocol change
    // and a protocol version bump.
    //
    // Every Verify method returns one line per failure, so a test runner only asserts that
    // the list is empty and the message names every broken case.
    public static partial class RealtimeProtocolGolden
    {
        public const ushort PinnedVersion = 64;
        public const uint PinnedMagic = 0x4F4D4D53;
        private const int HeaderSize = 7;
        private const int PinnedMaximumPacketSize = 1200;

        // Vectors above this size are pinned by length and SHA-256 instead of full hex.
        private const int MaximumInlineVectorSize = 256;

        private static readonly Lazy<Registry> Cases = new Lazy<Registry>(BuildRegistry);

        private static readonly Lazy<Dictionary<RealtimeMessageType, Codec>> Codecs =
            new Lazy<Dictionary<RealtimeMessageType, Codec>>(CreateCodecs);

        // Every message type and variant encodes to its pinned bytes, and decoding those bytes
        // and encoding the result again reproduces them exactly.
        public static IReadOnlyList<string> VerifyVectors()
        {
            var failures = new List<string>();
            var registry = Cases.Value;
            foreach (var vector in registry.Vectors)
            {
                if (!PayloadVectors.TryGetValue(vector.Name, out var pinned))
                {
                    failures.Add($"{vector.Name}: no pinned payload exists.");
                    continue;
                }

                byte[] encoded;
                try
                {
                    encoded = vector.Encode();
                }
                catch (Exception exception)
                {
                    failures.Add($"{vector.Name}: encoding threw {exception.GetType().Name}: {exception.Message}");
                    continue;
                }

                if (!HasHeader(encoded, vector.Type))
                {
                    failures.Add($"{vector.Name}: header is {Hex(encoded.Take(HeaderSize).ToArray())}.");
                    continue;
                }

                var payload = encoded.Skip(HeaderSize).ToArray();
                if (!MatchesPinnedPayload(payload, pinned))
                {
                    failures.Add($"{vector.Name}: payload is {DescribePayload(payload)}, pinned {pinned}.");
                    continue;
                }

                var codec = Codecs.Value[vector.Type];
                var decoded = Decode(codec, encoded, out var decodeFailure);
                if (decodeFailure != null)
                {
                    failures.Add($"{vector.Name}: {decodeFailure}");
                    continue;
                }

                if (!decoded.Ok)
                {
                    failures.Add($"{vector.Name}: its own bytes were rejected.");
                    continue;
                }

                var reencoded = TryEncode(codec, decoded.Value, out var reencodeFailure);
                if (reencoded == null || !reencoded.SequenceEqual(encoded))
                {
                    failures.Add($"{vector.Name}: decoded value encodes as {reencodeFailure ?? Hex(reencoded)}.");
                }
            }

            foreach (var name in PayloadVectors.Keys)
            {
                if (registry.Vectors.All(vector => vector.Name != name))
                {
                    failures.Add($"{name}: pinned payload has no case.");
                }
            }

            // Receivers test against these vectors, so every message type needs one.
            foreach (RealtimeMessageType type in Enum.GetValues(typeof(RealtimeMessageType)))
            {
                if (registry.Vectors.All(vector => vector.Type != type))
                {
                    failures.Add($"{type}: no vector covers the message type.");
                }
            }

            return failures;
        }

        // Every valid vector is rejected when truncated at any byte, extended by one byte,
        // or given another magic, version, or message type, and the type reader agrees.
        public static IReadOnlyList<string> VerifyStructuralRejections()
        {
            var failures = new List<string>();
            foreach (var vector in Cases.Value.Vectors)
            {
                byte[] encoded;
                try
                {
                    encoded = vector.Encode();
                }
                catch (Exception exception)
                {
                    failures.Add($"{vector.Name}: encoding threw {exception.GetType().Name}.");
                    continue;
                }

                var codec = Codecs.Value[vector.Type];
                for (var length = 0; length < encoded.Length; length++)
                {
                    ExpectRejected(failures, codec, $"{vector.Name} truncated to {length} bytes", encoded.Take(length).ToArray());
                }

                ExpectRejected(failures, codec, $"{vector.Name} with a trailing byte", encoded.Concat(new byte[] { 0 }).ToArray());
                if (encoded.Length <= PinnedMaximumPacketSize)
                {
                    var oversized = new byte[PinnedMaximumPacketSize + 1];
                    Array.Copy(encoded, oversized, encoded.Length);
                    ExpectRejected(failures, codec, $"{vector.Name} padded above the packet limit", oversized);
                }

                for (var index = 0; index < 4; index++)
                {
                    var corrupted = (byte[])encoded.Clone();
                    corrupted[index] ^= 0xFF;
                    ExpectRejected(failures, codec, $"{vector.Name} with magic byte {index} flipped", corrupted);
                    ExpectTypeUnreadable(failures, $"{vector.Name} with magic byte {index} flipped", corrupted);
                }

                foreach (var version in new[] { PinnedVersion - 1, PinnedVersion + 1, 0, ushort.MaxValue })
                {
                    var corrupted = (byte[])encoded.Clone();
                    corrupted[4] = (byte)version;
                    corrupted[5] = (byte)(version >> 8);
                    ExpectRejected(failures, codec, $"{vector.Name} with version {version}", corrupted);
                    ExpectTypeUnreadable(failures, $"{vector.Name} with version {version}", corrupted);
                }

                for (var type = 0; type <= byte.MaxValue; type++)
                {
                    if (type == (byte)vector.Type)
                    {
                        continue;
                    }

                    var corrupted = (byte[])encoded.Clone();
                    corrupted[6] = (byte)type;
                    ExpectRejected(failures, codec, $"{vector.Name} with message type {type}", corrupted);
                }

                if (!RealtimeProtocol.TryReadMessageType(encoded, out var readType) || readType != vector.Type)
                {
                    failures.Add($"{vector.Name}: the message type reader did not return {vector.Type}.");
                }
            }

            return failures;
        }

        // Hand-built packets that probe every field rule: accepted canonical packets, accepted
        // packets that today's decoder normalizes, and packets that must be rejected.
        public static IReadOnlyList<string> VerifyDecodeCases()
        {
            var failures = new List<string>();
            foreach (var decodeCase in Cases.Value.DecodeCases)
            {
                var codec = Codecs.Value[decodeCase.Type];
                var data = decodeCase.Packet.ToArray();
                var decoded = Decode(codec, data, out var decodeFailure);
                if (decodeFailure != null)
                {
                    failures.Add($"{decodeCase.Name}: {decodeFailure}");
                    continue;
                }

                switch (decodeCase.Expectation)
                {
                    case DecodeExpectation.Rejected:
                        if (decoded.Ok)
                        {
                            failures.Add($"{decodeCase.Name}: was accepted.");
                        }

                        break;
                    case DecodeExpectation.Accepted:
                    case DecodeExpectation.AcceptedAs:
                        if (!decoded.Ok)
                        {
                            failures.Add($"{decodeCase.Name}: was rejected.");
                            break;
                        }

                        var expected = decodeCase.Expectation == DecodeExpectation.Accepted
                            ? data
                            : decodeCase.Canonical.ToArray();
                        var reencoded = TryEncode(codec, decoded.Value, out var reencodeFailure);
                        if (reencoded == null || !reencoded.SequenceEqual(expected))
                        {
                            failures.Add(
                                $"{decodeCase.Name}: decoded value encodes as {reencodeFailure ?? Hex(reencoded)}, expected {Hex(expected)}.");
                        }

                        break;
                    case DecodeExpectation.AcceptedUnencodable:
                        if (!decoded.Ok)
                        {
                            failures.Add($"{decodeCase.Name}: was rejected.");
                        }

                        break;
                }
            }

            return failures;
        }

        // Invalid values fail before anything is sent: ArgumentException for invalid values
        // and InvalidOperationException for packets above the packet limit.
        public static IReadOnlyList<string> VerifyEncodeRejections()
        {
            var failures = new List<string>();
            foreach (var rejection in Cases.Value.EncodeRejections)
            {
                try
                {
                    var bytes = rejection.Encode();
                    failures.Add($"{rejection.Name}: encoded {bytes.Length} bytes.");
                }
                catch (Exception exception)
                {
                    if (!rejection.ExpectedException.IsInstanceOfType(exception))
                    {
                        failures.Add(
                            $"{rejection.Name}: threw {exception.GetType().Name}, expected {rejection.ExpectedException.Name}.");
                    }
                }
            }

            return failures;
        }

        // Constants, enum values, and the message type reader that the wire depends on.
        public static IReadOnlyList<string> VerifyConstants()
        {
            var failures = new List<string>();
            Expect(failures, "Version", RealtimeProtocol.Version, PinnedVersion);
            Expect(failures, "ConnectionKey", RealtimeProtocol.ConnectionKey, "Mmorpg.Realtime.v9");
            Expect(failures, "MaximumPacketSize", RealtimeProtocol.MaximumPacketSize, PinnedMaximumPacketSize);
            Expect(failures, "MaximumUnreliablePacketSize", RealtimeProtocol.MaximumUnreliablePacketSize, 1023);
            Expect(failures, "SessionChannel", RealtimeProtocol.SessionChannel, (byte)0);
            Expect(failures, "MovementInputChannel", RealtimeProtocol.MovementInputChannel, (byte)1);
            Expect(failures, "WorldChannel", RealtimeProtocol.WorldChannel, (byte)2);
            Expect(failures, "OwnerChannel", RealtimeProtocol.OwnerChannel, (byte)3);
            Expect(failures, "UnreliableReceiveChannel", RealtimeProtocol.UnreliableReceiveChannel, (byte)0);
            Expect(failures, "ChannelCount", RealtimeProtocol.ChannelCount, (byte)5);
            Expect(failures, "SocialChannel", RealtimeProtocol.SocialChannel, (byte)4);
            Expect(failures, "Limits.MaximumPartyMembers", RealtimeProtocolLimits.MaximumPartyMembers, 4);
            Expect(failures, "Limits.MaximumPartyNameLength", RealtimeProtocolLimits.MaximumPartyNameLength, 48);
            Expect(failures, "MaximumInputBatchSize", RealtimeProtocol.MaximumInputBatchSize, 4);
            Expect(failures, "OwnerSimulationSnapshotPacketSize", RealtimeProtocol.OwnerSimulationSnapshotPacketSize, 54);
            Expect(failures, "MaximumSnapshotEntitiesPerChunk", RealtimeProtocol.MaximumSnapshotEntitiesPerChunk, 124);
            Expect(failures, "SimulationSnapshotPacketHeaderSize", RealtimeProtocol.SimulationSnapshotPacketHeaderSize, 24);
            Expect(failures, "SnapshotRecordSize", RealtimeProtocol.SnapshotRecordSize, 8);
            Expect(failures, "Limits.MaximumIdentifierLength", RealtimeProtocolLimits.MaximumIdentifierLength, 128);
            Expect(failures, "Limits.MaximumNameLength", RealtimeProtocolLimits.MaximumNameLength, 128);
            Expect(failures, "Limits.MaximumEquipmentSlotIdLength", RealtimeProtocolLimits.MaximumEquipmentSlotIdLength, 64);
            Expect(failures, "Limits.MaximumSlotTagLength", RealtimeProtocolLimits.MaximumSlotTagLength, 64);
            Expect(failures, "Limits.MaximumSlotTags", RealtimeProtocolLimits.MaximumSlotTags, 16);
            Expect(failures, "Limits.MaximumDefinitionIdLength", RealtimeProtocolLimits.MaximumDefinitionIdLength, 128);
            Expect(failures, "Limits.MaximumMovementPathWaypoints", RealtimeProtocolLimits.MaximumMovementPathWaypoints, 32);
            Expect(failures, "Limits.MaximumCorpsePresentationKeyLength", RealtimeProtocolLimits.MaximumCorpsePresentationKeyLength, 128);
            Expect(failures, "Limits.MaximumCorpseSectionSlotCapacity", RealtimeProtocolLimits.MaximumCorpseSectionSlotCapacity, 512);
            Expect(failures, "Limits.MaximumCombatEventsPerBatch", RealtimeProtocolLimits.MaximumCombatEventsPerBatch, 32);
            Expect(failures, "Limits.MaximumAbilityCooldowns", RealtimeProtocolLimits.MaximumAbilityCooldowns, 64);
            Expect(failures, "Limits.MaximumConsumableCooldowns", RealtimeProtocolLimits.MaximumConsumableCooldowns, 16);
            Expect(failures, "Limits.MaximumCooldownGroupLength", RealtimeProtocolLimits.MaximumCooldownGroupLength, 64);
            Expect(failures, "Limits.MaximumAppearanceKindLength", RealtimeProtocolLimits.MaximumAppearanceKindLength, 32);
            Expect(failures, "Limits.MaximumAppearanceSlotLength", RealtimeProtocolLimits.MaximumAppearanceSlotLength, 32);
            Expect(failures, "Limits.MaximumAppearanceNameLength", RealtimeProtocolLimits.MaximumAppearanceNameLength, 64);
            Expect(failures, "Limits.MaximumAppearanceChoices", RealtimeProtocolLimits.MaximumAppearanceChoices, 16);
            Expect(failures, "Limits.MaximumVisibleEquipment", RealtimeProtocolLimits.MaximumVisibleEquipment, 8);
            Expect(failures, "Limits.AbilityBarSlotCount", RealtimeProtocolLimits.AbilityBarSlotCount, 10);
            Expect(failures, "Limits.ActionBarSlotCount", RealtimeProtocolLimits.ActionBarSlotCount, 10);
            Expect(failures, "Limits.MinimumAdminSpeedPercent", RealtimeProtocolLimits.MinimumAdminSpeedPercent, 100);
            Expect(failures, "Limits.MaximumAdminSpeedPercent", RealtimeProtocolLimits.MaximumAdminSpeedPercent, 1000);
            Expect(failures, "Limits.MaximumAdminCharacterLevel", RealtimeProtocolLimits.MaximumAdminCharacterLevel, 10000);
            Expect(failures, "Limits.MaximumQuestLogChanges", RealtimeProtocolLimits.MaximumQuestLogChanges, 8);
            Expect(failures, "Limits.MaximumQuestObjectives", RealtimeProtocolLimits.MaximumQuestObjectives, 8);
            Expect(failures, "Limits.MaximumQuestObjectiveProgress", RealtimeProtocolLimits.MaximumQuestObjectiveProgress, 1000);
            Expect(failures, "Limits.MaximumCharacterStats", RealtimeProtocolLimits.MaximumCharacterStats, 32);

            ExpectEnum<RealtimeMessageType>(
                failures,
                "JoinRequest=1 JoinAccepted=2 JoinRejected=3 LeaveRequest=4 LeaveAccepted=5 LeaveRejected=6 "
                + "ServerDisconnect=7 MovementInputBatch=8 SimulationSnapshot=9 EntitySpawn=10 EntityDespawn=11 "
                + "CarryStateChanged=12 ItemOperationIntent=13 ItemOperationResult=14 CorpsePresenceSnapshotChunk=15 "
                + "CorpseInteractionIntent=16 CorpseInteractionResult=17 CorpseViewStateChunk=18 CorpseViewClosed=19 "
                + "WorldActorSpawn=20 WorldActorState=21 WorldActorDespawn=22 WorldInteractionIntent=23 "
                + "WorldInteractionOpened=24 WorldInteractionResult=25 WorldInteractionClosed=26 OwnerSimulationSnapshot=27 "
                + "GatheringState=28 CombatIntent=29 CombatIntentResult=30 CombatantState=31 CombatEventBatch=32 "
                + "OwnerCombatState=33 OwnerItemQuantityChanged=34 OwnerItemStateChanged=35 EntityAppearanceChanged=36 "
                + "AppearanceIntent=37 AppearanceIntentResult=38 AdminIntent=39 AdminIntentResult=40 AdminStateChanged=41 "
                + "QuestIntent=42 QuestIntentResult=43 QuestLogChanged=44 QuestDropInCorpse=45 "
                + "GameServiceAvailabilityChanged=46 OwnerProgressionChanged=47 EntityLeveledUp=48 OwnerCharacterStats=49 "
                + "OwnerPlaceTransition=50 AbilityIntent=51 AbilityIntentResult=52 OwnerAbilityState=53 "
                + "AbilityBarIntent=54 AbilityBarIntentResult=55 OwnerAbilityBar=56 ActionBarIntent=57 "
                + "ActionBarIntentResult=58 OwnerActionBar=59 "
                + "PartyIntent=60 PartyState=61 PartyInvitation=62 PartyNotice=63 PartyLootRoll=64 "
                + "ChatSend=65 ChatMessage=66 ChatResult=67 ChatSilence=68 EntityToolChanged=69");
            ExpectEnum<RealtimeChatChannel>(failures, "Say=1 Party=2 Shard=3");
            ExpectEnum<RealtimeChatOutcome>(failures, "Sent=1 InvalidText=2 NoParty=3 SlowDown=4 NewAccount=5 ShardBusy=6 Muted=7 Silenced=8 Cleared=9 Unavailable=10 Unmuted=11");
            ExpectEnum<RealtimePartyIntentKind>(failures, "Invite=1 Accept=2 Decline=3 Leave=4 Remove=5 Promote=6 Roll=7 Pass=8");
            ExpectEnum<RealtimePartyLootStatus>(failures, "Open=1 Answered=2 Won=3 Lost=4");
            ExpectEnum<RealtimePartyNoticeKind>(failures,
                "Invited=1 Declined=2 Expired=3 Unavailable=4 AlreadyGrouped=5 Full=6 "
                + "LeaderOnly=7 Throttled=8 Removed=9 Disbanded=10 Busy=11");
            ExpectEnum<RealtimeEntityKind>(failures, "Player=1");
            ExpectEnum<RealtimeItemOperationKind>(
                failures,
                "Relocate=1 Equip=2 Unequip=3 SplitStack=4 MergeStacks=5 Destroy=6 ClaimRecoveryDelivery=7 SwapContainerItems=8 Use=9");
            ExpectEnum<RealtimeCorpseInteractionKind>(
                failures,
                "Open=1 Close=2 Refresh=3 LootItem=4 LootPartialStack=5 SwapBag=6 DepositItem=7 DepositPartialStack=8 "
                + "MoveItem=9 MovePartialStack=10 LootToEquipment=11 LootAll=12");
            ExpectEnum<RealtimeCorpseViewUpdateKind>(failures, "Snapshot=1 Delta=2");
            ExpectEnum<RealtimeWorldActorKind>(failures, "Npc=1 Mob=2 ResourceNode=3");
            ExpectEnum<RealtimeWorldActorDisposition>(failures, "Friendly=1 Neutral=2 Hostile=3");
            ExpectEnum<RealtimeWorldActorAggression>(failures, "None=0 Aggressive=1 Defensive=2 Passive=3");
            ExpectEnum<RealtimeWorldActorActivityTier>(failures, "EventDriven=1 Dormant=2 Active=3");
            ExpectEnum<RealtimeWorldInteractionTargetKind>(failures, "WorldActor=1 Corpse=2");
            ExpectEnum<RealtimeWorldInteractionOperationKind>(failures, "Open=1 Close=2 CapabilityAction=3");
            ExpectEnum<RealtimeWorldActorCapabilityKind>(
                failures,
                "Dialogue=1 Vendor=2 Crafting=5 Insurance=6 Trainer=7 Bank=8 RecoveryStorage=9 Gathering=10 Quests=11");
            ExpectEnum<RealtimeCapabilityActionKind>(
                failures,
                "None=0 ApplyInsurance=1 RemoveInsurance=2 AcceptQuest=3 VendorPurchase=5 VendorSale=6 "
                + "StartGathering=7 RegrantQuestItems=8 TalkToQuestNpc=9 DeliverQuestItems=10 TurnInQuest=11");
            ExpectEnum<RealtimeGatheringStateKind>(failures, "Started=1 Yielded=2 Stopped=3");
            ExpectEnum<RealtimeCombatIntentKind>(failures, "AttackTarget=1 ClearTarget=2");
            ExpectEnum<RealtimeAppearanceIntentKind>(failures, "LowerHeadwear=1 RaiseHeadwear=2 SetDevelopmentLook=3");
            ExpectEnum<RealtimeAdminIntentKind>(
                failures,
                "SetMovementSpeed=1 Teleport=2 RestoreHealth=3 SetInvulnerable=4 SetLevel=5 GrantExperience=6 "
                + "GrantCurrency=7");
            ExpectEnum<RealtimeProgressionChangeReason>(failures, "Snapshot=1 MobKill=2 QuestReward=3 Admin=4");
            ExpectEnum<RealtimeQuestIntentKind>(
                failures,
                "Abandon=1 AdminAccept=2 AdminCompleteObjective=3 AdminCompleteStep=4 AdminMakeReady=5 AdminReset=6 "
                + "AdminResetChain=7 AdminResetAll=8");
            ExpectEnum<RealtimeCombatLifeState>(failures, "Alive=1 Dead=2 Evading=3");
            ExpectEnum<RealtimeCombatAttackStatus>(
                failures,
                "Idle=1 Attacking=2 Moving=3 OutOfRange=4 LineOfSightBlocked=5 EquipmentLockout=6 WeaponMissing=7 "
                + "AmmunitionMissing=8 AmmunitionIncompatible=9 Dead=10 NotEnoughMana=11");
            ExpectEnum<RealtimeCombatAttackStyle>(failures, "Melee=1 Ranged=2 Magic=3");
            ExpectEnum<RealtimeCombatAttackHand>(failures, "MainHand=1 OffHand=2");
            ExpectEnum<RealtimeCombatEventKind>(
                failures,
                "AttackReleased=1 Hit=2 Died=3 AttackStarted=4 AttackCancelled=5 AbilityStarted=6 AbilityReleased=7 "
                + "AbilityCancelled=8 Healed=9");
            ExpectEnum<RealtimeCombatDamageType>(failures, "Normal=1 Fire=2 Cold=3 Nature=4 Shadow=5");
            ExpectEnum<RealtimeItemQuantityChangeReason>(failures, "AmmunitionConsumed=1");

            var minimal = Wire.Message(RealtimeMessageType.LeaveAccepted).ToArray();
            Expect(failures, "LeaveAccepted header", Hex(minimal), "53 4d 4d 4f 40 00 05");
            ExpectTypeReader(failures, "null packet", null, false, default);
            ExpectTypeReader(failures, "six bytes", minimal.Take(6).ToArray(), false, default);
            ExpectTypeReader(failures, "header only", minimal, true, RealtimeMessageType.LeaveAccepted);
            ExpectTypeReader(failures, "type 0", Wire.Header(0).ToArray(), false, default);
            ExpectTypeReader(failures, "type 70", Wire.Header(70).ToArray(), false, default);
            ExpectTypeReader(failures, "type 69", Wire.Header(69).ToArray(), true, RealtimeMessageType.EntityToolChanged);
            ExpectTypeReader(failures, "type 67", Wire.Header(67).ToArray(), true, RealtimeMessageType.ChatResult);
            ExpectTypeReader(failures, "type 66", Wire.Header(66).ToArray(), true, RealtimeMessageType.ChatMessage);
            ExpectTypeReader(failures, "type 65", Wire.Header(65).ToArray(), true, RealtimeMessageType.ChatSend);
            ExpectTypeReader(failures, "type 64", Wire.Header(64).ToArray(), true, RealtimeMessageType.PartyLootRoll);
            ExpectTypeReader(failures, "type 63", Wire.Header(63).ToArray(), true, RealtimeMessageType.PartyNotice);
            ExpectTypeReader(failures, "type 62", Wire.Header(62).ToArray(), true, RealtimeMessageType.PartyInvitation);
            ExpectTypeReader(failures, "type 61", Wire.Header(61).ToArray(), true, RealtimeMessageType.PartyState);
            ExpectTypeReader(failures, "type 60", Wire.Header(60).ToArray(), true, RealtimeMessageType.PartyIntent);
            ExpectTypeReader(failures, "type 59", Wire.Header(59).ToArray(), true, RealtimeMessageType.OwnerActionBar);
            ExpectTypeReader(failures, "type 58", Wire.Header(58).ToArray(), true, RealtimeMessageType.ActionBarIntentResult);
            ExpectTypeReader(failures, "type 57", Wire.Header(57).ToArray(), true, RealtimeMessageType.ActionBarIntent);
            ExpectTypeReader(failures, "type 56", Wire.Header(56).ToArray(), true, RealtimeMessageType.OwnerAbilityBar);
            ExpectTypeReader(failures, "type 55", Wire.Header(55).ToArray(), true, RealtimeMessageType.AbilityBarIntentResult);
            ExpectTypeReader(failures, "type 54", Wire.Header(54).ToArray(), true, RealtimeMessageType.AbilityBarIntent);
            ExpectTypeReader(failures, "type 53", Wire.Header(53).ToArray(), true, RealtimeMessageType.OwnerAbilityState);
            ExpectTypeReader(failures, "type 52", Wire.Header(52).ToArray(), true, RealtimeMessageType.AbilityIntentResult);
            ExpectTypeReader(failures, "type 51", Wire.Header(51).ToArray(), true, RealtimeMessageType.AbilityIntent);
            ExpectTypeReader(failures, "type 50", Wire.Header(50).ToArray(), true, RealtimeMessageType.OwnerPlaceTransition);
            ExpectTypeReader(failures, "type 49", Wire.Header(49).ToArray(), true, RealtimeMessageType.OwnerCharacterStats);
            ExpectTypeReader(failures, "type 48", Wire.Header(48).ToArray(), true, RealtimeMessageType.EntityLeveledUp);
            ExpectTypeReader(failures, "type 47", Wire.Header(47).ToArray(), true, RealtimeMessageType.OwnerProgressionChanged);
            ExpectTypeReader(failures, "type 46", Wire.Header(46).ToArray(), true, RealtimeMessageType.GameServiceAvailabilityChanged);
            ExpectTypeReader(failures, "type 45", Wire.Header(45).ToArray(), true, RealtimeMessageType.QuestDropInCorpse);
            ExpectTypeReader(failures, "type 44", Wire.Header(44).ToArray(), true, RealtimeMessageType.QuestLogChanged);
            ExpectTypeReader(failures, "type 41", Wire.Header(41).ToArray(), true, RealtimeMessageType.AdminStateChanged);
            ExpectTypeReader(failures, "type 36", Wire.Header(36).ToArray(), true, RealtimeMessageType.EntityAppearanceChanged);
            ExpectTypeReader(failures, "type 255", Wire.Header(255).ToArray(), false, default);
            ExpectTypeReader(failures, "type 27", Wire.Header(27).ToArray(), true, RealtimeMessageType.OwnerSimulationSnapshot);
            ExpectTypeReader(failures, "type 28", Wire.Header(28).ToArray(), true, RealtimeMessageType.GatheringState);
            ExpectTypeReader(failures, "type 34", Wire.Header(34).ToArray(), true, RealtimeMessageType.OwnerItemQuantityChanged);

            // The type reader looks at the header only, so any payload length is fine.
            ExpectTypeReader(
                failures,
                "header with an oversized payload",
                Wire.Header(1).Bytes(new byte[PinnedMaximumPacketSize]).ToArray(),
                true,
                RealtimeMessageType.JoinRequest);
            return failures;
        }

        // The packet of every vector by name, for tests of a receiver that must accept every
        // message type, such as the headless simulation bot.
        public static IReadOnlyDictionary<string, byte[]> EncodeVectors()
        {
            return Cases.Value.Vectors.ToDictionary(
                vector => vector.Name,
                vector => vector.Encode(),
                StringComparer.Ordinal);
        }

        // Prints the payload of every vector in the layout of RealtimeProtocolGoldenVectors.cs.
        // Use it only to pin an intended protocol change, never to make a failing test pass.
        public static string FormatPinnedPayloads()
        {
            var builder = new StringBuilder();
            foreach (var vector in Cases.Value.Vectors.OrderBy(vector => vector.Name, StringComparer.Ordinal))
            {
                var payload = vector.Encode().Skip(HeaderSize).ToArray();
                builder.Append("            [\"").Append(vector.Name).Append("\"] =");
                if (payload.Length > MaximumInlineVectorSize)
                {
                    builder.Append(" \"").Append(DescribePayload(payload)).Append("\",\n");
                    continue;
                }

                if (payload.Length == 0)
                {
                    builder.Append(" \"\",\n");
                    continue;
                }

                for (var offset = 0; offset < payload.Length; offset += 16)
                {
                    var line = Hex(payload.Skip(offset).Take(16).ToArray());
                    builder.Append(offset == 0 ? "\n                \"" : " +\n                \"").Append(line);
                    builder.Append(offset + 16 < payload.Length ? " \"" : "\"");
                }

                builder.Append(",\n");
            }

            return builder.ToString();
        }

        private static Registry BuildRegistry()
        {
            var registry = new Registry();
            RegisterSession(registry);
            RegisterMovement(registry);
            RegisterReplication(registry);
            RegisterItems(registry);
            RegisterWorldActors(registry);
            RegisterCorpses(registry);
            RegisterCombat(registry);
            RegisterAdmin(registry);
            RegisterQuests(registry);
            RegisterProgression(registry);
            RegisterSocial(registry);
            return registry;
        }

        private static bool HasHeader(byte[] packet, RealtimeMessageType type)
        {
            return packet.Length >= HeaderSize
                && packet.Take(HeaderSize).SequenceEqual(Wire.Message(type).ToArray());
        }

        private static bool MatchesPinnedPayload(byte[] payload, string pinned)
        {
            return string.Equals(DescribePayload(payload), NormalizePinned(pinned), StringComparison.Ordinal);
        }

        private static string NormalizePinned(string pinned)
        {
            return pinned.StartsWith("sha256:", StringComparison.Ordinal)
                ? pinned
                : string.Join(" ", pinned.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
        }

        private static string DescribePayload(byte[] payload)
        {
            if (payload.Length <= MaximumInlineVectorSize)
            {
                return Hex(payload);
            }

            using (var sha = SHA256.Create())
            {
                return "sha256:" + payload.Length + ":"
                    + string.Concat(sha.ComputeHash(payload).Select(value => value.ToString("x2")));
            }
        }

        private static string Hex(byte[] bytes)
        {
            return bytes == null
                ? "<null>"
                : string.Join(" ", bytes.Select(value => value.ToString("x2")));
        }

        private static Decoded Decode(Codec codec, byte[] data, out string failure)
        {
            failure = null;
            try
            {
                return codec.Decode(data);
            }
            catch (Exception exception)
            {
                failure = $"decoding threw {exception.GetType().Name}: {exception.Message}";
                return Decoded.Rejected;
            }
        }

        private static byte[] TryEncode(Codec codec, object value, out string failure)
        {
            failure = null;
            try
            {
                return codec.Encode(value);
            }
            catch (Exception exception)
            {
                failure = $"<encoding threw {exception.GetType().Name}>";
                return null;
            }
        }

        private static void ExpectRejected(List<string> failures, Codec codec, string name, byte[] data)
        {
            var decoded = Decode(codec, data, out var failure);
            if (failure != null)
            {
                failures.Add($"{name}: {failure}");
            }
            else if (decoded.Ok)
            {
                failures.Add($"{name}: was accepted.");
            }
        }

        private static void ExpectTypeUnreadable(List<string> failures, string name, byte[] data)
        {
            if (RealtimeProtocol.TryReadMessageType(data, out _))
            {
                failures.Add($"{name}: the message type reader accepted the header.");
            }
        }

        private static void ExpectTypeReader(
            List<string> failures,
            string name,
            byte[] data,
            bool expectedResult,
            RealtimeMessageType expectedType)
        {
            var result = RealtimeProtocol.TryReadMessageType(data, out var type);
            if (result != expectedResult || (result && type != expectedType))
            {
                failures.Add($"Type reader with {name}: returned {result} and {type}.");
            }
        }

        private static void Expect<T>(List<string> failures, string name, T actual, T expected)
        {
            if (!EqualityComparer<T>.Default.Equals(actual, expected))
            {
                failures.Add($"{name}: is {actual}, pinned {expected}.");
            }
        }

        private static void ExpectEnum<TEnum>(List<string> failures, string pinned)
            where TEnum : struct, Enum
        {
            var actual = string.Join(
                " ",
                Enum.GetValues(typeof(TEnum))
                    .Cast<TEnum>()
                    .Select(value => value + "=" + Convert.ToInt64(value)));
            Expect(failures, typeof(TEnum).Name, actual, pinned);
        }

        private static Guid G(int seed)
        {
            var bytes = new byte[16];
            for (var index = 0; index < bytes.Length; index++)
            {
                bytes[index] = (byte)((seed * 16) + index);
            }

            return new Guid(bytes);
        }

        private static string Repeat(string value, int count)
        {
            return string.Concat(Enumerable.Repeat(value, count));
        }

        private enum DecodeExpectation
        {
            Accepted,
            AcceptedAs,
            AcceptedUnencodable,
            Rejected
        }

        private readonly struct Decoded
        {
            public static readonly Decoded Rejected = new Decoded(false, null);

            public Decoded(bool ok, object value)
            {
                Ok = ok;
                Value = value;
            }

            public bool Ok { get; }

            public object Value { get; }
        }

        private sealed class Codec
        {
            public Codec(Func<byte[], Decoded> decode, Func<object, byte[]> encode)
            {
                Decode = decode;
                Encode = encode;
            }

            public Func<byte[], Decoded> Decode { get; }

            public Func<object, byte[]> Encode { get; }
        }

        private sealed class VectorCase
        {
            public VectorCase(string name, RealtimeMessageType type, Func<byte[]> encode)
            {
                Name = name;
                Type = type;
                Encode = encode;
            }

            public string Name { get; }

            public RealtimeMessageType Type { get; }

            public Func<byte[]> Encode { get; }
        }

        private sealed class DecodeCase
        {
            public DecodeCase(string name, DecodeExpectation expectation, Wire packet, Wire canonical)
            {
                Name = name;
                Expectation = expectation;
                Packet = packet;
                Canonical = canonical;
            }

            public string Name { get; }

            public RealtimeMessageType Type => Packet.Type;

            public DecodeExpectation Expectation { get; }

            public Wire Packet { get; }

            public Wire Canonical { get; }
        }

        private sealed class EncodeRejection
        {
            public EncodeRejection(string name, Type expectedException, Func<byte[]> encode)
            {
                Name = name;
                ExpectedException = expectedException;
                Encode = encode;
            }

            public string Name { get; }

            public Type ExpectedException { get; }

            public Func<byte[]> Encode { get; }
        }

        private sealed class Registry
        {
            // Names are unique per kind of case, so a decode case and an encode rejection may share one.
            private readonly HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);

            public List<VectorCase> Vectors { get; } = new List<VectorCase>();

            public List<DecodeCase> DecodeCases { get; } = new List<DecodeCase>();

            public List<EncodeRejection> EncodeRejections { get; } = new List<EncodeRejection>();

            // A valid message whose encoding is pinned in RealtimeProtocolGoldenVectors.cs.
            public void Vector(string name, RealtimeMessageType type, Func<byte[]> encode)
            {
                Vectors.Add(new VectorCase(Unique("vector " + name, name), type, encode));
            }

            // A canonical packet that decodes and encodes back to the same bytes.
            public void Accepts(string name, Wire packet)
            {
                DecodeCases.Add(new DecodeCase(Unique("decode " + name, name), DecodeExpectation.Accepted, packet, null));
            }

            // A non-canonical packet that decodes and encodes back to the canonical bytes.
            public void AcceptsAs(string name, Wire packet, Wire canonical)
            {
                DecodeCases.Add(new DecodeCase(Unique("decode " + name, name), DecodeExpectation.AcceptedAs, packet, canonical));
            }

            // A packet that decodes although its value cannot be encoded again.
            public void AcceptsUnencodable(string name, Wire packet)
            {
                DecodeCases.Add(new DecodeCase(Unique("decode " + name, name), DecodeExpectation.AcceptedUnencodable, packet, null));
            }

            public void Rejects(string name, Wire packet)
            {
                DecodeCases.Add(new DecodeCase(Unique("decode " + name, name), DecodeExpectation.Rejected, packet, null));
            }

            public void RejectsEncode(string name, Func<byte[]> encode)
            {
                EncodeRejections.Add(new EncodeRejection(Unique("encode " + name, name), typeof(ArgumentException), encode));
            }

            public void RejectsOversize(string name, Func<byte[]> encode)
            {
                EncodeRejections.Add(new EncodeRejection(Unique("encode " + name, name), typeof(InvalidOperationException), encode));
            }

            private string Unique(string key, string name)
            {
                if (!names.Add(key))
                {
                    throw new InvalidOperationException($"Golden case '{key}' is registered twice.");
                }

                return name;
            }
        }

        // UTF-8 text as the wire carries it: a declared byte length followed by bytes.
        private sealed class WireText
        {
            private WireText(byte[] bytes, int declaredLength)
            {
                Bytes = bytes;
                DeclaredLength = declaredLength;
            }

            public byte[] Bytes { get; }

            public int DeclaredLength { get; }

            public static implicit operator WireText(string value)
            {
                var bytes = Encoding.UTF8.GetBytes(value);
                return new WireText(bytes, bytes.Length);
            }

            public static WireText Raw(params byte[] bytes)
            {
                return new WireText(bytes, bytes.Length);
            }

            public static WireText Declared(int declaredLength, params byte[] bytes)
            {
                return new WireText(bytes, declaredLength);
            }
        }

        // Builds packets byte by byte without the protocol implementation, so decode cases
        // describe the layout independently of the code under test. Little-endian throughout.
        private sealed class Wire
        {
            private readonly List<byte> bytes = new List<byte>();

            private Wire(RealtimeMessageType type)
            {
                Type = type;
            }

            public RealtimeMessageType Type { get; }

            public static Wire Message(RealtimeMessageType type)
            {
                return Header((byte)type);
            }

            public static Wire Header(byte type)
            {
                return new Wire((RealtimeMessageType)type).U32(PinnedMagic).U16(PinnedVersion).U8(type);
            }

            public static Wire Fragment()
            {
                return new Wire(default);
            }

            public Wire U8(byte value)
            {
                bytes.Add(value);
                return this;
            }

            public Wire Bool(bool value)
            {
                return U8(value ? (byte)1 : (byte)0);
            }

            public Wire U16(ushort value)
            {
                return Little(value, 2);
            }

            public Wire U32(uint value)
            {
                return Little(value, 4);
            }

            public Wire U64(ulong value)
            {
                return Little(value, 8);
            }

            // Seven bits per byte, the lowest first; every byte but the last has its high bit set.
            public Wire Variable(ulong value)
            {
                for (; value >= 128; value /= 128)
                {
                    U8((byte)(128 + (value % 128)));
                }

                return U8((byte)value);
            }

            public Wire I16(short value)
            {
                return Little(unchecked((ushort)value), 2);
            }

            // The low three bytes of a 24-bit signed value.
            public Wire I24(int value)
            {
                return Little(unchecked((uint)value) & 0xFFFFFF, 3);
            }

            public Wire I32(int value)
            {
                return Little(unchecked((uint)value), 4);
            }

            public Wire I64(long value)
            {
                return Little(unchecked((ulong)value), 8);
            }

            public Wire F32(float value)
            {
                var raw = BitConverter.GetBytes(value);
                if (!BitConverter.IsLittleEndian)
                {
                    Array.Reverse(raw);
                }

                return Bytes(raw);
            }

            public Wire F32Bits(uint bits)
            {
                return U32(bits);
            }

            // Raw bits when given, which is how NaN payloads and infinities are written.
            public Wire F32Or(float value, uint? bits)
            {
                return bits.HasValue ? U32(bits.Value) : F32(value);
            }

            public Wire Guid(Guid value)
            {
                return Bytes(value.ToByteArray());
            }

            public Wire Text(WireText value)
            {
                return U16((ushort)value.DeclaredLength).Bytes(value.Bytes);
            }

            public Wire Bytes(byte[] value)
            {
                bytes.AddRange(value);
                return this;
            }

            public Wire Append(Wire fragment)
            {
                bytes.AddRange(fragment.bytes);
                return this;
            }

            public byte[] ToArray()
            {
                return bytes.ToArray();
            }

            private Wire Little(ulong value, int size)
            {
                for (var index = 0; index < size; index++)
                {
                    bytes.Add((byte)(value >> (8 * index)));
                }

                return this;
            }
        }
    }
}
