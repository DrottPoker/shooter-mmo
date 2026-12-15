using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Actors;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// Mob tagging, shared kills and personal corpse rights over real UDP.
public sealed class RealtimeMobTaggingTests
{
    [Fact]
    public async Task TheFirstPlayerToDamageAMobTagsItForEveryViewer()
    {
        await using var harness = Create(WolfNextToTheSpawn(respawnSeconds: 30f), minimumDamage: 1);
        var tagger = AddArcher(harness, "Quick Tagger");
        var helper = AddArcher(harness, "Late Helper");
        await harness.StartAsync();
        var taggerClient = await harness.JoinAsync(tagger);
        var helperClient = await harness.JoinAsync(helper);
        var wolf = await WaitForWolfAsync(harness, taggerClient);
        var taggerEntityId = taggerClient.JoinAccepted!.ControlledEntityId;

        taggerClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(
            () => States(helperClient).Any(value => value.EntityId == wolf.EntityId && value.TaggedByEntityId == taggerEntityId),
            "the helper to see the wolf tagged");
        helperClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        var helperEntityId = helperClient.JoinAccepted!.ControlledEntityId;
        await harness.PollUntilAsync(
            () => Events(taggerClient).Any(value => value.Kind == RealtimeCombatEventKind.Hit
                && value.SourceEntityId == helperEntityId
                && value.TargetEntityId == wolf.EntityId),
            "the helper's arrow to hit the wolf");

        // The helper's damage never takes the tag over.
        Assert.All(
            States(taggerClient).Where(value => value.EntityId == wolf.EntityId && value.TaggedByEntityId != 0),
            value => Assert.Equal(taggerEntityId, value.TaggedByEntityId));
        Assert.All(
            States(taggerClient).Where(value => value.EntityId == taggerEntityId || value.EntityId == helperEntityId),
            value => Assert.Equal(0ul, value.TaggedByEntityId));
    }

    // The wolf stands within reach of the spawn, so both players may open its corpse there.
    [Fact]
    public async Task OnlyTheTaggerMayLootTheCorpse()
    {
        await using var harness = Create(WolfNextToTheSpawn(respawnSeconds: 30f, x: 1f), minimumDamage: 100);
        var tagger = AddArcher(harness, "Lucky Tagger");
        var bystander = AddArcher(harness, "Hopeful Bystander");
        await harness.StartAsync();
        var taggerClient = await harness.JoinAsync(tagger);
        var bystanderClient = await harness.JoinAsync(bystander);
        var wolf = await WaitForWolfAsync(harness, taggerClient);

        taggerClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(
            () => harness.LiveMobCorpseStore!.ListActive().Any(corpse => corpse.SourceActorRuntimeId == wolf.RuntimeActorId),
            "the wolf's corpse");
        var corpse = harness.LiveMobCorpseStore!.ListActive().Single(value => value.SourceActorRuntimeId == wolf.RuntimeActorId);
        Assert.Equal(tagger.CharacterId, corpse.OwnerCharacterId);
        await harness.PollUntilAsync(
            () => Presence(taggerClient, corpse.CorpseId) is not null && Presence(bystanderClient, corpse.CorpseId) is not null,
            "both players to see the corpse");
        Assert.True(Presence(taggerClient, corpse.CorpseId)!.IsLootable);
        Assert.False(Presence(bystanderClient, corpse.CorpseId)!.IsLootable);

        bystanderClient.SendCorpseIntent(RealtimeCorpseInteractionIntent.CreateOpen(Guid.NewGuid(), corpse.CorpseId));
        taggerClient.SendCorpseIntent(RealtimeCorpseInteractionIntent.CreateOpen(Guid.NewGuid(), corpse.CorpseId));
        await harness.PollUntilAsync(
            () => Results(bystanderClient).Count == 1 && Results(taggerClient).Count == 1,
            "both open results");

        var refused = Assert.Single(Results(bystanderClient));
        Assert.False(refused.Succeeded);
        Assert.Equal(RealtimeCorpseViewClosureCodes.NotLootable, refused.Error!.Code);
        var opened = Assert.Single(Results(taggerClient));
        Assert.True(opened.Succeeded, opened.Error?.Code);
    }

