using Mmorpg.SimulationWorker.Entities;
using Mmorpg.WorldData.Actors;

namespace Mmorpg.SimulationWorker.Realtime;

internal readonly record struct MobKillCredit(Guid CharacterId, ulong EntityId, int Gold = 0);

// The tag freezes membership. The cursors alone stay shared across kills.
internal sealed class PartyTag(Party party)
{
    private readonly (Guid CharacterId, ulong Seat)[] seats =
        party.Seats.Select(seat => (seat.CharacterId, seat.Id)).ToArray();

    public PartyLootRotation Rotation { get; } = party.LootRotation;

    public IEnumerable<Guid> Members => seats.Select(seat => seat.CharacterId);

    public bool Contains(Guid characterId) => SeatOf(characterId) != 0;

    public ulong SeatOf(Guid characterId)
    {
        foreach (var seat in seats)
        {
            if (seat.CharacterId == characterId)
            {
                return seat.Seat;
            }
        }

        return 0;
    }
}

// A monotonic seat id keeps the next turn stable when someone leaves or is out of range.
internal sealed class PartyLootRotation
{
    private ulong lastItem;
    private ulong lastGold;

    public int NextItem(PartyTag tag, IReadOnlyList<MobKillCredit> credits) => Next(tag, credits, ref lastItem);

    public int NextGold(PartyTag tag, IReadOnlyList<MobKillCredit> credits) => Next(tag, credits, ref lastGold);

    private static int Next(PartyTag tag, IReadOnlyList<MobKillCredit> credits, ref ulong last)
    {
        for (var index = 0; index < credits.Count; index++)
        {
            var seat = tag.SeatOf(credits[index].CharacterId);
            if (seat > last)
            {
                last = seat;
                return index;
            }
        }

        last = tag.SeatOf(credits[0].CharacterId);
        return 0;
    }
}

internal static class MobKillCredits
{
    public static void RecordDamage(Combatant mob, Combatant attacker, PartyRoster parties)
    {
        if (mob.Kind != CombatantKind.Mob
            || mob.Actor is null
            || attacker.Kind != CombatantKind.Player
            || attacker.Player is null)
        {
            return;
        }

        var characterId = attacker.Player.Session.CharacterId;
        switch (mob.Actor.Definition.KillCredit)
        {
            case WorldActorKillCreditIds.Tag:
                mob.Tag(attacker.EntityId, characterId, parties.Find(characterId));
                break;
            case WorldActorKillCreditIds.Contributors:
                mob.Contributors.Add(characterId);
                break;
        }
    }

    // Party shares follow seat order. Boss rolls follow character id order.
    public static List<MobKillCredit> Resolve(
        Combatant mob,
        SimulationEntityRegistry players,
        float rangeMeters)
    {
        if (mob.Actor is null)
        {
            return [];
        }

        IEnumerable<Guid> candidates;
        if (mob.Actor.Definition.KillCredit == WorldActorKillCreditIds.Contributors)
        {
            candidates = mob.Contributors.Union(mob.Healers).Order();
        }
        else if (mob.TagEntityId != 0)
        {
            candidates = mob.PartyTag?.Members ?? [mob.TagCharacterId];
        }
        else
        {
            return [];
        }

        var credits = new List<MobKillCredit>();
        foreach (var characterId in candidates)
        {
            if (TryCredit(mob, characterId, players, rangeMeters, out var credit))
            {
                credits.Add(credit);
            }
        }

        return credits;
    }

    public static void SplitGold(Combatant mob, List<MobKillCredit> credits, int gold)
    {
        if (credits.Count == 0 || gold == 0)
        {
            return;
        }

        var personal = mob.Actor!.Definition.KillCredit == WorldActorKillCreditIds.Contributors;
        for (var index = 0; index < credits.Count; index++)
        {
            credits[index] = credits[index] with { Gold = personal ? gold : gold / credits.Count };
        }

        if (!personal)
        {
            for (var left = gold % credits.Count; left > 0; left--)
            {
                var tag = mob.PartyTag!;
                var index = tag.Rotation.NextGold(tag, credits);
                credits[index] = credits[index] with { Gold = credits[index].Gold + 1 };
            }
        }
    }

    // Dead or alive, a player counts while it is in the world within range of the Mob.
    private static bool TryCredit(
        Combatant mob,
        Guid characterId,
        SimulationEntityRegistry players,
        float rangeMeters,
        out MobKillCredit credit)
    {
        credit = default;
        if (!players.TryGetPlayerByCharacterId(characterId, out var player) || player is null)
        {
            return false;
        }

        var state = player.Movement.State;
        var deltaX = state.PositionX - mob.Actor!.PositionX;
        var deltaY = state.PositionY - mob.Actor.PositionY;
        var deltaZ = state.PositionZ - mob.Actor.PositionZ;
        if ((deltaX * deltaX) + (deltaY * deltaY) + (deltaZ * deltaZ) > rangeMeters * rangeMeters)
        {
            return false;
        }

        credit = new MobKillCredit(characterId, player.NetworkEntityId);
        return true;
    }
}
