using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Appearance;
using Mmorpg.SimulationWorker.Corpses;
using Mmorpg.SimulationWorker.GameServiceApi;

namespace Mmorpg.SimulationWorker.Tests;

public sealed class CorpseRealtimeStateTests
{
    // A world boss leaves a corpse for every player it credited; each viewer sees one body, its
    // own when it has one, and every other corpse as it is.
    [Fact]
    public void AViewerSeesOneBodyOfEveryMobDeath()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var bystander = Guid.NewGuid();
        var group = Guid.NewGuid();
        var firstCorpse = LiveCorpse(group, first);
        var secondCorpse = LiveCorpse(group, second);
        var wolfCorpse = LiveCorpse(Guid.Empty, null);
        IReadOnlyList<ICorpseRuntimePresence> corpses = [firstCorpse, secondCorpse, wolfCorpse];

        var seenByFirst = CorpseLootRights.SelectForViewer(corpses, first);
        var seenBySecond = CorpseLootRights.SelectForViewer(corpses, second);
        var seenByBystander = CorpseLootRights.SelectForViewer(corpses, bystander);

        Assert.Equal(wolfCorpse.CorpseId, wolfCorpse.LootGroupId);
        Assert.Equal(
            new[] { firstCorpse.CorpseId, wolfCorpse.CorpseId }.Order(),
            seenByFirst.Select(corpse => corpse.CorpseId));
        Assert.Equal(
            new[] { secondCorpse.CorpseId, wolfCorpse.CorpseId }.Order(),
            seenBySecond.Select(corpse => corpse.CorpseId));
        var body = Assert.Single(seenByBystander, corpse => corpse.LootGroupId == group);
        Assert.Equal(new[] { firstCorpse.CorpseId, secondCorpse.CorpseId }.Min(), body.CorpseId);
        Assert.False(CorpseLootRights.CanLoot(body, bystander));
        Assert.Contains(seenByBystander, corpse => corpse.CorpseId == wolfCorpse.CorpseId);
    }

    private static LiveMobCorpseState LiveCorpse(Guid lootGroupId, Guid? owner)
    {
        var now = DateTime.UtcNow;
        return new LiveMobCorpseState(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "mob.feral_alpha",
            "local-shard-1",
            1d,
            0d,
            -1d,
            0f,
            MobCorpseLifecycleService.DefaultPresentationKey,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            1,
            now,
            now.AddMinutes(10),
            [new LiveMobCorpseLootEntry(Guid.NewGuid(), Guid.NewGuid(), "fixture.ore", 1, 0)])
        {
            OwnerCharacterId = owner,
            LootGroupId = lootGroupId
        };
    }

    [Fact]
    public void ViewerRegistryAllowsSharedCorpseButOnlyOnePerPeer()
    {
        var registry = new CorpseViewerRegistry();
        var corpse = Guid.NewGuid();
        var otherCorpse = Guid.NewGuid();

        Assert.True(registry.TryOpen(1, corpse, out _, out _));
        Assert.True(registry.TryOpen(2, corpse, out _, out _));
        Assert.True(registry.TryOpen(1, corpse, out _, out _));
        Assert.False(registry.TryOpen(1, otherCorpse, out var code, out _));
        Assert.Equal("corpse_interaction_active", code);
        Assert.Equal(new[] { 1, 2 }, registry.GetViewers(corpse));

        Assert.True(registry.Close(1, corpse));
        Assert.False(registry.IsViewing(1, corpse));
        Assert.True(registry.IsViewing(2, corpse));
        Assert.Equal(new[] { 2 }, registry.CloseCorpse(corpse));
        Assert.Empty(registry.GetViewers(corpse));
    }

    [Fact]
    public void OpenSendsTheOpenerASnapshotAndOtherViewersTheDelta()
    {
        var corpseId = Guid.NewGuid();
        var containerId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var cached = CreateSnapshot(corpseId, 4, containerId, 7, itemId, 5, 6);
        var current = CreateSnapshot(corpseId, 5, containerId, 8, itemId, 6, 4);

        var open = CorpseStateDistribution.Plan(cached, current, hasMutation: false);

        Assert.True(open.CachesResult);
        Assert.NotEmpty(open.RequesterChunks);
        Assert.All(open.RequesterChunks, chunk =>
            Assert.Equal(RealtimeCorpseViewUpdateKind.Snapshot, chunk.UpdateKind));
        Assert.Equal(5, open.RequesterChunks[^1].Revision);
        Assert.False(open.RequesterReceivesViewerChunks);
        var delta = Assert.Single(open.ViewerChunks);
        Assert.Equal(RealtimeCorpseViewUpdateKind.Delta, delta.UpdateKind);
        Assert.Equal(4, delta.BaseRevision);
    }

    [Fact]
    public void FirstOpenSendsOnlyTheOpenerASnapshot()
    {
        var current = CreateSnapshot(Guid.NewGuid(), 5, Guid.NewGuid(), 8, Guid.NewGuid(), 6, 4);

        var open = CorpseStateDistribution.Plan(null, current, hasMutation: false);

        Assert.True(open.CachesResult);
        Assert.All(open.RequesterChunks, chunk =>
            Assert.Equal(RealtimeCorpseViewUpdateKind.Snapshot, chunk.UpdateKind));
        Assert.NotEmpty(open.RequesterChunks);
        Assert.Empty(open.ViewerChunks);
    }

    [Fact]
    public void MutationSendsEveryViewerIncludingTheRequesterTheDelta()
    {
        var corpseId = Guid.NewGuid();
        var containerId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var cached = CreateSnapshot(corpseId, 4, containerId, 7, itemId, 5, 6);
        var current = CreateSnapshot(corpseId, 5, containerId, 8, itemId, 6, 4);

        var mutation = CorpseStateDistribution.Plan(cached, current, hasMutation: true);

        Assert.True(mutation.CachesResult);
        Assert.Empty(mutation.RequesterChunks);
        Assert.True(mutation.RequesterReceivesViewerChunks);
        Assert.Equal(
            RealtimeCorpseViewUpdateKind.Delta,
            Assert.Single(mutation.ViewerChunks).UpdateKind);
    }

    [Fact]
    public void StaleResultKeepsTheCacheAndOnlyAnOpenerReceivesTheCachedSnapshot()
    {
        var corpseId = Guid.NewGuid();
        var containerId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var cached = CreateSnapshot(corpseId, 6, containerId, 9, itemId, 7, 3);
        var stale = CreateSnapshot(corpseId, 5, containerId, 8, itemId, 6, 4);

        var open = CorpseStateDistribution.Plan(cached, stale, hasMutation: false);
        var mutation = CorpseStateDistribution.Plan(cached, stale, hasMutation: true);

        Assert.False(open.CachesResult);
        Assert.Equal(6, open.RequesterChunks[^1].Revision);
        Assert.Empty(open.ViewerChunks);
        Assert.False(mutation.CachesResult);
        Assert.Empty(mutation.RequesterChunks);
        Assert.Empty(mutation.ViewerChunks);
    }

    [Fact]
    public void TargetedDeltaCarriesOnlyChangedSlotsAndRevision()
    {
        var corpseId = Guid.NewGuid();
        var containerId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var previous = CreateSnapshot(
            corpseId,
            4,
            containerId,
            7,
            itemId,
            5,
            6);
        var current = CreateSnapshot(
            corpseId,
            5,
            containerId,
            8,
            itemId,
            6,
            4);

        var chunks = CorpseRealtimePacketBuilder.BuildDelta(previous, current);

        var chunk = Assert.Single(chunks);
        Assert.Equal(RealtimeCorpseViewUpdateKind.Delta, chunk.UpdateKind);
        Assert.Equal(4, chunk.BaseRevision);
        Assert.Equal(5, chunk.Revision);
        Assert.False(chunk.ReplaceSection);
        var changedSlot = Assert.Single(chunk.Slots);
        Assert.Equal(0, changedSlot.SlotIndex);
        Assert.Equal(4, changedSlot.Item.Quantity);
        Assert.True(
            RealtimeProtocol.EncodeCorpseViewStateChunk(chunk).Length
                <= RealtimeProtocol.MaximumPacketSize);
    }

    [Fact]
    public void BagContainerIdentityChangeReplacesWholeSection()
    {
        var corpseId = Guid.NewGuid();
        var previous = CreateSnapshot(
            corpseId,
            9,
            Guid.NewGuid(),
            3,
            Guid.NewGuid(),
            1,
            2,
            "bag");
        var current = CreateSnapshot(
            corpseId,
            10,
            Guid.NewGuid(),
            4,
            Guid.NewGuid(),
            1,
            3,
            "bag");

        var chunks = CorpseRealtimePacketBuilder.BuildDelta(previous, current);

        Assert.All(chunks, chunk => Assert.True(chunk.ReplaceSection));
        Assert.Equal(3, chunks.Sum(chunk => chunk.Slots.Length));
    }

    [Fact]
    public void PresenceBuilderKeepsUnicodeNamesInsideMtu()
    {
        var now = DateTime.UtcNow;
        var corpses = Enumerable.Range(0, 8)
            .Select(index => new DurableCorpseState(
                Guid.NewGuid(),
                null,
                RealtimeCorpseSource.Character(new string('Ö', 128)),
                "local-city-1",
                index,
                0,
                0,
                0,
                0,
                0,
                1,
                "player_corpse",
                index,
                now,
                now.AddMinutes(5),
                false,
                Array.Empty<CorpseSectionState>()))
            .ToArray();

        var chunks = Decode(Presence(3, corpses, Guid.NewGuid()));

        Assert.Equal(8, chunks.Sum(chunk => chunk.Corpses.Length));
        Assert.All(chunks, chunk => Assert.True(
            RealtimeProtocol.EncodeCorpsePresenceSnapshotChunk(chunk).Length
                <= RealtimeProtocol.MaximumPacketSize));
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(90d)]
    [InlineData(-135d)]
    [InlineData(179d)]
    public void PresenceCarriesTheFacingOfAPlayerCorpse(double yawDegrees)
    {
        // A player corpse stores the facing of its character as a turn around Y, as the death
        // request builds it.
        var halfYaw = yawDegrees * Math.PI / 360d;
        var now = DateTime.UtcNow;
        var corpse = new DurableCorpseState(
            Guid.NewGuid(),
            null,
            RealtimeCorpseSource.Character("Fallen Hero"),
            "local-shard-1",
            1,
            0,
            2,
            0,
            Math.Sin(halfYaw),
            0,
            Math.Cos(halfYaw),
            "corpse.remains",
            1,
            now,
            now.AddMinutes(5),
            false,
            Array.Empty<CorpseSectionState>());

        var presence = Decode(Presence(1, [corpse], Guid.NewGuid())).Single().Corpses.Single();

        Assert.Equal(yawDegrees, presence.YawDegrees, 3);
        Assert.Equal(0f, CorpseFacing.YawDegrees(0, 0, 0, 1));
    }

    [Fact]
    public void PresenceShowsAPlayerCorpsesLookWithOnlyItsVisibleEquipmentInSlotOrder()
    {
        var now = DateTime.UtcNow;
        var player = new DurableCorpseState(
            Guid.NewGuid(),
            Guid.NewGuid(),
            RealtimeCorpseSource.Character("Fallen Hero"),
            "local-shard-1",
            1,
            0,
            2,
            0,
            0,
            0,
            1,
            "corpse.player",
            1,
            now,
            now.AddMinutes(5),
            false,
            Array.Empty<CorpseSectionState>())
        {
            Look = new CorpseLook(
                "Human_Female",
                [new SimulationAppearanceChoice("hair", "", "DarkBrownHair")],
                [
                    new CharacterLookItem("main_hand", "item.short_bow"),
                    new CharacterLookItem("back", "clothing.wool_cloak"),
                    new CharacterLookItem("head", "clothing.wool_hood")
                ],
                HeadwearLowered: true)
        };
        var mob = player with { CorpseId = Guid.NewGuid(), SourceCharacterId = null, Look = null };

        var presence = Decode(Presence(1, [player, mob], Guid.NewGuid(), "head", "body", "back"))
            .Single()
            .Corpses
            .ToDictionary(corpse => corpse.CorpseId);

        var appearance = presence[player.CorpseId].Appearance;
        Assert.Equal("Human_Female", appearance!.BodyModel);
        Assert.Equal("DarkBrownHair", Assert.Single(appearance.Choices).Option);
        Assert.Equal(["head", "back"], appearance.Equipment.Select(item => item.EquipmentSlotId));
        // The corpse keeps the hood as the character wore it when it died.
        Assert.True(appearance.HeadwearLowered);
        Assert.Null(presence[mob.CorpseId].Appearance);
    }

    [Fact]
    public void ViewBuilderDynamicallyPacksUnicodeStateInsideMtu()
    {
        var snapshot = CreateSnapshot(
            Guid.NewGuid(),
            12,
            Guid.NewGuid(),
            8,
            Guid.NewGuid(),
            3,
            2,
            slotCapacity: 8,
            fillEverySlot: true,
            definitionId: new string('d', 128)) with
        {
            SourceCharacterName = new string('\u754c', 128),
            PresentationKey = new string('p', 128)
        };

        var chunks = CorpseRealtimePacketBuilder.BuildSnapshot(snapshot);

        Assert.True(chunks.Count > 2);
        Assert.Equal(8, chunks.Sum(chunk => chunk.Slots.Length));
        Assert.All(chunks, chunk => Assert.True(
            RealtimeProtocol.EncodeCorpseViewStateChunk(chunk).Length
                <= RealtimeProtocol.MaximumPacketSize));
    }

    private static CorpseViewSnapshotResponse CreateSnapshot(
        Guid corpseId,
        long revision,
        Guid containerId,
        long containerRevision,
        Guid itemId,
        long itemRevision,
        int quantity,
        string sectionKind = "general_inventory",
        int slotCapacity = 3,
        bool fillEverySlot = false,
        string definitionId = "fixture.ore")
    {
        var slots = Enumerable.Range(0, slotCapacity)
            .Select(index => new CorpseViewSlotResponse(
                index,
                "general",
                Array.Empty<string>(),
                index == 0 || fillEverySlot
                    ? new CorpseViewItemResponse(
                        index == 0 ? itemId : Guid.NewGuid(),
                        definitionId,
                        quantity,
                        itemRevision,
                        null,
                        null)
                    : null))
            .ToArray();
        return new CorpseViewSnapshotResponse(
            corpseId,
            null,
            "Fallen Hero",
            "local-city-1",
            0,
            0,
            -1,
            "player_corpse",
            revision,
            DateTime.UtcNow,
            DateTime.UtcNow.AddMinutes(5),
            [
                new CorpseViewSectionResponse(
                    sectionKind,
                    containerId,
                    "corpse_" + sectionKind,
                    containerRevision,
                    slots.Length,
                    slots)
            ],
            Array.Empty<CorpsePresentationSnapshotResponse>());
    }

    // The presence packets are cut by adding the lengths of their entries and put together from
    // the entries' bytes. They are the packets that encoding every candidate chunk to see whether
    // it fits makes, also around the packet limit and with looks too large for any packet.
    [Fact]
    public void PresenceChunksAreTheOnesThatEncodingEveryCandidateChunkCuts()
    {
        var random = new Random(20261116);
        string[] visible = ["head", "body", "legs", "hands", "feet", "back"];
        var withoutLook = 0;
        var multiChunk = 0;
        for (var round = 0; round < 400; round++)
        {
            var viewer = Guid.NewGuid();
            var corpses = Enumerable.Range(0, random.Next(0, 40))
                .Select(_ => RandomPlayerCorpse(random, viewer))
                .ToArray();

            var built = Presence(7, corpses, viewer, visible);

            // Each entry as the encoder makes it for its corpse alone, with the default body
            // when its look does not fit a packet.
            var entries = corpses
                .OrderBy(corpse => corpse.CorpseId)
                .Select(corpse => Decode(Presence(7, [corpse], viewer, visible)).Single().Corpses.Single())
                .ToArray();
            withoutLook += entries.Count(entry => entry.Appearance is null);
            multiChunk += built.Length > 1 ? 1 : 0;
            Assert.Equal(
                CutByEncoding(7, entries).Select(chunk => Convert.ToHexString(RealtimeProtocol.EncodeCorpsePresenceSnapshotChunk(chunk))),
                built.Select(Convert.ToHexString));
        }

        // The rounds covered both edges.
        Assert.True(withoutLook > 0);
        Assert.True(multiChunk > 0);
    }

    // Viewers with the same right to loot a corpse share its entry, and a change that shows
    // nothing new keeps it, so nobody is sent the same presence twice.
    [Fact]
    public void ACorpseKeepsItsEntryUntilItShowsSomethingElse()
    {
        var viewer = Guid.NewGuid();
        var corpse = RandomPlayerCorpse(new Random(1), viewer) with { IsEmpty = false };
        var encoder = new CorpsePresenceEncoder(["head"]);
        var lootable = encoder.EntryOf(corpse, true);
        var closed = encoder.EntryOf(corpse, false);

        Assert.NotSame(lootable, closed);
        Assert.Same(lootable, encoder.EntryOf(corpse, true));
        Assert.Same(closed, encoder.EntryOf(corpse, false));

        var looted = corpse with { Revision = corpse.Revision + 1 };
        Assert.Same(lootable, encoder.EntryOf(looted, true));
        Assert.Same(closed, encoder.EntryOf(looted, false));

        var emptied = looted with { Revision = looted.Revision + 1, IsEmpty = true };
        Assert.NotEqual(lootable, encoder.EntryOf(emptied, true));
        Assert.NotEqual(closed, encoder.EntryOf(emptied, false));

        var before = encoder.EntryOf(emptied, true);
        encoder.KeepOnly(new HashSet<Guid> { emptied.CorpseId });
        Assert.Same(before, encoder.EntryOf(emptied, true));
        encoder.KeepOnly(new HashSet<Guid>());
        Assert.NotSame(before, encoder.EntryOf(emptied, true));
    }

    // The packets that a viewer is sent for the corpses.
    private static byte[][] Presence(uint sequence, IEnumerable<ICorpseRuntimePresence> corpses, Guid viewer, params string[] visible)
    {
        var encoder = new CorpsePresenceEncoder(visible);
        var entries = corpses.OrderBy(corpse => corpse.CorpseId)
            .Select(corpse => encoder.EntryOf(corpse, CorpseLootRights.CanLoot(corpse, viewer)))
            .ToArray();
        return [.. Enumerable.Range(0, encoder.Cut(entries)).Select(index => encoder.Packet(sequence, entries, index).ToArray())];
    }

    private static RealtimeCorpsePresenceSnapshotChunk[] Decode(byte[][] packets)
    {
        return [.. packets.Select(packet =>
        {
            Assert.True(RealtimeProtocol.TryDecodeCorpsePresenceSnapshotChunk(packet, out var chunk, out var error), error);
            return chunk;
        })];
    }

    // Every candidate chunk encoded to see whether it fits.
    private static RealtimeCorpsePresenceSnapshotChunk[] CutByEncoding(uint sequence, RealtimeCorpsePresence[] entries)
    {
        static bool Fits(uint sequence, IReadOnlyCollection<RealtimeCorpsePresence> chunk)
        {
            try
            {
                RealtimeProtocol.EncodeCorpsePresenceSnapshotChunk(new RealtimeCorpsePresenceSnapshotChunk(sequence, 0, 1, chunk.ToArray()));
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        var batches = new List<RealtimeCorpsePresence[]>();
        var current = new List<RealtimeCorpsePresence>();
        foreach (var entry in entries)
        {
            var candidate = current.Append(entry).ToArray();
            if (current.Count > 0 && (candidate.Length > 6 || !Fits(sequence, candidate)))
            {
                batches.Add([.. current]);
                current.Clear();
            }

            current.Add(entry);
            Assert.True(Fits(sequence, current));
        }

        if (current.Count > 0 || batches.Count == 0)
        {
            batches.Add([.. current]);
        }

        return [.. batches.Select((batch, index) => new RealtimeCorpsePresenceSnapshotChunk(sequence, (ushort)index, (ushort)batches.Count, batch))];
    }

    // A player corpse with a look of random size, from none to more than one packet holds, that
    // the viewer may or may not loot.
    private static DurableCorpseState RandomPlayerCorpse(Random random, Guid viewer)
    {
        static string Text(Random random, int length) =>
            new(Enumerable.Range(0, Math.Max(1, length)).Select(_ => (char)('a' + random.Next(26))).ToArray());

        var now = DateTime.UtcNow;
        var size = random.Next(4);
        var look = size == 0
            ? null
            : new CorpseLook(
                Text(random, random.Next(4, 64)),
                [.. Enumerable.Range(0, random.Next(0, size * 6))
                    .Select(_ => new SimulationAppearanceChoice(Text(random, random.Next(1, 33)), Text(random, random.Next(1, 33)), Text(random, random.Next(1, 65))))],
                [.. new[] { "head", "body", "legs", "hands", "feet", "back", "main_hand" }
                    .Where(_ => random.Next(2) == 0)
                    .Select(slot => new CharacterLookItem(slot, Text(random, random.Next(1, 65))))],
                random.Next(2) == 0);
        return new DurableCorpseState(
            Guid.NewGuid(),
            Guid.NewGuid(),
            RealtimeCorpseSource.Character(Text(random, random.Next(3, 24))),
            "local-shard-1",
            random.NextDouble() * 100d,
            0,
            random.NextDouble() * 100d,
            0,
            0,
            0,
            1,
            "corpse.player",
            1,
            now,
            now.AddMinutes(5),
            random.Next(4) == 0,
            Array.Empty<CorpseSectionState>())
        {
            Look = look,
            OwnerCharacterId = random.Next(3) == 0 ? viewer : null
        };
    }
}
