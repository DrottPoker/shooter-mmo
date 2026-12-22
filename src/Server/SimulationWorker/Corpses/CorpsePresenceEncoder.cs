using Mmorpg.GameProtocol;

namespace Mmorpg.SimulationWorker.Corpses;

// Encodes corpse presence for many viewers. An entry is the same bytes for every viewer with the
// same right to loot the corpse, so each is encoded once, when the first such viewer needs it, and
// copied into the packets of every other viewer. A corpse that changed without showing anything
// new, such as a wolf that lost one of its pelts, keeps the same array, so a viewer that was sent
// the same arrays already sees what its next presence would show. Not thread-safe.
public sealed class CorpsePresenceEncoder(IReadOnlyList<string> visibleEquipmentSlots)
{
    private const int EntriesPerPacket = 6;

    // The encoded length of a presence chunk without entries: the packet header and the chunk's
    // own fields, the last of which is the entry count in one byte.
    private static readonly int FixedLength = RealtimeProtocol.EncodeCorpsePresenceSnapshotChunk(
        new RealtimeCorpsePresenceSnapshotChunk(0, 0, 1, [])).Length;

    private readonly Dictionary<Guid, Encoded> encoded = [];
    private readonly List<int> packetEnds = [];
    private readonly Dictionary<(int Index, int Count), byte[]> fixedParts = [];
    private readonly byte[] packet = new byte[RealtimeProtocol.MaximumPacketSize];
    private uint fixedPartsSequence;

    // The entry of the corpse for a viewer that may or may not loot it.
    public byte[] EntryOf(ICorpseRuntimePresence corpse, bool isLootable)
    {
        ArgumentNullException.ThrowIfNull(corpse);
        if (!encoded.TryGetValue(corpse.CorpseId, out var current))
        {
            current = new Encoded();
            encoded.Add(corpse.CorpseId, current);
        }

        ref var entry = ref isLootable ? ref current.Lootable : ref current.Closed;
        // The stores replace the state of a corpse that changed, never its members.
        if (!ReferenceEquals(entry.Source, corpse))
        {
            var bytes = Encode(corpse, isLootable);
            entry = new Entry(corpse, entry.Bytes is { } previous && previous.AsSpan().SequenceEqual(bytes) ? previous : bytes);
        }

        return entry.Bytes!;
    }

    // Drops the entries of the corpses that are no longer active.
    public void KeepOnly(IReadOnlySet<Guid> activeCorpseIds)
    {
        ArgumentNullException.ThrowIfNull(activeCorpseIds);
        foreach (var corpseId in encoded.Keys)
        {
            if (!activeCorpseIds.Contains(corpseId))
            {
                encoded.Remove(corpseId);
            }
        }
    }

    // Cuts the entries, in corpse id order, into packets of at most EntriesPerPacket that each fit
    // the packet limit, and returns how many there are. No entry still makes one packet, which
    // tells the viewer that no corpse is near.
    public int Cut(IReadOnlyList<byte[]> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        packetEnds.Clear();
        var length = FixedLength;
        var first = 0;
        for (var index = 0; index < entries.Count; index++)
        {
            if (index > first
                && (index - first == EntriesPerPacket || length + entries[index].Length > RealtimeProtocol.MaximumPacketSize))
            {
                packetEnds.Add(index);
                first = index;
                length = FixedLength;
            }

            length += entries[index].Length;
        }

        packetEnds.Add(entries.Count);
        return packetEnds.Count;
    }

    // Writes one packet of the entries that Cut got last. The next call reuses its memory.
    public ReadOnlySpan<byte> Packet(uint sequence, IReadOnlyList<byte[]> entries, int index)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var first = index == 0 ? 0 : packetEnds[index - 1];
        var end = packetEnds[index];
        FixedPart(sequence, index, packetEnds.Count).CopyTo(packet, 0);
        packet[FixedLength - 1] = checked((byte)(end - first));
        var length = FixedLength;
        for (var entry = first; entry < end; entry++)
        {
            entries[entry].CopyTo(packet, length);
            length += entries[entry].Length;
        }

        return packet.AsSpan(0, length);
    }

    // The viewers of one broadcast share its sequence, and few of them get different counts.
    private byte[] FixedPart(uint sequence, int index, int count)
    {
        if (sequence != fixedPartsSequence)
        {
            fixedParts.Clear();
            fixedPartsSequence = sequence;
        }

        if (!fixedParts.TryGetValue((index, count), out var part))
        {
            part = RealtimeProtocol.EncodeCorpsePresenceSnapshotChunk(
                new RealtimeCorpsePresenceSnapshotChunk(sequence, checked((ushort)index), checked((ushort)count), []));
            fixedParts.Add((index, count), part);
        }

        return part;
    }

    // A player corpse carries its look with the items of its visible equipment slots, in their
    // order; without visible slots it wears nothing. A corpse whose look would not fit one packet
    // shows the default body.
    private byte[] Encode(ICorpseRuntimePresence corpse, bool isLootable)
    {
        return TryEncode(corpse, AppearanceOf(corpse.Look), isLootable)
            ?? TryEncode(corpse, null, isLootable)
            ?? throw new InvalidOperationException("One corpse presence entry exceeds the realtime packet limit.");
    }

    // The bytes that the entry adds to a chunk, from one chunk that holds it alone; null when that
    // chunk exceeds the packet limit.
    private static byte[]? TryEncode(
        ICorpseRuntimePresence corpse,
        RealtimeCharacterAppearance? appearance,
        bool isLootable)
    {
        var entry = new RealtimeCorpsePresence(
            corpse.CorpseId,
            checked((float)corpse.PositionX),
            checked((float)corpse.PositionY),
            checked((float)corpse.PositionZ),
            corpse.YawDegrees,
            new DateTimeOffset(DateTime.SpecifyKind(corpse.ExpiresAt, DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
            corpse.IsEmpty,
            isLootable,
            corpse.Source,
            corpse.PresentationKey,
            appearance);
        try
        {
            return RealtimeProtocol.EncodeCorpsePresenceSnapshotChunk(
                new RealtimeCorpsePresenceSnapshotChunk(0, 0, 1, [entry]))[FixedLength..];
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private RealtimeCharacterAppearance? AppearanceOf(CorpseLook? look)
    {
        if (look is null)
        {
            return null;
        }

        return new RealtimeCharacterAppearance(
            look.BodyModel,
            look.Choices
                .Take(RealtimeProtocolLimits.MaximumAppearanceChoices)
                .Select(choice => new RealtimeAppearanceChoice(choice.Kind, choice.Slot, choice.Option))
                .ToArray(),
            visibleEquipmentSlots
                .Select(slot => look.Equipment.FirstOrDefault(item => string.Equals(item.EquipmentSlotId, slot, StringComparison.Ordinal)))
                .Where(item => item is not null)
                .Take(RealtimeProtocolLimits.MaximumVisibleEquipment)
                .Select(item => new RealtimeVisibleEquipment(item!.EquipmentSlotId, item.DefinitionId))
                .ToArray(),
            look.HeadwearLowered,
            // A corpse uses no tool.
            string.Empty);
    }

    private sealed class Encoded
    {
        public Entry Lootable;
        public Entry Closed;
    }

    private readonly record struct Entry(ICorpseRuntimePresence? Source, byte[]? Bytes);
}