    // The wolf stands just outside its detection range, so it dies to the first arrow where it
    // stood, eight and a half metres from the archer.
    [Fact]
    public async Task ATaggerBeyondTheCreditRangeLeavesTheCorpseToEveryone()
    {
        await using var harness = Create(
            WolfNextToTheSpawn(respawnSeconds: 30f, x: 8.5f),
            minimumDamage: 100,
            killCreditRangeMeters: 1f);
        var archer = AddArcher(harness, "Distant Archer");
        var bystander = AddArcher(harness, "Nearby Bystander");
        await harness.StartAsync();
        var archerClient = await harness.JoinAsync(archer);
        var bystanderClient = await harness.JoinAsync(bystander);
        var wolf = await WaitForWolfAsync(harness, archerClient);

        archerClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(
            () => harness.LiveMobCorpseStore!.ListActive().Any(corpse => corpse.SourceActorRuntimeId == wolf.RuntimeActorId),
            "the wolf's corpse");

        var corpse = harness.LiveMobCorpseStore!.ListActive().Single(value => value.SourceActorRuntimeId == wolf.RuntimeActorId);
        Assert.Null(corpse.OwnerCharacterId);
        await harness.PollUntilAsync(
            () => Presence(bystanderClient, corpse.CorpseId) is not null,
            "the bystander to see the corpse");
        Assert.True(Presence(bystanderClient, corpse.CorpseId)!.IsLootable);
    }

    [Fact]
    public async Task AMobThatGivesUpTheFightIsFreeAgain()
    {
        var document = WolfNextToTheSpawn(respawnSeconds: 30f, x: 6f);
        var definition = document.Catalog.Actors.Single(actor => actor.Id == "mob.feral_wolf");
        document.Catalog.BrainProfiles.Single(profile => profile.Id == definition.BrainProfileId).LeashRange = 3f;
        await using var harness = Create(document, minimumDamage: 1);
        var tagger = AddArcher(harness, "Fleeting Tagger");
        await harness.StartAsync();
        var client = await harness.JoinAsync(tagger);
        var wolf = await WaitForWolfAsync(harness, client);
        var taggerEntityId = client.JoinAccepted!.ControlledEntityId;

        client.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(
            () => States(client).Any(value => value.EntityId == wolf.EntityId && value.TaggedByEntityId == taggerEntityId),
            "the wolf to be tagged");
        await harness.PollUntilAsync(
            () => States(client).Any(value => value.EntityId == wolf.EntityId && value.LifeState == RealtimeCombatLifeState.Evading),
            "the wolf to give up past its leash");

        Assert.All(
            States(client).Where(value => value.EntityId == wolf.EntityId && value.LifeState == RealtimeCombatLifeState.Evading),
            value => Assert.Equal(0ul, value.TaggedByEntityId));
    }

    // A world boss credits every player who damaged it and leaves each a corpse of its own,
    // while a bystander sees one body it may not loot.
    [Fact]
    public async Task AWorldBossGivesEveryContributorACorpseOfTheirOwn()
    {
        var document = WolfNextToTheSpawn(respawnSeconds: 30f, x: 1f);
        document.Catalog.Actors.Single(actor => actor.Id == "mob.feral_wolf").KillCredit = WorldActorKillCreditIds.Contributors;
        await using var harness = Create(document, minimumDamage: 20);
        var first = AddArcher(harness, "First Contributor");
        var second = AddArcher(harness, "Second Contributor");
        var bystander = AddArcher(harness, "Idle Bystander");
        await harness.StartAsync();
        var firstClient = await harness.JoinAsync(first);
        var secondClient = await harness.JoinAsync(second);
        var bystanderClient = await harness.JoinAsync(bystander);
        var wolf = await WaitForWolfAsync(harness, firstClient);
        var secondEntityId = secondClient.JoinAccepted!.ControlledEntityId;

        firstClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        secondClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(
            () => harness.LiveMobCorpseStore!.ListActive().Count(corpse => corpse.SourceActorRuntimeId == wolf.RuntimeActorId) == 2,
            "a corpse for each contributor");

        var corpses = harness.LiveMobCorpseStore!.ListActive()
            .Where(corpse => corpse.SourceActorRuntimeId == wolf.RuntimeActorId)
            .ToArray();
        Assert.Equal(
            new[] { first.CharacterId, second.CharacterId }.Order(),
            corpses.Select(corpse => corpse.OwnerCharacterId!.Value).Order());
        Assert.Single(corpses.Select(corpse => corpse.LootGroupId).Distinct());
        Assert.Contains(Events(firstClient), value => value.Kind == RealtimeCombatEventKind.Hit
            && value.SourceEntityId == secondEntityId
            && value.TargetEntityId == wolf.EntityId);
        Assert.All(
            States(firstClient).Where(value => value.EntityId == wolf.EntityId),
            value => Assert.Equal(0ul, value.TaggedByEntityId));

        await harness.PollUntilAsync(
            () => LatestPresence(firstClient).Count == 1
                && LatestPresence(secondClient).Count == 1
                && LatestPresence(bystanderClient).Count == 1,
            "one body for every player");
        var seenByFirst = Assert.Single(LatestPresence(firstClient));
        var seenBySecond = Assert.Single(LatestPresence(secondClient));
        var seenByBystander = Assert.Single(LatestPresence(bystanderClient));
        Assert.Equal(corpses.Single(corpse => corpse.OwnerCharacterId == first.CharacterId).CorpseId, seenByFirst.CorpseId);
        Assert.Equal(corpses.Single(corpse => corpse.OwnerCharacterId == second.CharacterId).CorpseId, seenBySecond.CorpseId);
        Assert.True(seenByFirst.IsLootable);
        Assert.True(seenBySecond.IsLootable);
        Assert.False(seenByBystander.IsLootable);
    }

