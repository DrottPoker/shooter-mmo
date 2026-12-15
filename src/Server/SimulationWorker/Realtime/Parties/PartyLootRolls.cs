using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Corpses;
using Status = Mmorpg.GameProtocol.RealtimePartyLootStatus;

namespace Mmorpg.SimulationWorker.Realtime;

// One roll per rare entry. Only the credited characters may answer, even after disbanding.
internal sealed class PartyLootRolls(RealtimeSimulationClock clock, ICombatRandom random, int rate)
{
    private sealed class Roll(ulong id, uint deadline, PartyTag tag, IReadOnlyList<MobKillCredit> credits,
        MobCorpseLootSeed entry, Action<int> assign)
    {
        public ulong Id { get; } = id;
        public uint Deadline { get; } = deadline;
        public PartyTag Tag { get; } = tag;
        public IReadOnlyList<MobKillCredit> Credits { get; } = credits;
        public MobCorpseLootSeed Entry { get; } = entry;
        public Action<int> Assign { get; } = assign;
        public Dictionary<Guid, bool> Answers { get; } = [];
    }

    private readonly Dictionary<ulong, Roll> open = [];
    private readonly Queue<Roll> deadlines = [];
    private ulong nextId;

    public Action<Guid, RealtimePartyLootRoll>? Send { get; set; }

    public void Start(PartyTag tag, IReadOnlyList<MobKillCredit> credits, MobCorpseLootSeed entry, Action<int> assign)
    {
        var roll = new Roll(++nextId, unchecked(clock.ServerTick + (uint)(30 * rate)), tag, credits, entry, assign);
        open.Add(roll.Id, roll);
        deadlines.Enqueue(roll);
        foreach (var credit in credits)
        {
            Notify(roll, credit.CharacterId, Status.Open);
        }
    }

    public void Joined(Guid characterId)
    {
        foreach (var roll in open.Values)
        {
            if (!CombatTicks.IsReached(clock.ServerTick, roll.Deadline)
                && !roll.Answers.ContainsKey(characterId)
                && roll.Credits.Any(credit => credit.CharacterId == characterId))
            {
                Notify(roll, characterId, Status.Open);
            }
        }
    }

    public void Answer(Guid characterId, ulong id, bool participate)
    {
        if (!open.TryGetValue(id, out var roll) || CombatTicks.IsReached(clock.ServerTick, roll.Deadline)
            || !roll.Credits.Any(credit => credit.CharacterId == characterId)
            || !roll.Answers.TryAdd(characterId, participate))
        {
            return;
        }

        if (roll.Answers.Count == roll.Credits.Count)
        {
            Resolve(roll);
        }
        else
        {
            Notify(roll, characterId, Status.Answered);
        }
    }

    public void ProcessTick()
    {
        while (deadlines.TryPeek(out var roll))
        {
            if (open.ContainsKey(roll.Id))
            {
                if (!CombatTicks.IsReached(clock.ServerTick, roll.Deadline))
                {
                    return;
                }

                Resolve(roll);
            }

            deadlines.Dequeue();
        }
    }

    public void Clear()
    {
        open.Clear();
        deadlines.Clear();
    }

    private void Resolve(Roll roll)
    {
        open.Remove(roll.Id);
        var candidates = Enumerable.Range(0, roll.Credits.Count)
            .Where(index => roll.Answers.GetValueOrDefault(roll.Credits[index].CharacterId))
            .ToArray();
        var winner = candidates.Length == 0
            ? roll.Tag.Rotation.NextItem(roll.Tag, roll.Credits)
            : candidates[random.NextInclusive(0, candidates.Length - 1)];
        roll.Assign(winner);
        for (var index = 0; index < roll.Credits.Count; index++)
        {
            Notify(roll, roll.Credits[index].CharacterId, index == winner ? Status.Won : Status.Lost);
        }
    }

    private void Notify(Roll roll, Guid characterId, Status status)
    {
        var seconds = status == Status.Open
            ? (int)Math.Ceiling(unchecked(roll.Deadline - clock.ServerTick) / (double)rate)
            : 0;
        Send?.Invoke(characterId, new RealtimePartyLootRoll(
            roll.Id, roll.Entry.DefinitionId, roll.Entry.Quantity, status, seconds));
    }
}
