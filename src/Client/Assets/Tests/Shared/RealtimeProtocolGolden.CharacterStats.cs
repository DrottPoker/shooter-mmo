#nullable disable
using System.Linq;
using Mmorpg.GameProtocol;

namespace Mmorpg.SharedTests
{
    // The owner's stat sheet: every stat of the stat catalog and the character's Gear Power.
    public static partial class RealtimeProtocolGolden
    {
        // The stat ids of today's stat catalog, in its order.
        private static readonly string[] SheetStatIds =
        {
            "health",
            "mana",
            "melee_power",
            "ranged_power",
            "magic_power",
            "healing_power",
            "critical_chance",
            "armor",
            "magic_defense",
            "penetration",
            "block_chance",
            "dodge_chance"
        };

        private static void RegisterCharacterStats(Registry r)
        {
            RegisterCharacterStatsVectors(r);
            RegisterCharacterStatsCases(r);
        }

        private static void RegisterCharacterStatsVectors(Registry r)
        {
            const RealtimeMessageType sheet = RealtimeMessageType.OwnerCharacterStats;
            r.Vector(
                "Combat/OwnerCharacterStats/full sheet",
                sheet,
                () => RealtimeProtocol.EncodeOwnerCharacterStats(new RealtimeOwnerCharacterStats(
                    Sheet(110, 100, 0, 0, 0, 0, 0, 7, 0, 0, 10, 0),
                    440)));
            r.Vector(
                "Combat/OwnerCharacterStats/negative values",
                sheet,
                () => RealtimeProtocol.EncodeOwnerCharacterStats(new RealtimeOwnerCharacterStats(
                    new[]
                    {
                        new RealtimeCharacterStat("health", 80),
                        new RealtimeCharacterStat("armor", -6),
                        new RealtimeCharacterStat("magic_power", int.MinValue)
                    },
                    -55)));
        }

        private static void RegisterCharacterStatsCases(Registry r)
        {
            r.Accepts("Combat/OwnerCharacterStats/baseline", SheetWire(440, ("health", 110), ("armor", 7)));
            r.Accepts(
                "Combat/OwnerCharacterStats/the most stats",
                SheetWire(int.MaxValue, Enumerable.Range(0, 32).Select(index => ("stat_" + index, index)).ToArray()));
            r.Accepts("Combat/OwnerCharacterStats/negative gear power", SheetWire(int.MinValue, ("health", 1)));
            r.Rejects("Combat/OwnerCharacterStats/no stats", SheetWire(0));
            r.Rejects("Combat/OwnerCharacterStats/a duplicate stat id", SheetWire(0, ("armor", 7), ("armor", 8)));
            r.Rejects(
                "Combat/OwnerCharacterStats/too many stats",
                SheetWire(0, Enumerable.Range(0, 33).Select(index => ("stat_" + index, index)).ToArray()));
            r.Rejects("Combat/OwnerCharacterStats/an empty stat id", SheetWire(0, (string.Empty, 7)));
            r.Rejects("Combat/OwnerCharacterStats/a blank stat id", SheetWire(0, (" ", 7)));
            r.Rejects(
                "Combat/OwnerCharacterStats/a stat id above its limit",
                SheetWire(0, (Repeat("a", RealtimeProtocolLimits.MaximumIdentifierLength + 1), 7)));
            r.RejectsEncode(
                "Combat/OwnerCharacterStats/no stats",
                () => RealtimeProtocol.EncodeOwnerCharacterStats(new RealtimeOwnerCharacterStats(System.Array.Empty<RealtimeCharacterStat>(), 0)));
            r.RejectsEncode(
                "Combat/OwnerCharacterStats/a duplicate stat id",
                () => RealtimeProtocol.EncodeOwnerCharacterStats(new RealtimeOwnerCharacterStats(
                    new[] { new RealtimeCharacterStat("armor", 7), new RealtimeCharacterStat("armor", 8) },
                    0)));
            r.RejectsEncode(
                "Combat/OwnerCharacterStats/too many stats",
                () => RealtimeProtocol.EncodeOwnerCharacterStats(new RealtimeOwnerCharacterStats(
                    Enumerable.Range(0, 33).Select(index => new RealtimeCharacterStat("stat_" + index, index)).ToArray(),
                    0)));
            r.RejectsEncode(
                "Combat/OwnerCharacterStats/an empty stat id",
                () => RealtimeProtocol.EncodeOwnerCharacterStats(new RealtimeOwnerCharacterStats(
                    new[] { new RealtimeCharacterStat(string.Empty, 7) },
                    0)));
        }

        // The stats of SheetStatIds with the given values, in their order.
        private static RealtimeCharacterStat[] Sheet(params int[] values)
        {
            return SheetStatIds.Select((statId, index) => new RealtimeCharacterStat(statId, values[index])).ToArray();
        }

        private static Wire SheetWire(int gearPowerTenths, params (string StatId, int Value)[] stats)
        {
            var wire = Wire.Message(RealtimeMessageType.OwnerCharacterStats).U8((byte)stats.Length);
            foreach (var stat in stats)
            {
                wire.Text(stat.StatId).I32(stat.Value);
            }

            return wire.I32(gearPowerTenths);
        }
    }
}