    [Fact]
    public async Task SharedKillRollsOneTableAndProtectsIndividualSharesEvenAfterDisband()
    {
        var document = WolfNextToTheSpawn(30f, 1f);
        var profile = document.Catalog.LootProfiles.Single(value => value.Id == "mob.feral_wolf");
        profile.Gold = 5;
        profile.Entries[1].Rare = true;
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            EnableWorldActors = true,
            EnableMobCorpses = true,
            EnableQuests = true,
            WorldActorDocument = document,
            ItemCatalog = TestCatalog(minimumDamage: 100, maximumDamage: 100),
            CombatRules = TestRules(respawnSeconds: 30f),
            CombatRandom = new LowestRoll()
        });
        var first = AddArcher(harness, "Shared Hunter");
        var second = AddArcher(harness, "Shared Healer");
        var outsider = AddArcher(harness, "Late Helper");
        harness.GameService.OnQuestOperation = (_, request, _) => Task.FromResult(
            ScriptedGameServiceHandler.CommittedQuestOperation(request, 0, 0));
        await harness.StartAsync();
        var hunter = await harness.JoinAsync(first);
        var healer = await harness.JoinAsync(second);
        var other = await harness.JoinAsync(outsider);
        var wolf = await WaitForWolfAsync(harness, hunter);
        var healerId = healer.JoinAccepted!.ControlledEntityId;
        await harness.PollUntilAsync(() => States(hunter).Any(state => state.EntityId == healerId), "the healer to spawn");
        Send(hunter, RealtimePartyIntentKind.Invite, healerId);
        await harness.PollUntilAsync(() => Invitations().Count != 0, "the party invitation");
        Send(healer, RealtimePartyIntentKind.Accept, Invitations()[0].InvitationId);
        await harness.PollUntilAsync(() => Roster().Count != 0, "the healer to join");
        hunter.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(() => Rolls(healer).Count > 0 && Rolls(hunter).Count > 0
            && harness.GameService.QuestOperations.Count == 2, "both shares and a rare roll");
        var roll = Assert.Single(Rolls(healer));
        Assert.Equal(30, roll.SecondsLeft);
        Assert.Equal(roll.RollId, Assert.Single(Rolls(hunter)).RollId);
        Assert.Empty(Rolls(other));
        Assert.Empty(harness.LiveMobCorpseStore!.ListActive());
        var credits = harness.GameService.QuestOperations.ToDictionary(value => value.CharacterId);
        Assert.Equal((2, 3), (credits[first.CharacterId].CreditedPlayers, credits[first.CharacterId].MobGold));
        Assert.Equal((2, 2), (credits[second.CharacterId].CreditedPlayers, credits[second.CharacterId].MobGold));
        Send(healer, RealtimePartyIntentKind.Leave, Roster()[0].Members[1].SeatId);
        await harness.PollUntilAsync(() => Roster()[^1].Members.Length == 0, "party disband");
        Send(other, RealtimePartyIntentKind.Roll, roll.RollId);
        Send(hunter, RealtimePartyIntentKind.Pass, roll.RollId);
        Send(hunter, RealtimePartyIntentKind.Roll, roll.RollId);
        Send(healer, RealtimePartyIntentKind.Roll, roll.RollId);
        await harness.PollUntilAsync(() => harness.LiveMobCorpseStore.ListActive().Count == 2
            && Rolls(healer)[^1].Status == RealtimePartyLootStatus.Won, "the reserved stack");
        var shares = harness.LiveMobCorpseStore.ListActive().ToDictionary(value => value.OwnerCharacterId!.Value);
        Assert.Equal(shares[first.CharacterId].LootGroupId, shares[second.CharacterId].LootGroupId);
        Assert.Equal("material.wolf_pelt", Assert.Single(shares[first.CharacterId].Loot).DefinitionId);
        var stack = Assert.Single(shares[second.CharacterId].Loot);
        Assert.Equal(("ammunition.bronze_arrow", 3), (stack.DefinitionId, stack.Quantity));
        await harness.PollUntilAsync(() => LatestPresence(healer).SingleOrDefault()?.CorpseId == shares[second.CharacterId].CorpseId
            && LatestPresence(other).Count == 1,
            "a single visible body");
        Assert.Equal(shares[second.CharacterId].CorpseId, Assert.Single(LatestPresence(healer)).CorpseId);
        Assert.False(Assert.Single(LatestPresence(other)).IsLootable);

        IReadOnlyList<RealtimePartyInvitation> Invitations() => healer.Decode<RealtimePartyInvitation>(
            RealtimeMessageType.PartyInvitation, RealtimeProtocol.TryDecodePartyInvitation);
        IReadOnlyList<RealtimePartyState> Roster() => healer.Decode<RealtimePartyState>(
            RealtimeMessageType.PartyState, RealtimeProtocol.TryDecodePartyState);
        static IReadOnlyList<RealtimePartyLootRoll> Rolls(RealtimeRecordingClient client) => client.Decode<RealtimePartyLootRoll>(
            RealtimeMessageType.PartyLootRoll, RealtimeProtocol.TryDecodePartyLootRoll);
        static void Send(RealtimeRecordingClient client, RealtimePartyIntentKind kind, ulong target) =>
            client.Send(RealtimeProtocol.EncodePartyIntent(new RealtimePartyIntent(kind, target)));
    }

    // The corpses a client sees now: the chunks of its newest presence snapshot.
    private static IReadOnlyList<RealtimeCorpsePresence> LatestPresence(RealtimeRecordingClient client)
    {
        var chunks = client.CorpsePresence;
        if (chunks.Count == 0)
        {
            return [];
        }

        var sequence = chunks[^1].SnapshotSequence;
        var latest = chunks.Where(chunk => chunk.SnapshotSequence == sequence).ToArray();
        return latest.Length == latest[0].ChunkCount
            ? latest.SelectMany(chunk => chunk.Corpses).ToArray()
            : [];
    }

    private static RealtimeServerHarness Create(
        WorldActorRuntime document,
        int minimumDamage,
        float killCreditRangeMeters = 100f)
    {
        return RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            EnableWorldActors = true,
            EnableMobCorpses = true,
            WorldActorDocument = document,
            ItemCatalog = TestCatalog(minimumDamage: minimumDamage, maximumDamage: minimumDamage),
            CombatRules = TestRules(respawnSeconds: 30f, killCreditRangeMeters: killCreditRangeMeters),
            CombatRandom = new LowestRoll()
        });
    }

    private static RealtimeTestCharacter AddArcher(RealtimeServerHarness harness, string name)
    {
        var archer = harness.AddCharacter(name) with { Equipment = ArcherEquipment(50) };
        harness.GameService.AddCharacter(archer);
        return archer;
    }

    private static RealtimeCorpsePresence? Presence(RealtimeRecordingClient client, Guid corpseId)
    {
        return client.CorpsePresence
            .SelectMany(chunk => chunk.Corpses)
            .LastOrDefault(value => value.CorpseId == corpseId);
    }

    private static IReadOnlyList<RealtimeCorpseInteractionResult> Results(RealtimeRecordingClient client)
    {
        return client.Decode<RealtimeCorpseInteractionResult>(
            RealtimeMessageType.CorpseInteractionResult,
            RealtimeProtocol.TryDecodeCorpseInteractionResult);
    }
}
