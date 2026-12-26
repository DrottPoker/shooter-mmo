#nullable disable
using System;
using System.Collections.Generic;

namespace Mmorpg.SharedTests
{
    public static partial class RealtimeProtocolGolden
    {
        // Payload bytes after the seven-byte header, pinned from protocol version 19.
        private static readonly Dictionary<string, string> PayloadVectors = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Admin/AdminIntent/grant currency"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "07 90 d0 03 00 00 00 00 00",
            ["Admin/AdminIntent/grant experience"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "06 dc 05 00 00 00 00 00 00",
            ["Admin/AdminIntent/restore health"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "03",
            ["Admin/AdminIntent/set invulnerable"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "04 01",
            ["Admin/AdminIntent/set level"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "05 3c 00",
            ["Admin/AdminIntent/set movement speed"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "01 2c 01",
            ["Admin/AdminIntent/teleport"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "02 00 00 48 41 00 00 80 be 00 00 96 43",
            ["Admin/AdminIntentResult/accepted"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "02 01",
            ["Admin/AdminIntentResult/rejected"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "01 00 14 00 61 64 6d 69 6e 5f 74 6f 6f 6c 73 5f " +
                "64 69 73 61 62 6c 65 64 31 00 4f 6e 6c 79 20 61 " +
                "20 44 65 76 65 6c 6f 70 6d 65 6e 74 20 77 6f 72 " +
                "6b 65 72 20 61 6c 6c 6f 77 73 20 74 68 65 20 61 " +
                "64 6d 69 6e 20 74 6f 6f 6c 73 2e",
            ["Admin/AdminStateChanged/default"] =
                "64 00 00",
            ["Admin/AdminStateChanged/fast and invulnerable"] =
                "e8 03 01",
            ["Combat/AbilityBarIntent/two abilities"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "0a 14 00 61 62 69 6c 69 74 79 2e 68 65 61 76 79 " +
                "5f 73 74 72 69 6b 65 11 00 61 62 69 6c 69 74 79 " +
                "2e 66 69 72 65 5f 62 6f 6c 74 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00",
            ["Combat/AbilityBarIntentResult/rejected"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "00 10 00 61 62 69 6c 69 74 79 5f 62 61 72 5f 62 " +
                "75 73 79 16 00 52 61 64 65 6e 20 73 70 61 72 61 " +
                "73 20 c3 a4 6e 6e 75 20 e2 9c 93",
            ["Combat/AbilityBarIntentResult/stored"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "01",
            ["Combat/ActionBarIntent/two potions"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "0a 14 00 70 6f 74 69 6f 6e 2e 6d 69 6e 6f 72 5f " +
                "68 65 61 6c 69 6e 67 11 00 70 6f 74 69 6f 6e 2e " +
                "6d 69 6e 6f 72 5f 6d 61 6e 61 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00",
            ["Combat/ActionBarIntentResult/rejected"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "00 0f 00 61 63 74 69 6f 6e 5f 62 61 72 5f 62 75 " +
                "73 79 16 00 52 61 64 65 6e 20 73 70 61 72 61 73 " +
                "20 c3 a4 6e 6e 75 20 e2 9c 93",
            ["Combat/ActionBarIntentResult/stored"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "01",
            ["Combat/OwnerAbilityBar/empty"] =
                "0a 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00",
            ["Combat/OwnerAbilityBar/two abilities"] =
                "0a 14 00 61 62 69 6c 69 74 79 2e 68 65 61 76 79 " +
                "5f 73 74 72 69 6b 65 11 00 61 62 69 6c 69 74 79 " +
                "2e 66 69 72 65 5f 62 6f 6c 74 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00",
            ["Combat/AbilityIntent/on a target"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "14 00 61 62 69 6c 69 74 79 2e 68 65 61 76 79 5f " +
                "73 74 72 69 6b 65 48 47 46 45 44 43 42 41",
            ["Combat/AbilityIntent/without a target"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "0c 00 61 62 69 6c 69 74 79 2e 6d 65 6e 64 00 00 " +
                "00 00 00 00 00 00",
            ["Combat/AbilityIntentResult/rejected"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "14 00 61 62 69 6c 69 74 79 2e 68 65 61 76 79 5f " +
                "73 74 72 69 6b 65 00 13 00 61 62 69 6c 69 74 79 " +
                "5f 6f 6e 5f 63 6f 6f 6c 64 6f 77 6e 1a 00 46 c3 " +
                "b6 72 6d c3 a5 67 61 6e 20 76 69 6c 61 72 20 c3 " +
                "a4 6e 6e 75 20 e2 9c 93",
            ["Combat/AbilityIntentResult/used"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "14 00 61 62 69 6c 69 74 79 2e 68 65 61 76 79 5f " +
                "73 74 72 69 6b 65 01",
            ["Combat/CombatEventBatch/ability release and hit"] =
                "04 03 02 01 02 07 38 37 36 35 34 33 32 31 48 47 " +
                "46 45 44 43 42 41 04 03 02 01 00 00 00 00 01 00 " +
                "00 00 00 01 01 00 01 14 00 61 62 69 6c 69 74 79 " +
                "2e 68 65 61 76 79 5f 73 74 72 69 6b 65 02 38 37 " +
                "36 35 34 33 32 31 48 47 46 45 44 43 42 41 00 00 " +
                "00 00 1f 00 00 00 02 13 00 00 00 01 01 00 00",
            ["Combat/CombatEventBatch/ability release and heal"] =
                "04 03 02 01 02 07 38 37 36 35 34 33 32 31 48 47 " +
                "46 45 44 43 42 41 04 03 02 01 00 00 00 00 01 00 " +
                "00 00 00 01 01 00 01 0c 00 61 62 69 6c 69 74 79 " +
                "2e 6d 65 6e 64 09 38 37 36 35 34 33 32 31 48 47 " +
                "46 45 44 43 42 41 00 00 00 00 19 00 00 00 01 2c " +
                "00 00 00 01 01 00 00",
            ["Combat/CombatEventBatch/ability start and cancel"] =
                "04 03 02 01 02 06 38 37 36 35 34 33 32 31 48 47 " +
                "46 45 44 43 42 41 40 03 02 01 00 00 00 00 01 00 " +
                "00 00 00 03 01 00 01 11 00 61 62 69 6c 69 74 79 " +
                "2e 66 69 72 65 5f 62 6f 6c 74 08 38 37 36 35 34 " +
                "33 32 31 48 47 46 45 44 43 42 41 00 00 00 00 00 " +
                "00 00 00 01 00 00 00 00 03 01 00 01 11 00 61 62 " +
                "69 6c 69 74 79 2e 66 69 72 65 5f 62 6f 6c 74",
            ["Combat/CombatEventBatch/blocked hit"] =
                "04 03 02 01 01 02 38 37 36 35 34 33 32 31 48 47 " +
                "46 45 44 43 42 41 00 00 00 00 04 00 00 00 02 2e " +
                "00 00 00 01 01 02 00",
            ["Combat/CombatEventBatch/critical and blocked hit"] =
                "04 03 02 01 01 02 38 37 36 35 34 33 32 31 48 47 " +
                "46 45 44 43 42 41 00 00 00 00 09 00 00 00 02 29 " +
                "00 00 00 01 01 03 00",
            ["Combat/CombatEventBatch/critical hit"] =
                "04 03 02 01 01 02 38 37 36 35 34 33 32 31 48 47 " +
                "46 45 44 43 42 41 00 00 00 00 22 00 00 00 02 10 " +
                "00 00 00 01 01 01 00",
            ["Combat/CombatEventBatch/dodged hit"] =
                "04 03 02 01 01 02 38 37 36 35 34 33 32 31 48 47 " +
                "46 45 44 43 42 41 00 00 00 00 00 00 00 00 02 32 " +
                "00 00 00 01 01 04 00",
            ["Combat/CombatEventBatch/full"] = "sha256:1093:93470c954205b3788ec8a50484f63cbed71d78706f73c65e8eea34bc71705ccf",
            ["Combat/CombatEventBatch/off-hand start"] =
                "04 03 02 01 01 04 38 37 36 35 34 33 32 31 48 47 " +
                "46 45 44 43 42 41 10 03 02 01 00 00 00 00 01 00 " +
                "00 00 00 01 02 00 00",
            ["Combat/CombatEventBatch/release hit death"] =
                "04 03 02 01 03 01 38 37 36 35 34 33 32 31 48 47 " +
                "46 45 44 43 42 41 10 03 02 01 00 00 00 00 01 00 " +
                "00 00 00 03 01 00 00 02 38 37 36 35 34 33 32 31 " +
                "48 47 46 45 44 43 42 41 00 00 00 00 11 00 00 00 " +
                "02 21 00 00 00 01 01 00 00 03 38 37 36 35 34 33 " +
                "32 31 48 47 46 45 44 43 42 41 00 00 00 00 00 00 " +
                "00 00 01 00 00 00 00 01 01 00 00",
            ["Combat/CombatEventBatch/start and cancel"] =
                "04 03 02 01 02 04 38 37 36 35 34 33 32 31 48 47 " +
                "46 45 44 43 42 41 10 03 02 01 00 00 00 00 01 00 " +
                "00 00 00 02 01 00 00 05 38 37 36 35 34 33 32 31 " +
                "48 47 46 45 44 43 42 41 00 00 00 00 00 00 00 00 " +
                "01 00 00 00 00 02 01 00 00",
            ["Combat/CombatIntent/attack target"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "01 48 47 46 45 44 43 42 41",
            ["Combat/CombatIntent/clear target"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "02",
            ["Combat/CombatIntentResult/accepted"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "01 01 48 47 46 45 44 43 42 41",
            ["Combat/CombatIntentResult/rejected"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "01 00 00 00 00 00 00 00 00 00 12 00 63 6f 6d 62 " +
                "61 74 5f 74 61 72 67 65 74 5f 64 65 61 64 1a 00 " +
                "4d c3 a5 6c 65 74 20 c3 a4 72 20 72 65 64 61 6e " +
                "20 64 c3 b6 74 74 20 e2 9c 93",
            ["Combat/CombatantState/alive"] =
                "38 37 36 35 34 33 32 31 07 00 00 00 00 00 00 00 " +
                "25 00 00 00 32 00 00 00 01 01 48 47 46 45 44 43 " +
                "42 41 48 47 46 45 44 43 42 41 00 00 00 00 00 00 " +
                "00 00 00 00",
            ["Combat/CombatantState/dead"] =
                "38 37 36 35 34 33 32 31 ff ff ff ff ff ff ff 7f " +
                "00 00 00 00 32 00 00 00 02 00 00 00 00 00 00 00 " +
                "00 00 48 47 46 45 44 43 42 41 00 00 00 00 00 00 " +
                "00 00 00 01",
            ["Combat/CombatantState/regenerating"] =
                "38 37 36 35 34 33 32 31 07 00 00 00 00 00 00 00 " +
                "25 00 00 00 32 00 00 00 01 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 03 00 00 00 40 03 " +
                "02 01 00 00",
            ["Combat/OwnerAbilityState/cooldowns"] =
                "04 03 02 01 31 03 02 01 02 11 00 61 62 69 6c 69 " +
                "74 79 2e 66 69 72 65 5f 62 6f 6c 74 f4 03 02 01 " +
                "14 00 61 62 69 6c 69 74 79 2e 68 65 61 76 79 5f " +
                "73 74 72 69 6b 65 68 04 02 01 00",
            ["Combat/OwnerAbilityState/consumable cooldowns"] =
                "04 03 02 01 00 00 00 00 01 14 00 61 62 69 6c 69 " +
                "74 79 2e 68 65 61 76 79 5f 73 74 72 69 6b 65 68 " +
                "04 02 01 02 06 00 65 6c 69 78 69 72 00 04 02 01 " +
                "06 00 70 6f 74 69 6f 6e 34 12 02 01",
            ["Combat/OwnerAbilityState/none"] =
                "ff ff ff ff 00 00 00 00 00 00",
            ["Combat/OwnerActionBar/empty"] =
                "0a 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00",
            ["Combat/OwnerActionBar/two potions"] =
                "0a 14 00 70 6f 74 69 6f 6e 2e 6d 69 6e 6f 72 5f " +
                "68 65 61 6c 69 6e 67 11 00 70 6f 74 69 6f 6e 2e " +
                "6d 69 6e 6f 72 5f 6d 61 6e 61 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00",
            ["Combat/OwnerCharacterStats/full sheet"] =
                "0c 06 00 68 65 61 6c 74 68 6e 00 00 00 04 00 6d " +
                "61 6e 61 64 00 00 00 0b 00 6d 65 6c 65 65 5f 70 " +
                "6f 77 65 72 00 00 00 00 0c 00 72 61 6e 67 65 64 " +
                "5f 70 6f 77 65 72 00 00 00 00 0b 00 6d 61 67 69 " +
                "63 5f 70 6f 77 65 72 00 00 00 00 0d 00 68 65 61 " +
                "6c 69 6e 67 5f 70 6f 77 65 72 00 00 00 00 0f 00 " +
                "63 72 69 74 69 63 61 6c 5f 63 68 61 6e 63 65 00 " +
                "00 00 00 05 00 61 72 6d 6f 72 07 00 00 00 0d 00 " +
                "6d 61 67 69 63 5f 64 65 66 65 6e 73 65 00 00 00 " +
                "00 0b 00 70 65 6e 65 74 72 61 74 69 6f 6e 00 00 " +
                "00 00 0c 00 62 6c 6f 63 6b 5f 63 68 61 6e 63 65 " +
                "0a 00 00 00 0c 00 64 6f 64 67 65 5f 63 68 61 6e " +
                "63 65 00 00 00 00 b8 01 00 00",
            ["Combat/OwnerCharacterStats/negative values"] =
                "03 06 00 68 65 61 6c 74 68 50 00 00 00 05 00 61 " +
                "72 6d 6f 72 fa ff ff ff 0b 00 6d 61 67 69 63 5f " +
                "70 6f 77 65 72 00 00 00 80 c9 ff ff ff",
            ["Combat/OwnerCombatState/attacking"] =
                "0b 00 00 00 00 00 00 00 04 03 02 01 40 00 00 00 " +
                "64 00 00 00 28 00 00 00 64 00 00 00 01 02 00 00 " +
                "00 00 00 00 00 01 48 47 46 45 44 43 42 41 02 40 " +
                "03 02 01 20 03 02 01 50 51 52 53 54 55 56 57 58 " +
                "59 5a 5b 5c 5d 5e 5f e5 03 00 00 00",
            ["Combat/OwnerCombatState/dead"] =
                "0b 00 00 00 00 00 00 00 04 03 02 01 00 00 00 00 " +
                "64 00 00 00 28 00 00 00 64 00 00 00 02 ff ff ff " +
                "ff 0d 0c 0b 0a 01 00 00 00 00 00 00 00 00 0a 40 " +
                "03 02 01 20 03 02 01 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 01",
            ["Combat/OwnerCombatState/not enough mana"] =
                "0b 00 00 00 00 00 00 00 04 03 02 01 40 00 00 00 " +
                "64 00 00 00 03 00 00 00 64 00 00 00 01 02 00 00 " +
                "00 00 00 00 00 01 48 47 46 45 44 43 42 41 0b 40 " +
                "03 02 01 20 03 02 01 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00",
            ["Corpses/CorpseInteractionIntent/close"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "02 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af 03 00 00 00 00 00 00 00",
            ["Corpses/CorpseInteractionIntent/deposit item"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "07 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af 03 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 06 00 00 00 00 00 00 " +
                "00 00 00 00 00 c0 c1 c2 c3 c4 c5 c6 c7 c8 c9 ca " +
                "cb cc cd ce cf 07 00 00 00 00 00 00 00 02 00 00 " +
                "00 00",
            ["Corpses/CorpseInteractionIntent/deposit partial stack onto a target"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "08 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af 03 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 06 00 00 00 00 00 00 " +
                "00 02 00 00 00 c0 c1 c2 c3 c4 c5 c6 c7 c8 c9 ca " +
                "cb cc cd ce cf 07 00 00 00 00 00 00 00 01 00 00 " +
                "00 01 40 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d " +
                "4e 4f 00 00 00 00 00 00 00 00",
            ["Corpses/CorpseInteractionIntent/loot all"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "0c a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af 03 00 00 00 00 00 00 00",
            ["Corpses/CorpseInteractionIntent/loot item"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "04 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af 03 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 06 00 00 00 00 00 00 " +
                "00 00 00 00 00 30 31 32 33 34 35 36 37 38 39 3a " +
                "3b 3c 3d 3e 3f 09 00 00 00 00 00 00 00 04 00 00 " +
                "00 00",
            ["Corpses/CorpseInteractionIntent/loot item onto a target"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "04 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af 03 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 06 00 00 00 00 00 00 " +
                "00 00 00 00 00 30 31 32 33 34 35 36 37 38 39 3a " +
                "3b 3c 3d 3e 3f 09 00 00 00 00 00 00 00 04 00 00 " +
                "00 01 40 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d " +
                "4e 4f 08 00 00 00 00 00 00 00",
            ["Corpses/CorpseInteractionIntent/loot part to equipment"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "0b a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af 03 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 06 00 00 00 00 00 00 " +
                "00 0a 00 61 6d 6d 75 6e 69 74 69 6f 6e 01 40 41 " +
                "42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e 4f 08 00 " +
                "00 00 00 00 00 00 32 00 00 00",
            ["Corpses/CorpseInteractionIntent/loot partial stack"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "05 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af 03 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 06 00 00 00 00 00 00 " +
                "00 05 00 00 00 30 31 32 33 34 35 36 37 38 39 3a " +
                "3b 3c 3d 3e 3f 09 00 00 00 00 00 00 00 00 00 00 " +
                "00 00",
            ["Corpses/CorpseInteractionIntent/loot to equipment"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "0b a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af 03 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 06 00 00 00 00 00 00 " +
                "00 09 00 6d 61 69 6e 5f 68 61 6e 64 00 00 00 00 " +
                "00",
            ["Corpses/CorpseInteractionIntent/loot to equipment with swap"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "0b a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af 03 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 06 00 00 00 00 00 00 " +
                "00 09 00 6d 61 69 6e 5f 68 61 6e 64 01 40 41 42 " +
                "43 44 45 46 47 48 49 4a 4b 4c 4d 4e 4f 08 00 00 " +
                "00 00 00 00 00 00 00 00 00",
            ["Corpses/CorpseInteractionIntent/move item"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "09 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af ff ff ff ff ff ff ff 7f 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 c0 c1 c2 c3 c4 c5 c6 c7 c8 c9 ca " +
                "cb cc cd ce cf 00 00 00 00 00 00 00 00 ff ff ff " +
                "7f 00",
            ["Corpses/CorpseInteractionIntent/move partial stack"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "0a a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af 00 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f ff ff ff ff ff ff ff " +
                "7f ff ff ff 7f c0 c1 c2 c3 c4 c5 c6 c7 c8 c9 ca " +
                "cb cc cd ce cf ff ff ff ff ff ff ff 7f 00 00 00 " +
                "00 01 40 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d " +
                "4e 4f ff ff ff ff ff ff ff 7f",
            ["Corpses/CorpseInteractionIntent/open"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "01 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af ff ff ff ff ff ff ff ff",
            ["Corpses/CorpseInteractionIntent/refresh"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "03 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af 00 00 00 00 00 00 00 00",
            ["Corpses/CorpseInteractionIntent/swap bag"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "06 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af 03 00 00 00 00 00 00 00 d0 d1 d2 d3 d4 d5 d6 " +
                "d7 d8 d9 da db dc dd de df 06 00 00 00 00 00 00 " +
                "00 e0 e1 e2 e3 e4 e5 e6 e7 e8 e9 ea eb ec ed ee " +
                "ef 07 00 00 00 00 00 00 00 40 41 42 43 44 45 46 " +
                "47 48 49 4a 4b 4c 4d 4e 4f 08 00 00 00 00 00 00 " +
                "00 f0 f1 f2 f3 f4 f5 f6 f7 f8 f9 fa fb fc fd fe " +
                "ff 09 00 00 00 00 00 00 00",
            ["Corpses/CorpseInteractionResult/failure"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "06 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af 00 01 00 0c 00 00 00 00 00 00 00 d2 00 00 00 " +
                "00 00 00 00 c8 00 00 00 00 00 00 00 18 00 63 6f " +
                "72 70 73 65 5f 72 65 76 69 73 69 6f 6e 5f 63 6f " +
                "6e 66 6c 69 63 74 13 00 54 68 65 20 63 6f 72 70 " +
                "73 65 20 63 68 61 6e 67 65 64 2e",
            ["Corpses/CorpseInteractionResult/success"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "04 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af 01 00 01 0c 00 00 00 00 00 00 00 d2 00 00 00 " +
                "00 00 00 00 c8 00 00 00 00 00 00 00",
            ["Corpses/CorpsePresenceSnapshotChunk/corpse with a look"] =
                "d4 c3 b2 a1 00 00 01 00 01 a0 a1 a2 a3 a4 a5 a6 " +
                "a7 a8 a9 aa ab ac ad ae af 00 00 b0 40 00 00 00 " +
                "00 00 00 e8 c0 00 00 f7 42 00 c0 2c c8 99 01 00 " +
                "00 00 01 01 0b 00 47 72 c3 b6 6e 20 c3 96 64 6c " +
                "61 00 0d 00 63 6f 72 70 73 65 2e 70 6c 61 79 65 " +
                "72 01 0c 00 48 75 6d 61 6e 5f 46 65 6d 61 6c 65 " +
                "02 04 00 66 61 63 65 00 08 00 46 72 65 63 6b 6c " +
                "65 73 09 00 75 6e 64 65 72 77 65 61 72 01 04 00 " +
                "6c 65 67 73 06 00 42 72 69 65 66 73 02 04 00 68 " +
                "65 61 64 17 00 63 6c 6f 74 68 69 6e 67 2e 62 6c " +
                "75 65 5f 77 6f 6f 6c 5f 68 6f 6f 64 04 00 62 61 " +
                "63 6b 13 00 63 6c 6f 74 68 69 6e 67 2e 77 6f 6f " +
                "6c 5f 63 6c 6f 61 6b 01 01 14 00 74 6f 6f 6c 2e " +
                "73 74 61 72 74 65 72 5f 70 69 63 6b 61 78 65",
            ["Corpses/CorpsePresenceSnapshotChunk/empty"] =
                "01 00 00 00 00 00 01 00 00",
            ["Corpses/CorpsePresenceSnapshotChunk/mob corpse"] =
                "d4 c3 b2 a1 00 00 01 00 01 a0 a1 a2 a3 a4 a5 a6 " +
                "a7 a8 a9 aa ab ac ad ae af 00 00 b0 40 00 00 00 " +
                "00 00 00 e8 c0 00 00 f7 42 00 c0 2c c8 99 01 00 " +
                "00 00 01 00 01 10 00 6d 6f 62 2e 67 72 65 65 6e " +
                "5f 6c 69 7a 61 72 64 0d 00 63 6f 72 70 73 65 2e " +
                "70 6c 61 79 65 72 00",
            ["Corpses/CorpsePresenceSnapshotChunk/one corpse"] =
                "d4 c3 b2 a1 00 00 01 00 01 a0 a1 a2 a3 a4 a5 a6 " +
                "a7 a8 a9 aa ab ac ad ae af 00 00 b0 40 00 00 00 " +
                "00 00 00 e8 c0 00 00 f7 42 00 c0 2c c8 99 01 00 " +
                "00 00 01 01 0b 00 47 72 c3 b6 6e 20 c3 96 64 6c " +
                "61 00 0d 00 63 6f 72 70 73 65 2e 70 6c 61 79 65 " +
                "72 00",
            ["Corpses/CorpsePresenceSnapshotChunk/six corpses"] = "sha256:447:c60902c8f008333d7aafd68fe9cb833a6e7df3d879d678d5e5ebc6c0a7cdeb3f",
            ["Corpses/CorpseViewClosed/typical"] =
                "a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae af " +
                "0e 00 63 6f 72 70 73 65 5f 65 78 70 69 72 65 64 " +
                "13 00 54 68 65 20 63 6f 72 70 73 65 20 64 65 63 " +
                "61 79 65 64 2e",
            ["Corpses/CorpseViewStateChunk/bag delta"] =
                "b0 b1 b2 b3 b4 b5 b6 b7 b8 b9 ba bb bc bd be bf " +
                "02 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae " +
                "af 03 00 00 00 00 00 00 00 ff ff ff ff ff ff ff " +
                "7f 00 c0 2c c8 99 01 00 00 01 0b 00 47 72 c3 b6 " +
                "6e 20 c3 96 64 6c 61 00 0d 00 63 6f 72 70 73 65 " +
                "2e 70 6c 61 79 65 72 01 00 02 00 03 00 62 61 67 " +
                "c0 c1 c2 c3 c4 c5 c6 c7 c8 c9 ca cb cc cd ce cf " +
                "06 00 00 00 00 00 00 00 00 00 02 00 00 fc 01 00 " +
                "00 01 ff 01 00 00 03 00 62 61 67 00 00 01 20 21 " +
                "22 23 24 25 26 27 28 29 2a 2b 2c 2d 2e 2f 0c 00 " +
                "69 74 65 6d 2e 62 61 6e 64 61 67 65 ff ff ff 7f " +
                "06 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00",
            ["Corpses/CorpseViewStateChunk/equipment snapshot"] = "sha256:271:5e341e8614292f5f55e0e23d5bccb5eb8d78faadd2f53bcb3f4cc8a9d9dbd73f",
            ["Corpses/CorpseViewStateChunk/general snapshot"] = "sha256:371:0d23baebe28045dab5acfe57477f1d72c7d398c1ec68b973160f246f762d7580",
            ["Items/CarryStateChanged/empty"] =
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "01 00 00 00 00 00 00 00",
            ["Items/CarryStateChanged/maximum"] =
                "ff ff ff ff ff ff ff 7f ff ff ff ff ff ff ff 7f " +
                "ff ff ff ff ff ff ff 7f",
            ["Items/CarryStateChanged/overflow"] =
                "0c 00 00 00 00 00 00 00 d2 00 00 00 00 00 00 00 " +
                "c8 00 00 00 00 00 00 00",
            ["Items/ItemOperationIntent/claim 24 recovery items"] = "sha256:642:f8c3823a3427d747dc1aaebac059c90eeacb1e8e74aaff1987e2d255bb6673f9",
            ["Items/ItemOperationIntent/claim one recovery item"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "07 05 00 00 00 00 00 00 00 50 51 52 53 54 55 56 " +
                "57 58 59 5a 5b 5c 5d 5e 5f 08 00 00 00 00 00 00 " +
                "00 30 31 32 33 34 35 36 37 38 39 3a 3b 3c 3d 3e " +
                "3f 01 20 21 22 23 24 25 26 27 28 29 2a 2b 2c 2d " +
                "2e 2f 06 00 00 00 00 00 00 00",
            ["Items/ItemOperationIntent/destroy"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "06 00 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f ff ff ff ff ff ff ff " +
                "7f",
            ["Items/ItemOperationIntent/equip"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "02 05 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 06 00 00 00 00 00 00 " +
                "00 09 00 6d 61 69 6e 5f 68 61 6e 64 00 00 00 00",
            ["Items/ItemOperationIntent/equip part"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "02 05 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 06 00 00 00 00 00 00 " +
                "00 0a 00 61 6d 6d 75 6e 69 74 69 6f 6e 32 00 00 " +
                "00",
            ["Items/ItemOperationIntent/merge part of a stack"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "05 05 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 06 00 00 00 00 00 00 " +
                "00 40 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e " +
                "4f 00 00 00 00 00 00 00 00 ff ff ff 7f",
            ["Items/ItemOperationIntent/merge stacks"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "05 05 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 06 00 00 00 00 00 00 " +
                "00 40 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e " +
                "4f 00 00 00 00 00 00 00 00 00 00 00 00",
            ["Items/ItemOperationIntent/relocate to any slot"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "01 05 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 06 00 00 00 00 00 00 " +
                "00 30 31 32 33 34 35 36 37 38 39 3a 3b 3c 3d 3e " +
                "3f ff ff ff ff",
            ["Items/ItemOperationIntent/relocate to slot"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "01 05 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 06 00 00 00 00 00 00 " +
                "00 30 31 32 33 34 35 36 37 38 39 3a 3b 3c 3d 3e " +
                "3f 07 00 00 00",
            ["Items/ItemOperationIntent/split stack"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "04 05 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 06 00 00 00 00 00 00 " +
                "00 03 00 00 00 30 31 32 33 34 35 36 37 38 39 3a " +
                "3b 3c 3d 3e 3f 00 00 00 00",
            ["Items/ItemOperationIntent/swap container items"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "08 05 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 06 00 00 00 00 00 00 " +
                "00 40 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e " +
                "4f 07 00 00 00 00 00 00 00",
            ["Items/ItemOperationIntent/use"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "09 05 00 00 00 00 00 00 00 14 00 70 6f 74 69 6f " +
                "6e 2e 6d 69 6e 6f 72 5f 68 65 61 6c 69 6e 67",
            ["Items/ItemOperationIntent/unequip"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "03 05 00 00 00 00 00 00 00 20 21 22 23 24 25 26 " +
                "27 28 29 2a 2b 2c 2d 2e 2f 06 00 00 00 00 00 00 " +
                "00 30 31 32 33 34 35 36 37 38 39 3a 3b 3c 3d 3e " +
                "3f ff ff ff 7f",
            ["Items/ItemOperationResult/failure"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "02 00 01 0c 00 00 00 00 00 00 00 d2 00 00 00 00 " +
                "00 00 00 c8 00 00 00 00 00 00 00 16 00 69 74 65 " +
                "6d 5f 72 65 76 69 73 69 6f 6e 5f 63 6f 6e 66 6c " +
                "69 63 74 26 00 54 68 65 20 69 74 65 6d 20 63 68 " +
                "61 6e 67 65 64 20 62 65 66 6f 72 65 20 74 68 65 " +
                "20 6f 70 65 72 61 74 69 6f 6e 2e 00 00 00",
            ["Items/ItemOperationResult/maximum lists"] = "sha256:1134:0e684ee9e7d25789561997d94ea9f522366afd647133f5ffd8149d9721fec555",
            ["Items/ItemOperationResult/success needing refresh"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "08 01 01 0c 00 00 00 00 00 00 00 d2 00 00 00 00 " +
                "00 00 00 c8 00 00 00 00 00 00 00 00 00 00",
            ["Items/ItemOperationResult/success with revisions"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "01 01 00 0c 00 00 00 00 00 00 00 d2 00 00 00 00 " +
                "00 00 00 c8 00 00 00 00 00 00 00 02 20 21 22 23 " +
                "24 25 26 27 28 29 2a 2b 2c 2d 2e 2f 07 00 00 00 " +
                "00 00 00 00 40 41 42 43 44 45 46 47 48 49 4a 4b " +
                "4c 4d 4e 4f 08 00 00 00 00 00 00 00 01 30 31 32 " +
                "33 34 35 36 37 38 39 3a 3b 3c 3d 3e 3f 09 00 00 " +
                "00 00 00 00 00 01 50 51 52 53 54 55 56 57 58 59 " +
                "5a 5b 5c 5d 5e 5f",
            ["Items/OwnerItemQuantityChanged/arrows spent"] =
                "01 0b 00 00 00 00 00 00 00 0c 00 00 00 00 00 00 " +
                "00 d2 00 00 00 00 00 00 00 c8 00 00 00 00 00 00 " +
                "00 50 51 52 53 54 55 56 57 58 59 5a 5b 5c 5d 5e " +
                "5f e3 03 00 00 29 00 00 00 00 00 00 00",
            ["Items/OwnerItemQuantityChanged/last arrows spent"] =
                "01 0b 00 00 00 00 00 00 00 0c 00 00 00 00 00 00 " +
                "00 d2 00 00 00 00 00 00 00 c8 00 00 00 00 00 00 " +
                "00 50 51 52 53 54 55 56 57 58 59 5a 5b 5c 5d 5e " +
                "5f 00 00 00 00 00 00 00 00 00 00 00 00",
            ["Items/OwnerItemStateChanged/equipped Bag and claimed delivery"] =
                "60 61 62 63 64 65 66 67 68 69 6a 6b 6c 6d 6e 6f " +
                "0b 00 00 00 00 00 00 00 0c 00 00 00 00 00 00 00 " +
                "d2 00 00 00 00 00 00 00 c8 00 00 00 00 00 00 00 " +
                "fa 00 00 00 00 00 00 00 01 30 31 32 33 34 35 36 " +
                "37 38 39 3a 3b 3c 3d 3e 3f 09 00 00 00 00 00 00 " +
                "00 01 40 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d " +
                "4e 4f 03 01 04 00 70 61 63 6b 01 00 00 00 03 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 ff ff ff ff 01 03 00 62 61 67 " +
                "00 70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e " +
                "7f 05 00 00 00 00 00 00 00 01 80 81 82 83 84 85 " +
                "86 87 88 89 8a 8b 8c 8d 8e 8f",
            ["Items/OwnerItemStateChanged/merge removed the source"] =
                "60 61 62 63 64 65 66 67 68 69 6a 6b 6c 6d 6e 6f " +
                "0b 00 00 00 00 00 00 00 0c 00 00 00 00 00 00 00 " +
                "d2 00 00 00 00 00 00 00 c8 00 00 00 00 00 00 00 " +
                "fa 00 00 00 00 00 00 00 01 30 31 32 33 34 35 36 " +
                "37 38 39 3a 3b 3c 3d 3e 3f 09 00 00 00 00 00 00 " +
                "00 02 20 21 22 23 24 25 26 27 28 29 2a 2b 2c 2d " +
                "2e 2f 01 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "ff ff ff ff 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 40 41 " +
                "42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e 4f 02 01 " +
                "06 00 70 6f 74 69 6f 6e 1e 00 00 00 07 00 00 00 " +
                "00 00 00 00 30 31 32 33 34 35 36 37 38 39 3a 3b " +
                "3c 3d 3e 3f 04 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00",
            ["Items/OwnerItemStateChanged/no item changed"] =
                "60 61 62 63 64 65 66 67 68 69 6a 6b 6c 6d 6e 6f " +
                "0b 00 00 00 00 00 00 00 0c 00 00 00 00 00 00 00 " +
                "d2 00 00 00 00 00 00 00 c8 00 00 00 00 00 00 00 " +
                "fa 00 00 00 00 00 00 00 00 00 00",
            ["Items/OwnerItemStateChanged/swap with an equipped item"] = "sha256:293:d99661e59782fa7bc6e27b0b66552bcd5cc726453326549032fb3a6f46f0c61b",
            ["Movement/MovementInputBatch/four"] =
                "04 01 00 00 00 e9 03 00 00 00 00 00 00 ff ff ff " +
                "ff 00 00 00 00 00 00 00 00 03 00 00 00 04 03 02 " +
                "01 ff ff ff ff 04 00 00 00 4d 00 00 00 0d 0c 0b " +
                "0a 00",
            ["Movement/MovementInputBatch/full path"] = "sha256:403:d96e0c593041d850c674860cf81b857cb8d6b0629463642ef967e08f02f24273",
            ["Movement/MovementInputBatch/single"] =
                "01 01 00 00 00 e9 03 00 00 00 00 00 00 00",
            ["Movement/MovementInputBatch/with path"] =
                "02 01 00 00 00 e9 03 00 00 00 00 00 00 02 00 00 " +
                "00 ea 03 00 00 0d 0c 0b 0a 01 0d 0c 0b 0a 02 00 " +
                "00 48 41 00 00 00 80 00 00 50 c0 ff ff 7f 7f 01 " +
                "00 00 00 ff ff 7f ff",
            ["Movement/OwnerPlaceTransition/end 0 at the last tick"] =
                "01 00 61 00 ff ff ff ff",
            ["Movement/OwnerPlaceTransition/typical"] =
                "0d 00 63 65 6c 6c 61 72 2d 73 74 61 69 72 73 01 " +
                "04 03 02 01",
            ["Movement/OwnerSimulationSnapshot/boundary"] =
                "ff ff ff ff 00 00 00 00 01 00 00 00 00 00 00 80 " +
                "01 00 00 00 ff ff 7f 7f ff ff 7f ff 01 00 00 80 " +
                "ee e3 6c 00 df ff b3 c3 00 ff ff ff ff 20 ff",
            ["Movement/OwnerSimulationSnapshot/typical"] =
                "44 33 22 11 88 77 66 55 cc bb aa 99 00 00 48 41 " +
                "00 00 50 c0 00 18 80 44 00 00 00 3f 00 00 1c c1 " +
                "00 00 08 40 00 40 87 43 01 0d 0c 0b 0a 03 02",
            ["Progression/EntityLeveledUp/typical"] =
                "48 47 46 45 44 43 42 41 0d 00",
            ["Progression/OwnerProgressionChanged/admin lowered the level"] =
                "02 00 00 00 00 00 00 00 00 00 90 01 00 00 00 00 " +
                "00 00 f6 ff ff ff 00 00 00 00 00 00 00 00 da ff " +
                "ff ff 04",
            ["Progression/OwnerProgressionChanged/mob kill level up"] =
                "03 00 14 00 00 00 00 00 00 00 dc 05 00 00 00 00 " +
                "00 00 fc ff ff ff c2 01 00 00 00 00 00 00 01 00 " +
                "00 00 02",
            ["Progression/OwnerProgressionChanged/quest reward to the highest level"] =
                "c8 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 ff ff ff 7f b0 04 00 00 00 00 00 00 01 00 " +
                "00 00 03",
            ["Progression/OwnerProgressionChanged/snapshot"] =
                "0c 00 48 0d 00 00 00 00 00 00 48 26 00 00 00 00 " +
                "00 00 05 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 01",
            ["Quests/QuestDropInCorpse/two wolf fangs"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "0e 00 6d 6f 62 2e 66 65 72 61 6c 5f 77 6f 6c 66 " +
                "15 00 71 75 65 73 74 2e 70 65 6c 74 73 5f 61 6e " +
                "64 5f 66 61 6e 67 73 14 00 71 75 65 73 74 5f 69 " +
                "74 65 6d 2e 77 6f 6c 66 5f 66 61 6e 67 02 00 00 " +
                "00",
            ["Quests/QuestIntent/abandon"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "01 18 00 71 75 65 73 74 2e 77 6f 6c 76 65 73 5f " +
                "61 74 5f 74 68 65 5f 67 61 74 65",
            ["Quests/QuestIntent/admin accept"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "02 0f 00 71 75 65 73 74 2e 74 68 65 5f 61 6c 70 " +
                "68 61",
            ["Quests/QuestIntent/admin complete objective"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "03 15 00 71 75 65 73 74 2e 70 65 6c 74 73 5f 61 " +
                "6e 64 5f 66 61 6e 67 73 0a 00 77 6f 6c 66 5f 66 " +
                "61 6e 67 73",
            ["Quests/QuestIntent/admin reset all"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "08",
            ["Quests/QuestIntentResult/accepted"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "01 01 2a 00 00 00 00 00 00 00",
            ["Quests/QuestIntentResult/rejected"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "01 00 00 00 00 00 00 00 00 00 10 00 71 75 65 73 " +
                "74 5f 6e 6f 74 5f 61 63 74 69 76 65 18 00 54 68 " +
                "65 20 71 75 65 73 74 20 69 73 20 6e 6f 74 20 61 " +
                "63 74 69 76 65 2e",
            ["Quests/QuestLogChanged/accepted"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "03 00 00 00 00 00 00 00 04 00 00 00 00 00 00 00 " +
                "00 01 18 00 71 75 65 73 74 2e 77 6f 6c 76 65 73 " +
                "5f 61 74 5f 74 68 65 5f 67 61 74 65 01 04 00 68 " +
                "75 6e 74 01 06 00 77 6f 6c 76 65 73 00 00 00 00 " +
                "00 00 00 00",
            ["Quests/QuestLogChanged/completed"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "07 00 00 00 00 00 00 00 09 00 00 00 00 00 00 00 " +
                "00 01 1c 00 71 75 65 73 74 2e 6c 65 74 74 65 72 " +
                "5f 66 6f 72 5f 74 68 65 5f 6f 75 74 70 6f 73 74 " +
                "00 00 01 00 00 00",
            ["Quests/QuestLogChanged/kill credit for two quests"] =
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "09 00 00 00 00 00 00 00 0a 00 00 00 00 00 00 00 " +
                "00 02 15 00 71 75 65 73 74 2e 70 65 6c 74 73 5f " +
                "61 6e 64 5f 66 61 6e 67 73 01 07 00 63 6f 6c 6c " +
                "65 63 74 02 05 00 61 6c 70 68 61 01 00 00 00 06 " +
                "00 77 6f 6c 76 65 73 e8 03 00 00 02 00 00 00 18 " +
                "00 71 75 65 73 74 2e 77 6f 6c 76 65 73 5f 61 74 " +
                "5f 74 68 65 5f 67 61 74 65 01 04 00 68 75 6e 74 " +
                "01 06 00 77 6f 6c 76 65 73 05 00 00 00 00 00 00 " +
                "00",
            ["Quests/QuestLogChanged/reload"] =
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "0a 00 00 00 00 00 00 00 0c 00 00 00 00 00 00 00 " +
                "01 00",
            ["Replication/AppearanceIntent/lower headwear"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "01",
            ["Replication/AppearanceIntent/raise headwear"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "02",
            ["Replication/AppearanceIntent/set development look"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "03 0c 00 48 75 6d 61 6e 5f 46 65 6d 61 6c 65 02 " +
                "04 00 66 61 63 65 00 08 00 46 72 65 63 6b 6c 65 " +
                "73 09 00 75 6e 64 65 72 77 65 61 72 01 04 00 6c " +
                "65 67 73 06 00 42 72 69 65 66 73",
            ["Replication/AppearanceIntentResult/accepted"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "01 01",
            ["Replication/AppearanceIntentResult/rejected"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "03 00 19 00 64 65 76 65 6c 6f 70 6d 65 6e 74 5f " +
                "6c 6f 6f 6b 5f 64 69 73 61 62 6c 65 64 2e 00 4f " +
                "6e 6c 79 20 61 20 44 65 76 65 6c 6f 70 6d 65 6e " +
                "74 20 47 61 6d 65 53 65 72 76 69 63 65 20 63 68 " +
                "61 6e 67 65 73 20 61 20 6c 6f 6f 6b 2e",
            ["Replication/EntityAppearanceChanged/bare"] =
                "07 00 00 00 00 00 00 00 0a 00 48 75 6d 61 6e 5f " +
                "4d 61 6c 65 00 00 00 00",
            ["Replication/EntityAppearanceChanged/typical"] =
                "07 00 00 00 00 00 00 00 0c 00 48 75 6d 61 6e 5f " +
                "46 65 6d 61 6c 65 02 04 00 66 61 63 65 00 08 00 " +
                "46 72 65 63 6b 6c 65 73 09 00 75 6e 64 65 72 77 " +
                "65 61 72 01 04 00 6c 65 67 73 06 00 42 72 69 65 " +
                "66 73 02 04 00 68 65 61 64 17 00 63 6c 6f 74 68 " +
                "69 6e 67 2e 62 6c 75 65 5f 77 6f 6f 6c 5f 68 6f " +
                "6f 64 04 00 62 61 63 6b 13 00 63 6c 6f 74 68 69 " +
                "6e 67 2e 77 6f 6f 6c 5f 63 6c 6f 61 6b 01 01 14 " +
                "00 74 6f 6f 6c 2e 73 74 61 72 74 65 72 5f 70 69 " +
                "63 6b 61 78 65",
            ["Replication/EntityDespawn/typical"] =
                "07 00 00 00 00 00 00 00 0f 00 6f 75 74 5f 6f 66 " +
                "5f 69 6e 74 65 72 65 73 74",
            ["Replication/EntitySpawn/braced persistent id"] =
                "11 10 0f 0e 0d 0c 0b 0a 01 26 00 7b 38 43 33 44 " +
                "32 45 31 46 2d 30 42 34 41 2d 34 43 35 44 2d 39 " +
                "45 36 46 2d 41 31 42 32 43 33 44 34 45 35 46 36 " +
                "7d 0b 00 47 72 c3 b6 6e 20 c3 96 64 6c 61 0e 00 " +
                "70 6c 61 79 65 72 2d 64 65 66 61 75 6c 74 40 e2 " +
                "01 00 00 00 00 80 01 00 00 00 ff ff 7f 7f ff ff " +
                "7f ff 01 00 00 80 ee e3 6c 00 df ff b3 c3 00 0c " +
                "00 48 75 6d 61 6e 5f 46 65 6d 61 6c 65 02 04 00 " +
                "66 61 63 65 00 08 00 46 72 65 63 6b 6c 65 73 09 " +
                "00 75 6e 64 65 72 77 65 61 72 01 04 00 6c 65 67 " +
                "73 06 00 42 72 69 65 66 73 02 04 00 68 65 61 64 " +
                "17 00 63 6c 6f 74 68 69 6e 67 2e 62 6c 75 65 5f " +
                "77 6f 6f 6c 5f 68 6f 6f 64 04 00 62 61 63 6b 13 " +
                "00 63 6c 6f 74 68 69 6e 67 2e 77 6f 6f 6c 5f 63 " +
                "6c 6f 61 6b 01 01 14 00 74 6f 6f 6c 2e 73 74 61 " +
                "72 74 65 72 5f 70 69 63 6b 61 78 65",
            ["Replication/EntitySpawn/typical"] =
                "11 10 0f 0e 0d 0c 0b 0a 01 24 00 38 63 33 64 32 " +
                "65 31 66 2d 30 62 34 61 2d 34 63 35 64 2d 39 65 " +
                "36 66 2d 61 31 62 32 63 33 64 34 65 35 66 36 0b " +
                "00 47 72 c3 b6 6e 20 c3 96 64 6c 61 0e 00 70 6c " +
                "61 79 65 72 2d 64 65 66 61 75 6c 74 40 e2 01 00 " +
                "00 00 48 41 00 00 50 c0 00 18 80 44 00 00 00 3f " +
                "00 00 1c c1 00 00 08 40 00 40 87 43 01 0c 00 48 " +
                "75 6d 61 6e 5f 46 65 6d 61 6c 65 02 04 00 66 61 " +
                "63 65 00 08 00 46 72 65 63 6b 6c 65 73 09 00 75 " +
                "6e 64 65 72 77 65 61 72 01 04 00 6c 65 67 73 06 " +
                "00 42 72 69 65 66 73 02 04 00 68 65 61 64 17 00 " +
                "63 6c 6f 74 68 69 6e 67 2e 62 6c 75 65 5f 77 6f " +
                "6f 6c 5f 68 6f 6f 64 04 00 62 61 63 6b 13 00 63 " +
                "6c 6f 74 68 69 6e 67 2e 77 6f 6f 6c 5f 63 6c 6f " +
                "61 6b 01 01 14 00 74 6f 6f 6c 2e 73 74 61 72 74 " +
                "65 72 5f 70 69 63 6b 61 78 65",
            ["Replication/SimulationSnapshot/full chunk"] = "sha256:1009:2bcc0e1db17ab48e2bd7e91f462f103b11748c0c68fac54cb38af8bada1433ee",
            ["Replication/SimulationSnapshot/full chunk of distant entities"] = "sha256:1007:b0cf33886b55e089a55704809d7376230df7817a61ae974853599b5b20e03be2",
            ["Replication/SimulationSnapshot/range edges"] =
                "0b 00 00 00 16 00 00 00 00 00 01 00 40 80 c1 7f " +
                "02 00 00 ff 7f ff ff 00 04 ff 7f 00 80 ff 82 ff " +
                "fb e1 ff ff ff",
            ["Replication/SimulationSnapshot/single entity"] =
                "04 03 02 01 08 07 06 05 00 00 01 00 00 c0 00 40 " +
                "01 2a 00 2a 80 d6 ff 2a e4 0d",
            ["Session/GameServiceAvailabilityChanged/available"] =
                "01",
            ["Session/GameServiceAvailabilityChanged/unavailable"] =
                "00",
            ["Session/JoinAccepted/boundary"] = "sha256:607:773adc23ef8f616e6adf1c171805784310ce29db06b67d39820182429104111f",
            ["Session/JoinAccepted/typical"] = "sha256:333:a5ee8c9fd1d7558bcbd8de505961b74cc476ffd44c1495a01a94304700a92241",
            ["Session/JoinRejected/basic"] =
                "13 00 6a 6f 69 6e 5f 74 69 63 6b 65 74 5f 65 78 " +
                "70 69 72 65 64 18 00 54 68 65 20 6a 6f 69 6e 20 " +
                "74 69 63 6b 65 74 20 65 78 70 69 72 65 64 2e",
            ["Session/JoinRejected/exact-packet-limit"] = "sha256:1193:f154e71e8891959f109220d06bcf5477d321b09c9ab6985201cce2e1eede68bd",
            ["Session/JoinRequest/empty ticket id"] =
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "10 40 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e " +
                "4f 20 80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d " +
                "8e 8f 90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d " +
                "9e 9f",
            ["Session/JoinRequest/typical"] =
                "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "10 40 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e " +
                "4f 20 80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d " +
                "8e 8f 90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d " +
                "9e 9f",
            ["Session/LeaveAccepted/left at once"] =
                "00 00",
            ["Session/LeaveAccepted/lingering body"] =
                "14 00",
            ["Session/LeaveAccepted/longest stay"] =
                "10 0e",
            ["Session/LeaveRejected/basic"] =
                "10 00 6c 65 61 76 65 5f 6e 6f 74 5f 6a 6f 69 6e " +
                "65 64 20 00 4e 6f 20 73 69 6d 75 6c 61 74 69 6f " +
                "6e 20 73 65 73 73 69 6f 6e 20 69 73 20 61 63 74 " +
                "69 76 65 2e",
            ["Session/LeaveRequest/basic"] =
                "24 00 36 66 30 64 31 63 39 61 2d 30 30 30 30 2d " +
                "34 30 30 30 2d 38 30 30 30 2d 30 30 30 30 30 30 " +
                "30 30 30 30 30 31",
            ["Session/ServerDisconnect/multibyte"] =
                "0f 00 73 65 72 76 65 72 5f 73 68 75 74 64 6f 77 " +
                "6e 23 00 53 65 72 76 65 72 6e 20 73 74 c3 a4 6e " +
                "67 73 20 66 c3 b6 72 20 75 6e 64 65 72 68 c3 a5 " +
                "6c 6c 20 e2 9c 93",
            ["WorldActors/GatheringState/started"] =
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "28 27 26 25 24 23 22 21 60 61 62 63 64 65 66 67 " +
                "68 69 6a 6b 6c 6d 6e 6f 01 b8 0b 00 00",
            ["WorldActors/GatheringState/stopped"] =
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "28 27 26 25 24 23 22 21 60 61 62 63 64 65 66 67 " +
                "68 69 6a 6b 6c 6d 6e 6f 03 16 00 72 65 73 6f 75 " +
                "72 63 65 5f 6e 6f 64 65 5f 64 65 70 6c 65 74 65 " +
                "64 12 00 c3 85 64 65 72 6e 20 c3 a4 72 20 74 6f " +
                "6d 20 e2 9c 93 00",
            ["WorldActors/GatheringState/stopped with an argument"] =
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "28 27 26 25 24 23 22 21 60 61 62 63 64 65 66 67 " +
                "68 69 6a 6b 6c 6d 6e 6f 03 17 00 67 61 74 68 65 " +
                "72 69 6e 67 5f 74 6f 6f 6c 5f 72 65 71 75 69 72 " +
                "65 64 29 00 41 20 74 6f 6f 6c 20 6f 66 20 74 68 " +
                "65 20 6b 69 6e 64 20 27 70 69 63 6b 61 78 65 27 " +
                "20 69 73 20 72 65 71 75 69 72 65 64 2e 01 08 00 " +
                "74 6f 6f 6c 4b 69 6e 64 02 16 00 74 6f 6f 6c 2d " +
                "6b 69 6e 64 2f 70 69 63 6b 61 78 65 2f 6e 61 6d " +
                "65",
            ["WorldActors/GatheringState/yielded"] =
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "28 27 26 25 24 23 22 21 60 61 62 63 64 65 66 67 " +
                "68 69 6a 6b 6c 6d 6e 6f 02 c0 27 09 00 11 00 6d " +
                "61 74 65 72 69 61 6c 2e 69 72 6f 6e 5f 6f 72 65 " +
                "01 00 00 00 ff ff ff ff ff ff ff 7f",
            ["WorldActors/WorldActorDespawn/typical"] =
                "28 27 26 25 24 23 22 21 60 61 62 63 64 65 66 67 " +
                "68 69 6a 6b 6c 6d 6e 6f 09 00 64 65 73 70 61 77 " +
                "6e 65 64",
            ["WorldActors/WorldActorSpawn/defensive mob"] =
                "28 27 26 25 24 23 22 21 60 61 62 63 64 65 66 67 " +
                "68 69 6a 6b 6c 6d 6e 6f 0e 00 6e 70 63 2e 62 6c " +
                "61 63 6b 73 6d 69 74 68 12 00 73 70 61 77 6e 2e " +
                "62 6c 61 63 6b 73 6d 69 74 68 2e 31 02 0c 00 66 " +
                "61 63 74 69 6f 6e 2e 74 6f 77 6e 02 01 00 02 17 " +
                "00 70 72 65 73 65 6e 74 61 74 69 6f 6e 2e 62 6c " +
                "61 63 6b 73 6d 69 74 68 03 00 00 00 00 00 00 00 " +
                "04 00 00 00 00 00 00 00 01 00 00 28 41 00 00 80 " +
                "3e 00 00 a6 c1 00 00 b4 42 01 14 13 12 11 00 00 " +
                "00 28 41 00 00 80 3f 00 00 a6 c1 cd cc 4c 3f 00 " +
                "00 00 40 00 00 40 3f 00",
            ["WorldActors/WorldActorSpawn/passive mob"] =
                "28 27 26 25 24 23 22 21 60 61 62 63 64 65 66 67 " +
                "68 69 6a 6b 6c 6d 6e 6f 0e 00 6e 70 63 2e 62 6c " +
                "61 63 6b 73 6d 69 74 68 12 00 73 70 61 77 6e 2e " +
                "62 6c 61 63 6b 73 6d 69 74 68 2e 31 02 0c 00 66 " +
                "61 63 74 69 6f 6e 2e 74 6f 77 6e 02 01 00 03 17 " +
                "00 70 72 65 73 65 6e 74 61 74 69 6f 6e 2e 62 6c " +
                "61 63 6b 73 6d 69 74 68 03 00 00 00 00 00 00 00 " +
                "04 00 00 00 00 00 00 00 01 00 00 28 41 00 00 80 " +
                "3e 00 00 a6 c1 00 00 b4 42 01 14 13 12 11 00 00 " +
                "00 28 41 00 00 80 3f 00 00 a6 c1 cd cc 4c 3f 00 " +
                "00 00 40 00 00 40 3f 00",
            ["WorldActors/WorldActorSpawn/mob"] =
                "28 27 26 25 24 23 22 21 60 61 62 63 64 65 66 67 " +
                "68 69 6a 6b 6c 6d 6e 6f 0e 00 6e 70 63 2e 62 6c " +
                "61 63 6b 73 6d 69 74 68 12 00 73 70 61 77 6e 2e " +
                "62 6c 61 63 6b 73 6d 69 74 68 2e 31 02 0c 00 66 " +
                "61 63 74 69 6f 6e 2e 74 6f 77 6e 03 10 27 01 17 " +
                "00 70 72 65 73 65 6e 74 61 74 69 6f 6e 2e 62 6c " +
                "61 63 6b 73 6d 69 74 68 ff ff ff ff ff ff ff 7f " +
                "04 00 00 00 00 00 00 00 00 00 00 28 41 00 00 80 " +
                "3e 00 00 a6 c1 00 00 b4 42 03 14 13 12 11 00 00 " +
                "00 28 41 00 00 80 3f 00 00 a6 c1 cd cc 4c 3f 00 " +
                "00 00 40 00 00 40 3f 00",
            ["WorldActors/WorldActorSpawn/npc"] =
                "28 27 26 25 24 23 22 21 60 61 62 63 64 65 66 67 " +
                "68 69 6a 6b 6c 6d 6e 6f 0e 00 6e 70 63 2e 62 6c " +
                "61 63 6b 73 6d 69 74 68 12 00 73 70 61 77 6e 2e " +
                "62 6c 61 63 6b 73 6d 69 74 68 2e 31 01 0c 00 66 " +
                "61 63 74 69 6f 6e 2e 74 6f 77 6e 01 00 00 00 17 " +
                "00 70 72 65 73 65 6e 74 61 74 69 6f 6e 2e 62 6c " +
                "61 63 6b 73 6d 69 74 68 03 00 00 00 00 00 00 00 " +
                "04 00 00 00 00 00 00 00 01 00 00 28 41 00 00 80 " +
                "3e 00 00 a6 c1 00 00 b4 42 01 14 13 12 11 00 00 " +
                "00 28 41 00 00 80 3f 00 00 a6 c1 cd cc 4c 3f 00 " +
                "00 00 40 00 00 40 3f 02 0a 00 73 6d 69 74 68 2e " +
                "74 61 6c 6b 01 0b 00 73 6d 69 74 68 2e 74 72 61 " +
                "64 65 02",
            ["WorldActors/WorldActorSpawn/walking mob"] =
                "28 27 26 25 24 23 22 21 60 61 62 63 64 65 66 67 " +
                "68 69 6a 6b 6c 6d 6e 6f 0e 00 6e 70 63 2e 62 6c " +
                "61 63 6b 73 6d 69 74 68 12 00 73 70 61 77 6e 2e " +
                "62 6c 61 63 6b 73 6d 69 74 68 2e 31 02 0c 00 66 " +
                "61 63 74 69 6f 6e 2e 74 6f 77 6e 03 02 00 01 17 " +
                "00 70 72 65 73 65 6e 74 61 74 69 6f 6e 2e 62 6c " +
                "61 63 6b 73 6d 69 74 68 03 00 00 00 00 00 00 00 " +
                "04 00 00 00 00 00 00 00 01 00 00 28 41 00 00 80 " +
                "3e 00 00 a6 c1 00 00 b4 42 03 04 03 02 01 01 00 " +
                "00 28 41 00 00 80 3f 00 00 a6 c1 cd cc 4c 3f 00 " +
                "00 00 40 00 00 40 3f 00",
            ["WorldActors/WorldActorState/dormant"] =
                "01 00 00 00 00 00 00 00 ff ff ff ff ff ff ff 7f " +
                "01 00 00 00 00 00 00 00 00 00 00 00 80 ff ff 7f " +
                "7f 01 00 00 00 00 00 34 c3 02",
            ["WorldActors/WorldActorState/typical"] =
                "28 27 26 25 24 23 22 21 03 00 00 00 00 00 00 00 " +
                "04 00 00 00 00 00 00 00 01 00 00 28 41 00 00 80 " +
                "3e 00 00 a6 c1 00 00 b4 42 01",
            ["WorldActors/WorldInteractionClosed/typical"] =
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "02 28 27 26 25 24 23 22 21 60 61 62 63 64 65 66 " +
                "67 68 69 6a 6b 6c 6d 6e 6f 10 00 74 61 72 67 65 " +
                "74 5f 64 65 73 70 61 77 6e 65 64 13 00 54 68 65 " +
                "20 74 61 72 67 65 74 20 69 73 20 67 6f 6e 65 2e",
            ["WorldActors/WorldInteractionIntent/AcceptQuest"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f " +
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "03 01 28 27 26 25 24 23 22 21 60 61 62 63 64 65 " +
                "66 67 68 69 6a 6b 6c 6d 6e 6f 04 00 00 00 00 00 " +
                "00 00 0f 00 73 65 72 76 69 63 65 73 2e 71 75 65 " +
                "73 74 73 0b 05 00 00 00 00 00 00 00 03 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 ff ff ff " +
                "ff 00 00 00 00 00 00 00 00 00 00 00 00 00 00 18 " +
                "00 71 75 65 73 74 2e 77 6f 6c 76 65 73 5f 61 74 " +
                "5f 74 68 65 5f 67 61 74 65 00 00 00 00",
            ["WorldActors/WorldInteractionIntent/ApplyInsurance"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f " +
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "03 01 28 27 26 25 24 23 22 21 60 61 62 63 64 65 " +
                "66 67 68 69 6a 6b 6c 6d 6e 6f 04 00 00 00 00 00 " +
                "00 00 0f 00 69 6e 73 75 72 61 6e 63 65 2e 62 61 " +
                "73 69 63 06 03 00 00 00 00 00 00 00 01 0b 00 00 " +
                "00 00 00 00 00 20 21 22 23 24 25 26 27 28 29 2a " +
                "2b 2c 2d 2e 2f 06 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 ff ff ff " +
                "ff 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00",
            ["WorldActors/WorldInteractionIntent/DeliverQuestItems"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f " +
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "03 01 28 27 26 25 24 23 22 21 60 61 62 63 64 65 " +
                "66 67 68 69 6a 6b 6c 6d 6e 6f 04 00 00 00 00 00 " +
                "00 00 0f 00 73 65 72 76 69 63 65 73 2e 71 75 65 " +
                "73 74 73 0b 05 00 00 00 00 00 00 00 0a 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 ff ff ff " +
                "ff 00 00 00 00 00 00 00 00 00 00 00 00 00 00 18 " +
                "00 71 75 65 73 74 2e 77 6f 6c 76 65 73 5f 61 74 " +
                "5f 74 68 65 5f 67 61 74 65 06 00 6c 65 74 74 65 " +
                "72 00 00",
            ["WorldActors/WorldInteractionIntent/RegrantQuestItems"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f " +
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "03 01 28 27 26 25 24 23 22 21 60 61 62 63 64 65 " +
                "66 67 68 69 6a 6b 6c 6d 6e 6f 04 00 00 00 00 00 " +
                "00 00 0f 00 73 65 72 76 69 63 65 73 2e 71 75 65 " +
                "73 74 73 0b 05 00 00 00 00 00 00 00 08 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 ff ff ff " +
                "ff 00 00 00 00 00 00 00 00 00 00 00 00 00 00 18 " +
                "00 71 75 65 73 74 2e 77 6f 6c 76 65 73 5f 61 74 " +
                "5f 74 68 65 5f 67 61 74 65 00 00 00 00",
            ["WorldActors/WorldInteractionIntent/RemoveInsurance"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f " +
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "03 01 28 27 26 25 24 23 22 21 60 61 62 63 64 65 " +
                "66 67 68 69 6a 6b 6c 6d 6e 6f 04 00 00 00 00 00 " +
                "00 00 0f 00 69 6e 73 75 72 61 6e 63 65 2e 62 61 " +
                "73 69 63 06 03 00 00 00 00 00 00 00 02 0b 00 00 " +
                "00 00 00 00 00 20 21 22 23 24 25 26 27 28 29 2a " +
                "2b 2c 2d 2e 2f 06 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 ff ff ff " +
                "ff 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00",
            ["WorldActors/WorldInteractionIntent/StartGathering"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f " +
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "03 01 28 27 26 25 24 23 22 21 60 61 62 63 64 65 " +
                "66 67 68 69 6a 6b 6c 6d 6e 6f 04 00 00 00 00 00 " +
                "00 00 0d 00 72 65 73 6f 75 72 63 65 2e 6d 69 6e " +
                "65 0a 02 00 00 00 00 00 00 00 07 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 ff ff ff ff 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00",
            ["WorldActors/WorldInteractionIntent/TalkToQuestNpc"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f " +
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "03 01 28 27 26 25 24 23 22 21 60 61 62 63 64 65 " +
                "66 67 68 69 6a 6b 6c 6d 6e 6f 04 00 00 00 00 00 " +
                "00 00 0f 00 73 65 72 76 69 63 65 73 2e 71 75 65 " +
                "73 74 73 0b 05 00 00 00 00 00 00 00 09 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 ff ff ff " +
                "ff 00 00 00 00 00 00 00 00 00 00 00 00 00 00 18 " +
                "00 71 75 65 73 74 2e 77 6f 6c 76 65 73 5f 61 74 " +
                "5f 74 68 65 5f 67 61 74 65 06 00 72 65 70 6f 72 " +
                "74 00 00",
            ["WorldActors/WorldInteractionIntent/TurnInQuest"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f " +
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "03 01 28 27 26 25 24 23 22 21 60 61 62 63 64 65 " +
                "66 67 68 69 6a 6b 6c 6d 6e 6f 04 00 00 00 00 00 " +
                "00 00 0f 00 73 65 72 76 69 63 65 73 2e 71 75 65 " +
                "73 74 73 0b 05 00 00 00 00 00 00 00 0b 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 ff ff ff " +
                "ff 00 00 00 00 00 00 00 00 00 00 00 00 00 00 18 " +
                "00 71 75 65 73 74 2e 77 6f 6c 76 65 73 5f 61 74 " +
                "5f 74 68 65 5f 67 61 74 65 00 00 17 00 63 6c 6f " +
                "74 68 69 6e 67 2e 6c 65 61 74 68 65 72 5f 67 6c " +
                "6f 76 65 73",
            ["WorldActors/WorldInteractionIntent/VendorPurchase"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f " +
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "03 01 28 27 26 25 24 23 22 21 60 61 62 63 64 65 " +
                "66 67 68 69 6a 6b 6c 6d 6e 6f 04 00 00 00 00 00 " +
                "00 00 0c 00 76 65 6e 64 6f 72 2e 74 72 61 64 65 " +
                "02 06 00 00 00 00 00 00 00 05 0c 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 ff ff ff ff 14 00 " +
                "70 6f 74 69 6f 6e 2e 6d 69 6e 6f 72 5f 68 65 61 " +
                "6c 69 6e 67 03 00 00 00 4b 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00",
            ["WorldActors/WorldInteractionIntent/VendorSale"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f " +
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "03 01 28 27 26 25 24 23 22 21 60 61 62 63 64 65 " +
                "66 67 68 69 6a 6b 6c 6d 6e 6f 04 00 00 00 00 00 " +
                "00 00 0c 00 76 65 6e 64 6f 72 2e 74 72 61 64 65 " +
                "02 06 00 00 00 00 00 00 00 06 0c 00 00 00 00 00 " +
                "00 00 20 21 22 23 24 25 26 27 28 29 2a 2b 2c 2d " +
                "2e 2f 07 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 ff ff ff ff 00 00 " +
                "64 00 00 00 ff ff ff ff ff ff ff 7f 00 00 00 00 " +
                "00 00",
            ["WorldActors/WorldInteractionIntent/close"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f " +
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "02 01 28 27 26 25 24 23 22 21 60 61 62 63 64 65 " +
                "66 67 68 69 6a 6b 6c 6d 6e 6f 04 00 00 00 00 00 " +
                "00 00",
            ["WorldActors/WorldInteractionIntent/dialogue"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f " +
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "03 01 28 27 26 25 24 23 22 21 60 61 62 63 64 65 " +
                "66 67 68 69 6a 6b 6c 6d 6e 6f 04 00 00 00 00 00 " +
                "00 00 11 00 64 69 61 6c 6f 67 75 65 2e 67 72 65 " +
                "65 74 69 6e 67 01 02 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 ff " +
                "ff ff ff 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 00 00",
            ["WorldActors/WorldInteractionIntent/open actor"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "01 01 28 27 26 25 24 23 22 21 60 61 62 63 64 65 " +
                "66 67 68 69 6a 6b 6c 6d 6e 6f 04 00 00 00 00 00 " +
                "00 00",
            ["WorldActors/WorldInteractionIntent/open corpse"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "01 02 ff ff ff ff ff ff ff ff 60 61 62 63 64 65 " +
                "66 67 68 69 6a 6b 6c 6d 6e 6f ff ff ff ff ff ff " +
                "ff 7f",
            ["WorldActors/WorldInteractionOpened/no capabilities"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "01 28 27 26 25 24 23 22 21 60 61 62 63 64 65 66 " +
                "67 68 69 6a 6b 6c 6d 6e 6f 04 00 00 00 00 00 00 " +
                "00 05 00 00 00 00 00 00 00 00",
            ["WorldActors/WorldInteractionOpened/sixteen capabilities"] = "sha256:562:1d1fa72ca9742802118402571c94ded5b4b0a4d5dea4a97736ee4da676b9bc33",
            ["WorldActors/WorldInteractionOpened/three capabilities"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "01 28 27 26 25 24 23 22 21 60 61 62 63 64 65 66 " +
                "67 68 69 6a 6b 6c 6d 6e 6f 04 00 00 00 00 00 00 " +
                "00 05 00 00 00 00 00 00 00 03 11 00 64 69 61 6c " +
                "6f 67 75 65 2e 67 72 65 65 74 69 6e 67 01 00 01 " +
                "02 00 00 00 00 00 00 00 0f 00 69 6e 73 75 72 61 " +
                "6e 63 65 2e 62 61 73 69 63 06 00 00 03 00 00 00 " +
                "00 00 00 00 0c 00 76 65 6e 64 6f 72 2e 74 72 61 " +
                "64 65 02 01 14 00 76 65 6e 64 6f 72 2e 67 65 6e " +
                "65 72 61 6c 5f 73 74 6f 72 65 01 ff ff ff ff ff " +
                "ff ff 7f",
            ["WorldActors/WorldInteractionResult/capability failed with arguments"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "03 00 04 00 00 00 00 00 00 00 0c 00 00 00 00 00 " +
                "00 00 00 00 02 08 00 74 6f 6f 6c 4b 69 6e 64 02 " +
                "16 00 74 6f 6f 6c 2d 6b 69 6e 64 2f 70 69 63 6b " +
                "61 78 65 2f 6e 61 6d 65 05 00 6c 65 76 65 6c 01 " +
                "06 00 31 32 20 e2 9c 93 17 00 67 61 74 68 65 72 " +
                "69 6e 67 5f 74 6f 6f 6c 5f 72 65 71 75 69 72 65 " +
                "64 29 00 41 20 74 6f 6f 6c 20 6f 66 20 74 68 65 " +
                "20 6b 69 6e 64 20 27 70 69 63 6b 61 78 65 27 20 " +
                "69 73 20 72 65 71 75 69 72 65 64 2e",
            ["WorldActors/WorldInteractionResult/capability succeeded"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "03 01 ff ff ff ff ff ff ff 7f 4d 00 00 00 00 00 " +
                "00 00 00 00 00",
            ["WorldActors/WorldInteractionResult/close succeeded"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f " +
                "02 01 04 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 12 00 69 6e 74 65 72 61 63 74 69 6f 6e 5f " +
                "6f 70 65 6e 65 64 01 0a 00 63 61 70 61 62 69 6c " +
                "69 74 79 02 2a 00 61 63 74 6f 72 2f 6e 70 63 2e " +
                "73 6d 65 64 2f 63 61 70 61 62 69 6c 69 74 79 2f " +
                "73 6d 69 74 68 2e 74 72 61 64 65 2f 6e 61 6d 65",
            ["WorldActors/WorldInteractionResult/open failed"] =
                "70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f " +
                "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "01 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
                "00 00 00 00 00 18 00 69 6e 74 65 72 61 63 74 69 " +
                "6f 6e 5f 6f 75 74 5f 6f 66 5f 72 61 6e 67 65 14 " +
                "00 4d 6f 76 65 20 63 6c 6f 73 65 72 20 74 6f 20 " +
                "74 61 6c 6b 2e",
            ["Social/PartyIntent/accept"] =
                "02 03 00 00 00 00 00 00 00",
            ["Social/ChatSend/sample"] = "01 00 00 00 00 00 00 00 01 01 00 41",
            ["Social/ChatMessage/sample"] = "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f 01 01 00 00 00 00 00 00 00 01 00 41 01 00 42",
            ["Social/ChatResult/sample"] = "01 00 00 00 00 00 00 00 01 00 00 00 00 00 00 00 00",
            ["Social/ChatSilence/sample"] = "10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f 01 00 41",
            ["Social/PartyState/roster"] =
                "01 00 00 00 00 00 00 00 02 00 00 00 00 00 00 00 02 " +
                "02 00 00 00 00 00 00 00 10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f " +
                "04 00 00 00 00 00 00 00 01 00 41 05 00 00 00 06 00 00 00 07 00 00 00 " +
                "08 00 00 00 09 00 00 00 00 01 " +
                "03 00 00 00 00 00 00 00 20 21 22 23 24 25 26 27 28 29 2a 2b 2c 2d 2e 2f " +
                "00 00 00 00 00 00 00 00 01 00 42 01 00 00 00 00 00 00 00 07 00 00 00 " +
                "00 00 00 00 09 00 00 00 01 00",
            ["Social/PartyState/clear"] =
                "02 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00",
            ["Social/PartyInvitation/offer"] =
                "03 00 00 00 00 00 00 00 01 00 41",
            ["Social/PartyNotice/full"] = "06",
            ["Social/PartyLootRoll/open"] = "03 00 00 00 00 00 00 00 01 00 61 01 00 00 00 01 1e 00 00 00",
        };
    }
}
