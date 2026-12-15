using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Realtime;

// Seat ids survive a reconnect but never a departure. A delayed command cannot
// address a replacement member, even if the same character rejoins.
internal sealed class PartySeat(ulong id, ActiveSimulationSession session, ulong entityId)
{
    public ulong Id { get; } = id;
    public Guid CharacterId { get; } = session.CharacterId;
    public string Name { get; } = session.CharacterName;
    public ulong EntityId { get; set; } = entityId;
    public bool Connected { get; set; } = true;
    public uint ExpiresAt { get; set; }
    public PartyVitals Vitals { get; set; } = new(session.Progression?.Level ?? 1, 0, 0, 0, 0, false);
}

internal readonly record struct PartyVitals(int Level, int Health, int MaximumHealth, int Mana, int MaximumMana, bool Dead);

internal sealed class Party
{
    // Join order also determines succession.
    public List<PartySeat> Seats { get; } = [];
    public PartyLootRotation LootRotation { get; } = new();
    public PartySeat? Leader { get; set; }

    public PartySeat Member(Guid id) => Seats.First(seat => seat.CharacterId == id);

    public void ElectLeader()
    {
        if (Leader is not { Connected: true })
        {
            Leader = Seats.Find(static seat => seat.Connected);
        }
    }
}

// Shared by combat and the party feature on the simulation thread.
internal sealed class PartyRoster
{
    private readonly Dictionary<Guid, Party> byCharacter = [];
    private readonly HashSet<Party> parties = [];
    private ulong nextSeat;

    public HashSet<Party>.Enumerator GetEnumerator() => parties.GetEnumerator();

    public Party? Find(Guid characterId) => byCharacter.GetValueOrDefault(characterId);

    public bool Together(Guid first, Guid second)
    {
        return byCharacter.TryGetValue(first, out var party) && party == Find(second);
    }

    public void Add(Party party, ActiveSimulationSession session, ulong entityId)
    {
        var seat = new PartySeat(++nextSeat, session, entityId);
        byCharacter.Add(seat.CharacterId, party);
        parties.Add(party);
        party.Seats.Add(seat);
        party.Leader ??= seat;
    }

    public void Remove(Party party, PartySeat seat)
    {
        byCharacter.Remove(seat.CharacterId);
        party.Seats.Remove(seat);
        if (party.Leader == seat)
        {
            party.Leader = null;
            party.ElectLeader();
        }

        if (party.Seats.Count == 0)
        {
            parties.Remove(party);
        }
    }

    public void Clear()
    {
        byCharacter.Clear();
        parties.Clear();
    }
}
