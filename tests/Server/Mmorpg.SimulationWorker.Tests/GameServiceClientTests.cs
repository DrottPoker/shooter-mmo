using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.Server.Common.Contracts;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.WorldData.Actors;

namespace Mmorpg.SimulationWorker.Tests;

public sealed class GameServiceClientTests
{
    [Fact]
    public async Task ConsumeJoinTicketSendsExactWorkerRuntimeAndShardBinding()
    {
        var simulationSessionId = Guid.NewGuid();
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            accountId = Guid.NewGuid(),
            characterId = Guid.NewGuid(),
            characterName = "Hero One",
            shardId = "local-shard-1",
            worldId = "development-world-1",
            workerId = "local-simulation-worker-1",
            workerRuntimeId = "runtime-1",
            simulationSessionId,
            simulationSessionToken = "simulation-session-token",
            sessionExpiresAt = DateTime.UtcNow.AddMinutes(1),
            sessionLeaseEpoch = 1,
            itemStateRevision = 12,
            carriedWeight = 210,
            carryCapacity = 200,
            isReconnect = false,
            appearance = Look(),
            transportKey = TransportKey
        }));
        var client = CreateClient(handler);

        var result = await ConsumeAsync(client);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Equal(simulationSessionId, result.Value!.SimulationSessionId);
        Assert.Equal(32, result.Value.TransportKey.Length);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("/api/simulation-join-tickets/consume", request.Path);

        // The ticket id, the nonce, and the proof of the join request, never a key.
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal(JoinRequest.TicketId, body.RootElement.GetProperty("ticketId").GetGuid());
        Assert.Equal(JoinRequest.ClientNonce, body.RootElement.GetProperty("clientNonce").GetBytesFromBase64());
        Assert.Equal(JoinRequest.Proof, body.RootElement.GetProperty("proof").GetBytesFromBase64());
        Assert.Equal(RealtimeProtocol.Version, body.RootElement.GetProperty("protocolVersion").GetInt32());
        Assert.False(body.RootElement.TryGetProperty("transportKey", out _));
        Assert.Equal(
            "local-simulation-worker-1",
            body.RootElement.GetProperty("workerId").GetString());
        Assert.Equal("runtime-1", body.RootElement.GetProperty("runtimeId").GetString());
        Assert.Equal("local-shard-1", body.RootElement.GetProperty("shardId").GetString());
        Assert.Matches("^[0-9a-f]{32}$", request.CorrelationId);
    }

    // Without the key the worker could not seal the peer's datagrams, so it never accepts the join.
    [Theory]
    [InlineData(null)]
    [InlineData(16)]
    public async Task AConsumeAnswerWithoutA32ByteTransportKeyIsInvalid(int? keyBytes)
    {
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            accountId = Guid.NewGuid(),
            characterId = Guid.NewGuid(),
            characterName = "Hero One",
            shardId = "local-shard-1",
            worldId = "development-world-1",
            workerId = "local-simulation-worker-1",
            workerRuntimeId = "runtime-1",
            simulationSessionId = Guid.NewGuid(),
            simulationSessionToken = "simulation-session-token",
            sessionExpiresAt = DateTime.UtcNow.AddMinutes(1),
            sessionLeaseEpoch = 1,
            itemStateRevision = 1,
            carriedWeight = 0,
            carryCapacity = 200,
            isReconnect = false,
            appearance = Look(),
            transportKey = keyBytes is { } count ? Convert.ToBase64String(new byte[count]) : null
        }));

        var result = await ConsumeAsync(CreateClient(handler));

        Assert.False(result.Succeeded);
        Assert.Equal(502, result.StatusCode);
    }

    // A player's session lives on the worker runtime's session lease, so its join must say which one;
    // a development bot lives on a lease of its own, so an epoch for it is a contradiction.
    [Theory]
    [InlineData(false, 7L, true)]
    [InlineData(false, null, false)]
    [InlineData(false, 0L, false)]
    [InlineData(true, null, true)]
    [InlineData(true, 1L, false)]
    public async Task OnlyADevelopmentBotJoinsWithoutASessionLeaseEpoch(
        bool isSyntheticBot,
        long? sessionLeaseEpoch,
        bool accepted)
    {
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            accountId = Guid.NewGuid(),
            characterId = Guid.NewGuid(),
            characterName = "Hero One",
            shardId = "local-shard-1",
            worldId = "development-world-1",
            workerId = "local-simulation-worker-1",
            workerRuntimeId = "runtime-1",
            simulationSessionId = Guid.NewGuid(),
            simulationSessionToken = "simulation-session-token",
            sessionExpiresAt = DateTime.UtcNow.AddMinutes(1),
            sessionLeaseEpoch,
            itemStateRevision = 1,
            carriedWeight = 0,
            carryCapacity = 200,
            isReconnect = false,
            isSyntheticBot,
            appearance = isSyntheticBot ? null : Look(),
            transportKey = TransportKey
        }));

        var result = await ConsumeAsync(CreateClient(handler));

        Assert.Equal(accepted, result.Succeeded);
        if (accepted)
        {
            Assert.Equal(sessionLeaseEpoch, result.Value!.SessionLeaseEpoch);
        }
        else
        {
            Assert.Equal("invalid_auth_response", result.Error!.Code);
        }
    }

    [Fact]
    public async Task SimulationSessionLifecycleUsesRuntimeBoundRoutes()
    {
        var simulationSessionId = Guid.NewGuid();
        var characterId = Guid.NewGuid();
        var refusedSessionId = Guid.NewGuid();
        var mutedUntil = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
        var handler = new RecordingHttpMessageHandler(request =>
            request.RequestUri!.AbsolutePath.EndsWith("/session-comparison", StringComparison.Ordinal)
                ? CreateJsonResponse(new
                {
                    differences = new object[]
                    {
                        new { simulationSessionId = refusedSessionId, error = new { code = "invalid_simulation_session", message = "Gone." } }
                    }
                })
                : CreateJsonResponse(Lease(simulationSessionId, characterId)));
        var client = CreateClient(handler);

        var comparison = await client.CompareSimulationSessionsAsync(
            "local-simulation-worker-1",
            new SimulationSessionComparisonRequest(
                "runtime-1",
                [
                    new SimulationSessionComparisonEntry(simulationSessionId, "simulation-session-token")
                    {
                        ItemStateRevision = 12,
                        BlockRevision = 3,
                        ChatMutedUntil = mutedUntil,
                        AccountSessionEnded = true
                    },
                    new SimulationSessionComparisonEntry(refusedSessionId, "refused-token")
                ]),
            CancellationToken.None);
        var release = await client.ReleaseSimulationSessionAsync(
            simulationSessionId,
            "runtime-1",
            "simulation-session-token",
            CancellationToken.None);

        Assert.True(comparison.Succeeded, comparison.Error?.Message);
        var difference = Assert.Single(comparison.Value!.Differences);
        Assert.Equal(refusedSessionId, difference.SimulationSessionId);
        Assert.Equal("invalid_simulation_session", difference.Error!.Code);
        Assert.True(release.Succeeded, release.Error?.Message);
        Assert.True(release.Value!.Released);
        Assert.Collection(
            handler.Requests,
            request =>
            {
                Assert.Equal("/api/simulation-workers/local-simulation-worker-1/session-comparison", request.Path);
                using var body = JsonDocument.Parse(request.Body);
                Assert.Equal("runtime-1", body.RootElement.GetProperty("runtimeId").GetString());
                var sessions = body.RootElement.GetProperty("sessions");
                Assert.Equal(
                    [simulationSessionId.ToString(), refusedSessionId.ToString()],
                    sessions.EnumerateArray().Select(session => session.GetProperty("simulationSessionId").GetString()));
                Assert.Equal("simulation-session-token", sessions[0].GetProperty("sessionToken").GetString());
                Assert.Equal(12, sessions[0].GetProperty("itemStateRevision").GetInt64());
                Assert.Equal(3, sessions[0].GetProperty("blockRevision").GetInt64());
                Assert.Equal(mutedUntil, sessions[0].GetProperty("chatMutedUntil").GetDateTime());
                Assert.True(sessions[0].GetProperty("accountSessionEnded").GetBoolean());
            },
            request => Assert.Equal(
                $"/api/simulation-sessions/{simulationSessionId}/release",
                request.Path));
    }

    // Each difference must name one session of the list, once, with either a refusal or what
    // differs. An answer that says anything else is invalid as a whole, so nothing of it is applied.
    [Theory]
    [InlineData("none", true)]
    [InlineData("each_kind", true)]
    [InlineData("missing_list", false)]
    [InlineData("unknown_session", false)]
    [InlineData("named_twice", false)]
    [InlineData("more_than_listed", false)]
    [InlineData("empty_entry", false)]
    [InlineData("nothing_differs", false)]
    [InlineData("refused_with_facts", false)]
    [InlineData("refused_with_item_state", false)]
    [InlineData("empty_code", false)]
    [InlineData("negative_block_revision", false)]
    [InlineData("unknown_account_session_end", false)]
    [InlineData("negative_weight", false)]
    [InlineData("invalid_equipment", false)]
    public async Task AComparisonAnswerIsValidOnlyWhenItFitsTheList(string variant, bool accepted)
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var refusal = new { code = "invalid_simulation_session", message = "Gone." };
        var itemState = ItemState();
        object?[]? differences = variant switch
        {
            "none" => [],
            "each_kind" =>
            [
                new { simulationSessionId = second, facts = Facts("account_session_ended", 4), itemState },
                new { simulationSessionId = first, error = refusal }
            ],
            "missing_list" => null,
            "unknown_session" => [new { simulationSessionId = Guid.NewGuid(), error = refusal }],
            "named_twice" =>
            [
                new { simulationSessionId = first, error = refusal },
                new { simulationSessionId = first, itemState }
            ],
            "more_than_listed" =>
            [
                new { simulationSessionId = first, itemState },
                new { simulationSessionId = second, itemState },
                new { simulationSessionId = Guid.NewGuid(), itemState }
            ],
            "empty_entry" => [null],
            "nothing_differs" => [new { simulationSessionId = first }],
            "refused_with_facts" => [new { simulationSessionId = first, error = refusal, facts = Facts() }],
            "refused_with_item_state" => [new { simulationSessionId = first, error = refusal, itemState }],
            "empty_code" => [new { simulationSessionId = first, error = new { code = " ", message = "Gone." } }],
            "negative_block_revision" => [new { simulationSessionId = first, facts = Facts(blockRevision: -1) }],
            "unknown_account_session_end" => [new { simulationSessionId = first, facts = Facts("logged_out") }],
            "negative_weight" => [new { simulationSessionId = first, itemState = ItemState(carriedWeight: -1) }],
            "invalid_equipment" => [new { simulationSessionId = first, itemState = ItemState(itemDefinitionId: "Bronze Arrow") }],
            _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, null)
        };
        var client = CreateClient(new RecordingHttpMessageHandler(_ => CreateJsonResponse(new { differences })));

        var comparison = await client.CompareSimulationSessionsAsync(
            "local-simulation-worker-1",
            new SimulationSessionComparisonRequest(
                "runtime-1",
                [new SimulationSessionComparisonEntry(first, "first-token"), new SimulationSessionComparisonEntry(second, "second-token")]),
            CancellationToken.None);

        Assert.Equal(accepted, comparison.Succeeded);
        if (!accepted)
        {
            Assert.Equal("invalid_auth_response", comparison.Error!.Code);
        }
    }

    private static object Facts(string? accountSessionEnded = null, long blockRevision = 0)
    {
        return new { accountSessionEnded, blockRevision };
    }

    private static object ItemState(long carriedWeight = 10, string itemDefinitionId = "weapon.bronze_sword")
    {
        return new
        {
            itemStateRevision = 5,
            carriedWeight,
            carryCapacity = 200,
            equipment = new[] { new SimulationEquippedItem("main_hand", Guid.NewGuid(), itemDefinitionId, 1, 0) }
        };
    }

    private static object Lease(Guid simulationSessionId, Guid characterId)
    {
        return new
        {
            simulationSessionId,
            characterId,
            shardId = "local-shard-1",
            workerId = "local-simulation-worker-1",
            workerRuntimeId = "runtime-1",
            expiresAt = DateTime.UtcNow.AddMinutes(1),
            itemStateRevision = 12,
            carriedWeight = 210,
            carryCapacity = 200,
            released = true
        };
    }

    // The saved place and vitals reach the worker within the bounds GameService stores them in;
    // a development bot has none.
    [Theory]
    [InlineData("valid", true)]
    [InlineData("none", true)]
    [InlineData("dead", false)]
    [InlineData("negative_mana", false)]
    [InlineData("far_away", false)]
    [InlineData("spun", false)]
    [InlineData("bad_world", false)]
    [InlineData("bad_collision", false)]
    [InlineData("bot", false)]
    public async Task TheConsumeResponseCarriesOnlyAValidSavedState(string variant, bool accepted)
    {
        var savedState = new
        {
            worldId = variant == "bad_world" ? "bad world" : "development-world-2",
            collisionRevision = variant == "bad_collision" ? "bad revision" : "collision-abc",
            positionX = variant == "far_away" ? 2_000_000f : 0.1f,
            positionY = 1.0000001f,
            positionZ = -3.5f,
            yawDegrees = variant == "spun" ? 400f : 359.5f,
            health = variant == "dead" ? 0 : 41,
            mana = variant == "negative_mana" ? -1 : 0
        };
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            accountId = Guid.NewGuid(),
            characterId = Guid.NewGuid(),
            characterName = "Hero One",
            shardId = "local-shard-1",
            worldId = "development-world-1",
            workerId = "local-simulation-worker-1",
            workerRuntimeId = "runtime-1",
            simulationSessionId = Guid.NewGuid(),
            simulationSessionToken = "simulation-session-token",
            sessionExpiresAt = DateTime.UtcNow.AddMinutes(1),
            sessionLeaseEpoch = variant == "bot" ? (long?)null : 1,
            itemStateRevision = 12,
            carriedWeight = 0,
            carryCapacity = 200,
            isReconnect = false,
            isSyntheticBot = variant == "bot",
            appearance = variant == "bot" ? null : Look(),
            savedState = variant == "none" ? null : savedState,
            transportKey = TransportKey
        }));

        var result = await ConsumeAsync(CreateClient(handler));

        Assert.Equal(accepted, result.Succeeded);
        if (!accepted)
        {
            Assert.Equal("invalid_auth_response", result.Error!.Code);
        }
        else if (variant == "valid")
        {
            var saved = result.Value!.SavedState!;
            Assert.Equal(
                ("development-world-2", "collision-abc", 0.1f, 1.0000001f, -3.5f, 359.5f, 41, 0),
                (saved.WorldId, saved.CollisionRevision, saved.PositionX, saved.PositionY, saved.PositionZ, saved.YawDegrees, saved.Health, saved.Mana));
        }
        else
        {
            Assert.Null(result.Value!.SavedState);
        }
    }

    [Fact]
    public async Task AReleaseCarriesItsFinalStateOnlyWhenItHasOne()
    {
        var simulationSessionId = Guid.NewGuid();
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            simulationSessionId,
            characterId = Guid.NewGuid(),
            shardId = "local-shard-1",
            workerId = "local-simulation-worker-1",
            workerRuntimeId = "runtime-1",
            expiresAt = DateTime.UtcNow,
            itemStateRevision = 12,
            carriedWeight = 0,
            carryCapacity = 200,
            released = true,
            finalStateSaved = true
        }));
        var client = CreateClient(handler);

        var withState = await client.ReleaseSimulationSessionAsync(
            simulationSessionId,
            "runtime-1",
            "simulation-session-token",
            new SimulationCharacterStateRequest(7, 0.1f, 1.0000001f, -3.5f, 359.5f, 41, 0),
            CancellationToken.None);
        var withoutState = await client.ReleaseSimulationSessionAsync(
            simulationSessionId,
            "runtime-1",
            "simulation-session-token",
            CancellationToken.None);

        Assert.True(withState.Succeeded, withState.Error?.Message);
        Assert.True(withState.Value!.FinalStateSaved);
        // GameService cannot have saved a state that the release did not carry.
        Assert.Equal("invalid_auth_response", withoutState.Error!.Code);
        using var sent = JsonDocument.Parse(handler.Requests[0].Body);
        var finalState = sent.RootElement.GetProperty("finalState");
        Assert.Equal(7, finalState.GetProperty("sequence").GetInt64());
        Assert.Equal(1.0000001f, finalState.GetProperty("positionY").GetSingle());
        Assert.Equal(41, finalState.GetProperty("health").GetInt32());
        using var bare = JsonDocument.Parse(handler.Requests[1].Body);
        Assert.False(bare.RootElement.TryGetProperty("finalState", out _));
    }

    [Theory]
    [InlineData(2, 1, true)]
    [InlineData(3, 0, true)]
    [InlineData(1, 1, false)]
    [InlineData(-1, 4, false)]
    public async Task ACheckpointUsesTheWorkerRouteAndAnswersForEveryState(int accepted, int skipped, bool valid)
    {
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new { accepted, skipped }));
        var request = new SimulationCharacterCheckpointRequest(
            "runtime-1",
            [
                new SimulationCharacterCheckpointEntry(Guid.NewGuid(), 1, 1f, 0f, 2f, 90f, 50, 40),
                new SimulationCharacterCheckpointEntry(Guid.NewGuid(), 2, 3f, 0f, 4f, 180f, 60, 30),
                new SimulationCharacterCheckpointEntry(Guid.NewGuid(), 3, 5f, 0f, 6f, 270f, 70, 20)
            ]);

        var result = await CreateClient(handler).CheckpointCharacterStatesAsync(
            "local-simulation-worker-1",
            request,
            CancellationToken.None);

        Assert.Equal(valid, result.Succeeded);
        var sent = Assert.Single(handler.Requests);
        Assert.Equal("/api/simulation-workers/local-simulation-worker-1/checkpoint", sent.Path);
        using var body = JsonDocument.Parse(sent.Body);
        Assert.Equal("runtime-1", body.RootElement.GetProperty("runtimeId").GetString());
        Assert.Equal(3, body.RootElement.GetProperty("states").GetArrayLength());
        Assert.Equal(
            request.States[1].SimulationSessionId,
            body.RootElement.GetProperty("states")[1].GetProperty("simulationSessionId").GetGuid());
    }

    // A quest action that moves no item, such as talking to an NPC, names no character revision.
    [Fact]
    public async Task QuestOperationsUseTheQuestRouteAndMayCommitWithoutAnItemChange()
    {
        var simulationSessionId = Guid.NewGuid();
        var requestBody = QuestOperation(Guid.NewGuid());
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(QuestTransaction(requestBody, requestBody.CharacterId)));
        var client = CreateClient(handler);

        var result = await client.MutateSimulationQuestsAsync(simulationSessionId, requestBody, CancellationToken.None);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Empty(result.Value!.CharacterRevisions);
        var quest = Assert.Single(result.Value.QuestLog!.Quests);
        Assert.Equal(("quest.wolves", "report", 1), (quest.QuestId, quest.StepId, quest.Objectives[0].Progress));
        var request = Assert.Single(handler.Requests);
        Assert.Equal($"/api/simulation-sessions/{simulationSessionId}/quest-operations", request.Path);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("talk_to_quest_npc", body.RootElement.GetProperty("operationKind").GetString());
        Assert.Equal("npc.city_services", body.RootElement.GetProperty("questNpcActorId").GetString());
        Assert.Equal("report", body.RootElement.GetProperty("objectiveId").GetString());
    }

    [Fact]
    public async Task QuestOperationsRejectTheQuestLogOfAnotherCharacter()
    {
        var requestBody = QuestOperation(Guid.NewGuid());
        var client = CreateClient(new RecordingHttpMessageHandler(
            _ => CreateJsonResponse(QuestTransaction(requestBody, Guid.NewGuid()))));

        var result = await client.MutateSimulationQuestsAsync(Guid.NewGuid(), requestBody, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("invalid_auth_response", result.Error!.Code);
    }

    // A Mob kill credit names the Mob's level and experience percent, and its answer keeps the
    // progression section, which the realtime loop sends to the owner.
    [Fact]
    public async Task AMobKillCreditSendsTheMobsLevelAndPercentAndKeepsTheProgression()
    {
        var characterId = Guid.NewGuid();
        var requestBody = QuestOperation(characterId) with
        {
            OperationKind = "credit_mob_kill",
            QuestId = null,
            QuestNpcActorId = null,
            ObjectiveId = null,
            MobActorId = "mob.feral_wolf",
            MobTags = ["wolf"],
            MobLevel = 3,
            MobExperiencePercent = 150
        };
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            operationId = requestBody.OperationId,
            operationKind = requestBody.OperationKind,
            succeeded = true,
            error = (object?)null,
            characterRevisions = Array.Empty<object>(),
            containerRevisions = Array.Empty<object>(),
            itemRevisions = Array.Empty<object>(),
            recoveryDeliveryIds = Array.Empty<Guid>(),
            characterState = CharacterStateTestData.Create(characterId, 7),
            questLog = new { characterId, revision = 0, quests = Array.Empty<object>() },
            progression = new
            {
                characterId,
                level = 2,
                experience = 5,
                experienceToNextLevel = 150,
                highestMobLevelWithoutExperience = -4,
                experienceGained = 45,
                levelsGained = 1
            }
        }));
        var client = CreateClient(handler);

        var result = await client.MutateSimulationQuestsAsync(Guid.NewGuid(), requestBody, CancellationToken.None);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Equal(
            new SimulationProgressionChange(characterId, 2, 5, 150, -4, 45, 1),
            result.Value!.Progression);
        Assert.Empty(result.Value.QuestLog!.Quests);
        using var body = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        Assert.Equal("credit_mob_kill", body.RootElement.GetProperty("operationKind").GetString());
        Assert.Equal(3, body.RootElement.GetProperty("mobLevel").GetInt32());
        Assert.Equal(150, body.RootElement.GetProperty("mobExperiencePercent").GetInt32());
    }

    // The Admin menu's progression and currency tools name their level, experience, or currency
    // and no quest.
    [Fact]
    public async Task AdminGameServiceToolsSendTheirLevelExperienceOrCurrency()
    {
        var characterId = Guid.NewGuid();
        var setLevel = QuestOperation(characterId) with
        {
            OperationKind = "admin_set_character_level",
            QuestId = null,
            QuestNpcActorId = null,
            ObjectiveId = null,
            Level = 7
        };
        var grant = setLevel with { OperationId = Guid.NewGuid(), OperationKind = "admin_grant_experience", Level = null, Experience = 1500 };
        var gold = setLevel with { OperationId = Guid.NewGuid(), OperationKind = "admin_grant_currency", Level = null, Currency = 250_000 };
        var current = setLevel;
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(ProgressionTransaction(current, characterId, level: 7)));
        var client = CreateClient(handler);

        var levelResult = await client.MutateSimulationQuestsAsync(Guid.NewGuid(), setLevel, CancellationToken.None);
        current = grant;
        var grantResult = await client.MutateSimulationQuestsAsync(Guid.NewGuid(), grant, CancellationToken.None);
        current = gold;
        var goldResult = await client.MutateSimulationQuestsAsync(Guid.NewGuid(), gold, CancellationToken.None);

        Assert.True(levelResult.Succeeded, levelResult.Error?.Message);
        Assert.True(grantResult.Succeeded, grantResult.Error?.Message);
        Assert.True(goldResult.Succeeded, goldResult.Error?.Message);
        Assert.Equal(new SimulationProgressionChange(characterId, 7, 5, 900, 2, 10, 0), levelResult.Value!.Progression);

        using var levelBody = JsonDocument.Parse(handler.Requests[0].Body);
        Assert.Equal(7, levelBody.RootElement.GetProperty("level").GetInt32());
        Assert.Equal(JsonValueKind.Null, levelBody.RootElement.GetProperty("experience").ValueKind);
        Assert.Equal(JsonValueKind.Null, levelBody.RootElement.GetProperty("currency").ValueKind);
        Assert.Equal(JsonValueKind.Null, levelBody.RootElement.GetProperty("questId").ValueKind);
        using var grantBody = JsonDocument.Parse(handler.Requests[1].Body);
        Assert.Equal(1500, grantBody.RootElement.GetProperty("experience").GetInt64());
        Assert.Equal(JsonValueKind.Null, grantBody.RootElement.GetProperty("level").ValueKind);
        using var goldBody = JsonDocument.Parse(handler.Requests[2].Body);
        Assert.Equal("admin_grant_currency", goldBody.RootElement.GetProperty("operationKind").GetString());
        Assert.Equal(250_000, goldBody.RootElement.GetProperty("currency").GetInt64());
        Assert.Equal(JsonValueKind.Null, goldBody.RootElement.GetProperty("experience").ValueKind);
    }

    // The worker sends the progression to the owner as the realtime protocol carries it, so one of
    // another character or outside its bounds is refused like any malformed answer.
    [Theory]
    [InlineData("another character")]
    [InlineData("level 0")]
    [InlineData("level above u16")]
    [InlineData("negative experience")]
    [InlineData("negative experience gained")]
    public async Task AQuestAnswerWithAnInvalidProgressionIsRefused(string variant)
    {
        var characterId = Guid.NewGuid();
        var requestBody = QuestOperation(characterId) with { OperationKind = "admin_grant_experience", QuestId = null, Experience = 10 };
        var client = CreateClient(new RecordingHttpMessageHandler(_ => CreateJsonResponse(ProgressionTransaction(
            requestBody,
            variant == "another character" ? Guid.NewGuid() : characterId,
            level: variant switch
            {
                "level 0" => 0,
                "level above u16" => ushort.MaxValue + 1,
                _ => 2
            },
            experience: variant == "negative experience" ? -1 : 5,
            experienceGained: variant == "negative experience gained" ? -1 : 10))));

        var result = await client.MutateSimulationQuestsAsync(Guid.NewGuid(), requestBody, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("invalid_auth_response", result.Error!.Code);
    }

    // A join ticket's progression must fit the realtime protocol too.
    [Fact]
    public async Task AJoinTicketWithAnInvalidProgressionIsRefused()
    {
        var valid = await ConsumeAsync(CreateClient(new RecordingHttpMessageHandler(_ => CreateJsonResponse(
            ConsumedTicket(new { level = 4, experience = 30, experienceToNextLevel = 900, highestMobLevelWithoutExperience = -1 })))));
        var invalid = await ConsumeAsync(CreateClient(new RecordingHttpMessageHandler(_ => CreateJsonResponse(
            ConsumedTicket(new { level = 0, experience = 0, experienceToNextLevel = 100, highestMobLevelWithoutExperience = 0 })))));

        Assert.True(valid.Succeeded, valid.Error?.Message);
        Assert.Equal(new SimulationProgression(4, 30, 900, -1), valid.Value!.Progression);
        Assert.False(invalid.Succeeded);
        Assert.Equal("invalid_auth_response", invalid.Error!.Code);
    }

    private static object ConsumedTicket(object progression)
    {
        return new
        {
            accountId = Guid.NewGuid(),
            characterId = Guid.NewGuid(),
            characterName = "Hero One",
            shardId = "local-shard-1",
            worldId = "development-world-1",
            workerId = "local-simulation-worker-1",
            workerRuntimeId = "runtime-1",
            simulationSessionId = Guid.NewGuid(),
            simulationSessionToken = "simulation-session-token",
            sessionExpiresAt = DateTime.UtcNow.AddMinutes(1),
            sessionLeaseEpoch = 1,
            itemStateRevision = 12,
            carriedWeight = 210,
            carryCapacity = 200,
            isReconnect = false,
            appearance = Look(),
            progression,
            transportKey = TransportKey
        };
    }

    // A committed quest operation that moved no item and left the character's progression as
    // given, under the progression's character id.
    private static object ProgressionTransaction(
        SimulationQuestOperationRequest request,
        Guid progressionCharacterId,
        int level = 2,
        long experience = 5,
        long experienceGained = 10)
    {
        return new
        {
            operationId = request.OperationId,
            operationKind = request.OperationKind,
            succeeded = true,
            error = (object?)null,
            characterRevisions = Array.Empty<object>(),
            containerRevisions = Array.Empty<object>(),
            itemRevisions = Array.Empty<object>(),
            recoveryDeliveryIds = Array.Empty<Guid>(),
            characterState = CharacterStateTestData.Create(request.CharacterId, 7),
            progression = new
            {
                characterId = progressionCharacterId,
                level,
                experience,
                experienceToNextLevel = 900,
                highestMobLevelWithoutExperience = 2,
                experienceGained,
                levelsGained = 0
            }
        };
    }

    [Fact]
    public async Task TheQuestLogReadUsesTheSessionRouteAndRejectsAQuestListedTwice()
    {
        var simulationSessionId = Guid.NewGuid();
        var characterId = Guid.NewGuid();
        var requestBody = new SimulationQuestLogRequest(
            Guid.NewGuid(),
            characterId,
            "local-simulation-worker-1",
            "runtime-1",
            "local-shard-1",
            "simulation-session-token",
            new string('c', 64));
        var wolves = new
        {
            questId = "quest.wolves",
            stepId = "hunt",
            acceptedAt = DateTime.UtcNow,
            objectives = new[] { new { objectiveId = "wolves", progress = 1 } }
        };
        var valid = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            characterId,
            questCatalogRevision = new string('c', 64),
            questLogRevision = 3,
            activeQuests = new[] { wolves },
            completedQuests = new[] { new { questId = "quest.ore_run", completionCount = 2, lastCompletedAt = DateTime.UtcNow } }
        }));
        var duplicated = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            characterId,
            questCatalogRevision = new string('c', 64),
            questLogRevision = 3,
            activeQuests = new[] { wolves, wolves },
            completedQuests = Array.Empty<object>()
        }));

        var read = await CreateClient(valid).ReadSimulationQuestLogAsync(simulationSessionId, requestBody, CancellationToken.None);
        var rejected = await CreateClient(duplicated).ReadSimulationQuestLogAsync(simulationSessionId, requestBody, CancellationToken.None);

        Assert.True(read.Succeeded, read.Error?.Message);
        Assert.Equal(3, read.Value!.QuestLogRevision);
        Assert.Equal(2, Assert.Single(read.Value.CompletedQuests).CompletionCount);
        var request = Assert.Single(valid.Requests);
        Assert.Equal($"/api/simulation-sessions/{simulationSessionId}/quest-log", request.Path);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal(characterId, body.RootElement.GetProperty("characterId").GetGuid());
        Assert.Equal("simulation-session-token", body.RootElement.GetProperty("sessionToken").GetString());
        Assert.Equal(new string('c', 64), body.RootElement.GetProperty("questCatalogRevision").GetString());
        Assert.False(rejected.Succeeded);
        Assert.Equal("invalid_auth_response", rejected.Error!.Code);
    }

    // The needed drops keep the requested order and never grow, so an answer that adds a drop,
    // grows one, or names another quest is refused.
    [Theory]
    [InlineData("needed", true)]
    [InlineData("none", true)]
    [InlineData("grown", false)]
    [InlineData("added", false)]
    [InlineData("reordered", false)]
    [InlineData("other quest", false)]
    public async Task TheQuestDropReadAcceptsOnlyTheNeededPartOfTheRequestedDrops(string variant, bool accepted)
    {
        var simulationSessionId = Guid.NewGuid();
        var requestBody = new SimulationQuestDropRequest(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "local-simulation-worker-1",
            "runtime-1",
            "local-shard-1",
            "simulation-session-token",
            new string('c', 64),
            "mob.feral_wolf",
            [new("quest.trophies", "quest_item.letter", 2), new("quest.trophies", "quest_item.seal", 1)]);
        object[] drops = variant switch
        {
            "needed" => [new { questId = "quest.trophies", definitionId = "quest_item.seal", quantity = 1 }],
            "none" => [],
            "grown" => [new { questId = "quest.trophies", definitionId = "quest_item.letter", quantity = 3 }],
            "added" =>
            [
                new { questId = "quest.trophies", definitionId = "quest_item.letter", quantity = 1 },
                new { questId = "quest.trophies", definitionId = "quest_item.letter", quantity = 1 }
            ],
            "reordered" =>
            [
                new { questId = "quest.trophies", definitionId = "quest_item.seal", quantity = 1 },
                new { questId = "quest.trophies", definitionId = "quest_item.letter", quantity = 1 }
            ],
            _ => [new { questId = "quest.wolves", definitionId = "quest_item.letter", quantity = 1 }]
        };
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new { drops }));

        var read = await CreateClient(handler).ResolveQuestDropsAsync(simulationSessionId, requestBody, CancellationToken.None);

        Assert.Equal(accepted, read.Succeeded);
        Assert.Equal(accepted ? null : "invalid_auth_response", read.Error?.Code);
        var request = Assert.Single(handler.Requests);
        Assert.Equal($"/api/simulation-sessions/{simulationSessionId}/quest-drops", request.Path);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("mob.feral_wolf", body.RootElement.GetProperty("sourceActorDefinitionId").GetString());
        Assert.Equal(2, body.RootElement.GetProperty("drops").GetArrayLength());
    }

    private static SimulationQuestOperationRequest QuestOperation(Guid characterId)
    {
        return new SimulationQuestOperationRequest(
            Guid.NewGuid(),
            Guid.NewGuid(),
            characterId,
            "local-simulation-worker-1",
            "runtime-1",
            "local-shard-1",
            "simulation-session-token",
            new string('c', 64),
            "talk_to_quest_npc",
            "quest.wolves",
            "npc.city_services",
            "report");
    }

    private static object QuestTransaction(SimulationQuestOperationRequest request, Guid questLogCharacterId)
    {
        return new
        {
            operationId = request.OperationId,
            operationKind = request.OperationKind,
            succeeded = true,
            error = (object?)null,
            characterRevisions = Array.Empty<object>(),
            containerRevisions = Array.Empty<object>(),
            itemRevisions = Array.Empty<object>(),
            recoveryDeliveryIds = Array.Empty<Guid>(),
            characterState = CharacterStateTestData.Create(request.CharacterId, 7),
            questLog = new
            {
                characterId = questLogCharacterId,
                revision = 4,
                quests = new[]
                {
                    new
                    {
                        questId = "quest.wolves",
                        stepId = "report",
                        objectives = new[] { new { objectiveId = "wolves", progress = 1 } },
                        completionCount = 0
                    }
                }
            }
        };
    }

    [Fact]
    public async Task SimulationItemMutationSendsExactLiveAuthorityAndValidatesCommittedCarry()
    {
        var simulationSessionId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var characterId = Guid.NewGuid();
        var operationId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var containerId = Guid.NewGuid();
        var requestBody = new SimulationItemOperationRequest(
            operationId,
            accountId,
            characterId,
            "local-simulation-worker-1",
            "runtime-1",
            "local-shard-1",
            "simulation-session-token",
            new SimulationItemAccessRequest(true, false, false),
            "relocate",
            12,
            itemId,
            3,
            DestinationContainerId: containerId,
            DestinationSlotIndex: 2);
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            operationId,
            operationKind = "relocate",
            succeeded = true,
            error = (object?)null,
            characterRevisions = new[]
            {
                new
                {
                    characterId,
                    revision = 13,
                    carriedWeight = 25,
                    carryCapacity = 200
                }
            },
            containerRevisions = new[] { new { containerId, revision = 4 } },
            itemRevisions = new[] { new { itemInstanceId = itemId, revision = 4 } },
            recoveryDeliveryIds = Array.Empty<Guid>(),
            characterState = CharacterStateTestData.Create(characterId, 13, 25)
        }));
        var client = CreateClient(handler);

        var result = await client.MutateSimulationItemsAsync(
            simulationSessionId,
            requestBody,
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Equal(13, result.Value!.CharacterRevisions[0].Revision);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(
            $"/api/simulation-sessions/{simulationSessionId}/item-operations",
            request.Path);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal(accountId, body.RootElement.GetProperty("accountId").GetGuid());
        Assert.Equal(characterId, body.RootElement.GetProperty("characterId").GetGuid());
        Assert.Equal("runtime-1", body.RootElement.GetProperty("workerRuntimeId").GetString());
        Assert.True(body.RootElement.GetProperty("access").GetProperty("bank").GetBoolean());
    }

    // GameService passes every section of the item transaction result through as a top-level key
    // and leaves out a section the result does not hold, so the worker ignores a section it does
    // not read and reads a missing questLog as no quest log change.
    [Fact]
    public async Task AnItemResponseWithAnotherSectionAndNoQuestLogIsAccepted()
    {
        var characterId = Guid.NewGuid();
        var operationId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var containerId = Guid.NewGuid();
        var requestBody = new SimulationItemOperationRequest(
            operationId,
            Guid.NewGuid(),
            characterId,
            "local-simulation-worker-1",
            "runtime-1",
            "local-shard-1",
            "simulation-session-token",
            new SimulationItemAccessRequest(false, false, false),
            "relocate",
            12,
            itemId,
            3,
            DestinationContainerId: containerId,
            DestinationSlotIndex: 2);
        var client = CreateClient(new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            operationId,
            operationKind = "relocate",
            succeeded = true,
            error = (object?)null,
            characterRevisions = new[] { new { characterId, revision = 13, carriedWeight = 25, carryCapacity = 200 } },
            containerRevisions = new[] { new { containerId, revision = 4 } },
            itemRevisions = new[] { new { itemInstanceId = itemId, revision = 4 } },
            recoveryDeliveryIds = Array.Empty<Guid>(),
            characterState = CharacterStateTestData.Create(characterId, 13, 25),
            itemChanges = Array.Empty<object>(),
            questDrops = new[] { new { questId = "quest.wolves", definitionId = "item.trophy", quantity = 1 } }
        })));

        var result = await client.MutateSimulationItemsAsync(Guid.NewGuid(), requestBody, CancellationToken.None);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Null(result.Value!.QuestLog);
    }

    [Fact]
    public async Task PlayerDeathSendsRuntimeBoundEventAndValidatesDurablePartition()
    {
        var simulationSessionId = Guid.NewGuid();
        var operationId = Guid.NewGuid();
        var deathEventId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var characterId = Guid.NewGuid();
        var createdAt = DateTime.UtcNow;
        var requestBody = new SimulationPlayerDeathRequest(
            operationId,
            deathEventId,
            accountId,
            characterId,
            "local-simulation-worker-1",
            "runtime-1",
            "local-shard-1",
            "simulation-session-token",
            12,
            1d,
            2d,
            3d,
            0d,
            0d,
            0d,
            1d,
            "corpse.remains",
            new SimulationDeathAmmunitionRequest(Guid.NewGuid(), 3, 2),
            new SimulationDeathKillerRequest("mob", "mob.wolf"));
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            operationId,
            deathEventId,
            corpse = new
            {
                corpseId = Guid.NewGuid(),
                sourceCharacterId = characterId,
                sourceCharacterName = "Fallen Hero",
                shardId = "local-shard-1",
                positionX = 1d,
                positionY = 2d,
                positionZ = 3d,
                rotationX = 0d,
                rotationY = 0d,
                rotationZ = 0d,
                rotationW = 1d,
                presentationKey = "corpse.remains",
                revision = 1,
                createdAt,
                expiresAt = createdAt.AddMinutes(5),
                isEmpty = true,
                sections = CreateCorpseSections()
            },
            characterRevision = new
            {
                characterId,
                revision = 13,
                carriedWeight = 0,
                carryCapacity = 200
            },
            recoveryDeliveryIds = Array.Empty<Guid>(),
            characterState = CharacterStateTestData.Create(characterId, 13)
        }));
        var client = CreateClient(handler);

        var result = await client.ProcessPlayerDeathAsync(
            simulationSessionId,
            requestBody,
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Equal(deathEventId, result.Value!.DeathEventId);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(
            $"/api/simulation-sessions/{simulationSessionId}/player-deaths",
            request.Path);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal(deathEventId, body.RootElement.GetProperty("deathEventId").GetGuid());
        Assert.Equal("runtime-1", body.RootElement.GetProperty("workerRuntimeId").GetString());
        Assert.Equal(
            "simulation-session-token",
            body.RootElement.GetProperty("sessionToken").GetString());
        var ammunition = body.RootElement.GetProperty("ammunitionConsumption");
        Assert.Equal(
            requestBody.AmmunitionConsumption!.ItemInstanceId,
            ammunition.GetProperty("itemInstanceId").GetGuid());
        Assert.Equal(3, ammunition.GetProperty("expectedItemRevision").GetInt64());
        Assert.Equal(2, ammunition.GetProperty("quantity").GetInt32());
        var killer = body.RootElement.GetProperty("killer");
        Assert.Equal("mob", killer.GetProperty("kind").GetString());
        Assert.Equal("mob.wolf", killer.GetProperty("id").GetString());

        var wrongPose = await client.ProcessPlayerDeathAsync(
            simulationSessionId,
            requestBody with { PresentationKey = WorldActorCorpseRules.ForwardPlayerCorpsePresentationKey },
            CancellationToken.None);
        Assert.False(wrongPose.Succeeded);
    }

    [Fact]
    public async Task AmmunitionConsumptionSendsTheBatchAndValidatesTheCommittedState()
    {
        var simulationSessionId = Guid.NewGuid();
        var request = CreateAmmunitionRequest();
        var equipped = new SimulationEquippedItem(
            "ammunition",
            request.ItemInstanceId,
            "ammunition.bronze_arrow",
            45,
            4);
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(
            CreateAmmunitionResponse(
                request,
                CharacterStateTestData.Create(request.CharacterId, 13, equipment: [equipped]))));

        var result = await CreateClient(handler).ConsumeAmmunitionAsync(
            simulationSessionId,
            request,
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Equal(equipped, Assert.Single(result.Value!.CharacterState!.Equipment));
        var sent = Assert.Single(handler.Requests);
        Assert.Equal(
            $"/api/simulation-sessions/{simulationSessionId}/ammunition-consumptions",
            sent.Path);
        using var body = JsonDocument.Parse(sent.Body);
        Assert.Equal(request.OperationId, body.RootElement.GetProperty("operationId").GetGuid());
        Assert.Equal(12, body.RootElement.GetProperty("expectedCharacterRevision").GetInt64());
        Assert.Equal(
            request.ItemInstanceId,
            body.RootElement.GetProperty("itemInstanceId").GetGuid());
        Assert.Equal(3, body.RootElement.GetProperty("expectedItemRevision").GetInt64());
        Assert.Equal(5, body.RootElement.GetProperty("quantity").GetInt32());
    }

    [Theory]
    [InlineData("missing_state")]
    [InlineData("older_state")]
    [InlineData("other_character")]
    [InlineData("duplicate_slot")]
    [InlineData("invalid_definition")]
    [InlineData("unchanged_item")]
    [InlineData("other_operation_kind")]
    public async Task AmmunitionConsumptionRejectsAnInconsistentCommittedState(string variant)
    {
        var request = CreateAmmunitionRequest();
        var equipped = new SimulationEquippedItem(
            "ammunition",
            request.ItemInstanceId,
            "ammunition.bronze_arrow",
            45,
            4);
        var state = CharacterStateTestData.Create(request.CharacterId, 13, equipment: [equipped]);
        var valid = CreateAmmunitionResponse(request, state);
        var response = variant switch
        {
            "missing_state" => valid with { CharacterState = null },
            "older_state" => valid with { CharacterState = state with { ItemStateRevision = 12 } },
            "other_character" => valid with
            {
                CharacterState = state with { CharacterId = Guid.NewGuid() }
            },
            "duplicate_slot" => valid with
            {
                CharacterState = state with
                {
                    Equipment = [equipped, equipped with { ItemInstanceId = Guid.NewGuid() }]
                }
            },
            "invalid_definition" => valid with
            {
                CharacterState = state with
                {
                    Equipment = [equipped with { DefinitionId = "Bronze Arrow" }]
                }
            },
            "unchanged_item" => valid with
            {
                ItemRevisions = [new SimulationItemInstanceRevision(request.ItemInstanceId, 3)]
            },
            "other_operation_kind" => valid with { OperationKind = "consume_quantity" },
            _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, null)
        };
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(response));

        var result = await CreateClient(handler).ConsumeAmmunitionAsync(
            Guid.NewGuid(),
            request,
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(502, result.StatusCode);
        Assert.Equal("invalid_auth_response", result.Error!.Code);
    }

    [Fact]
    public async Task SimulationWorkerHeartbeatSendsCompleteTopologyIdentity()
    {
        var requestBody = CreateHeartbeatRequest();
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            workerId = "local-simulation-worker-1",
            runtimeId = requestBody.RuntimeId,
            fleetId = requestBody.FleetId,
            nodeId = requestBody.NodeId,
            shardId = requestBody.ShardId,
            worldId = "development-world-1",
            ruleSet = "mvp-open-risk",
            host = requestBody.Host,
            udpPort = requestBody.UdpPort,
            maxConnections = requestBody.MaxConnections,
            activeConnections = requestBody.ActiveConnections,
            protocolVersion = requestBody.ProtocolVersion,
            simulationRevision = requestBody.SimulationRevision,
            collisionRevision = requestBody.CollisionRevision,
            itemCatalogRevision = requestBody.ItemCatalogRevision,
            questCatalogRevision = requestBody.QuestCatalogRevision,
            abilityCatalogRevision = requestBody.AbilityCatalogRevision,
            lastHeartbeatAt = DateTime.UtcNow,
            onlineUntil = DateTime.UtcNow.AddSeconds(30),
            sessionLeaseSeconds = 150,
            sessionLeaseEpoch = 1
        }));
        var client = CreateClient(handler);

        var result = await client.HeartbeatSimulationWorkerAsync(
            "local-simulation-worker-1",
            requestBody,
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error?.Message);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(
            "/api/simulation-workers/local-simulation-worker-1/heartbeat",
            request.Path);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("local-fleet", body.RootElement.GetProperty("fleetId").GetString());
        Assert.Equal("local-node-1", body.RootElement.GetProperty("nodeId").GetString());
        Assert.Equal("local-shard-1", body.RootElement.GetProperty("shardId").GetString());
        Assert.Equal("runtime-1", body.RootElement.GetProperty("runtimeId").GetString());
        Assert.Equal(
            RealtimeProtocol.Version,
            body.RootElement.GetProperty("protocolVersion").GetInt32());
        Assert.Equal(
            "item-catalog-revision-1",
            body.RootElement.GetProperty("itemCatalogRevision").GetString());
        Assert.Equal(
            "quest-catalog-revision-1",
            body.RootElement.GetProperty("questCatalogRevision").GetString());
        Assert.Equal(
            ServiceContract.Version,
            body.RootElement.GetProperty("serviceContractVersion").GetInt32());
        Assert.Equal(150, result.Value!.SessionLeaseSeconds);
    }

    // The answer must say how long GameService leases a session, or the worker cannot check its own
    // timing against it, so an answer without the lease is invalid.
    [Fact]
    public async Task AHeartbeatAnswerWithoutASessionLeaseIsInvalid()
    {
        var requestBody = CreateHeartbeatRequest();
        var client = CreateClient(new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            workerId = "local-simulation-worker-1",
            runtimeId = requestBody.RuntimeId,
            fleetId = requestBody.FleetId,
            nodeId = requestBody.NodeId,
            shardId = requestBody.ShardId,
            worldId = "development-world-1",
            ruleSet = "mvp-open-risk",
            host = requestBody.Host,
            udpPort = requestBody.UdpPort,
            maxConnections = requestBody.MaxConnections,
            activeConnections = requestBody.ActiveConnections,
            protocolVersion = requestBody.ProtocolVersion,
            simulationRevision = requestBody.SimulationRevision,
            collisionRevision = requestBody.CollisionRevision,
            itemCatalogRevision = requestBody.ItemCatalogRevision,
            questCatalogRevision = requestBody.QuestCatalogRevision,
            abilityCatalogRevision = requestBody.AbilityCatalogRevision,
            lastHeartbeatAt = DateTime.UtcNow,
            onlineUntil = DateTime.UtcNow.AddSeconds(30),
            sessionLeaseEpoch = 1
        })));

        var result = await client.HeartbeatSimulationWorkerAsync(
            "local-simulation-worker-1",
            requestBody,
            CancellationToken.None);

        Assert.Equal("invalid_auth_response", result.Error!.Code);
    }

    // The epoch decides which sessions are over, and each change must name one generation of a session
    // and a revision to confirm, or the worker would apply it to the wrong player or be told it for
    // ever. An answer that breaks one of these is invalid as a whole.
    [Theory]
    [InlineData("valid", true)]
    [InlineData("without_changes", true)]
    [InlineData("without_epoch", false)]
    [InlineData("epoch_zero", false)]
    [InlineData("null_changes", false)]
    [InlineData("null_change", false)]
    [InlineData("no_session", false)]
    [InlineData("no_revision", false)]
    [InlineData("no_generation", false)]
    [InlineData("no_facts", false)]
    [InlineData("negative_block_revision", false)]
    [InlineData("unknown_account_session_end", false)]
    [InlineData("order", true)]
    [InlineData("order_without_session", false)]
    [InlineData("order_twice", false)]
    public async Task AHeartbeatAnswerNamesAnEpochAndOnlyCompleteSessionChanges(string variant, bool accepted)
    {
        var sessionId = Guid.NewGuid();
        object Change(Guid? id = null, long revision = 8, long sessionGeneration = 2, object? facts = null)
        {
            return new { simulationSessionId = id ?? sessionId, revision, sessionGeneration, facts = facts ?? Facts("account_session_replaced", 4) };
        }

        var order = new { orderId = Guid.NewGuid(), simulationSessionId = sessionId };
        object[] characterOrders = variant switch
        {
            "order" => [order],
            "order_without_session" => [new { order.orderId }],
            "order_twice" => [order, order],
            _ => []
        };
        object?[]? sessionChanges = variant switch
        {
            "without_changes" => [],
            "null_changes" => null,
            "null_change" => [null],
            "no_session" => [Change(id: Guid.Empty)],
            "no_revision" => [Change(revision: 0)],
            "no_generation" => [Change(sessionGeneration: 0)],
            "no_facts" => [new { simulationSessionId = sessionId, revision = 8, sessionGeneration = 2 }],
            "negative_block_revision" => [Change(facts: Facts(blockRevision: -1))],
            "unknown_account_session_end" => [Change(facts: Facts("logged_out"))],
            _ => [Change()]
        };
        var requestBody = CreateHeartbeatRequest() with
        {
            ConfirmedSessionChanges = [new SimulationSessionChangeConfirmation(sessionId, 7)]
        };
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            workerId = "local-simulation-worker-1",
            runtimeId = requestBody.RuntimeId,
            fleetId = requestBody.FleetId,
            nodeId = requestBody.NodeId,
            shardId = requestBody.ShardId,
            worldId = "development-world-1",
            ruleSet = "mvp-open-risk",
            host = requestBody.Host,
            udpPort = requestBody.UdpPort,
            maxConnections = requestBody.MaxConnections,
            activeConnections = requestBody.ActiveConnections,
            protocolVersion = requestBody.ProtocolVersion,
            simulationRevision = requestBody.SimulationRevision,
            collisionRevision = requestBody.CollisionRevision,
            itemCatalogRevision = requestBody.ItemCatalogRevision,
            questCatalogRevision = requestBody.QuestCatalogRevision,
            abilityCatalogRevision = requestBody.AbilityCatalogRevision,
            lastHeartbeatAt = DateTime.UtcNow,
            onlineUntil = DateTime.UtcNow.AddSeconds(30),
            sessionLeaseSeconds = 150,
            sessionLeaseEpoch = variant switch { "without_epoch" => (long?)null, "epoch_zero" => 0, _ => 3 },
            sessionChanges,
            characterOrders
        }));

        var result = await CreateClient(handler).HeartbeatSimulationWorkerAsync(
            "local-simulation-worker-1",
            requestBody,
            CancellationToken.None);

        using var body = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        var confirmed = Assert.Single(body.RootElement.GetProperty("confirmedSessionChanges").EnumerateArray());
        Assert.Equal((sessionId, 7), (confirmed.GetProperty("simulationSessionId").GetGuid(), confirmed.GetProperty("revision").GetInt64()));
        Assert.Equal(accepted, result.Succeeded);
        if (!accepted)
        {
            Assert.Equal("invalid_auth_response", result.Error!.Code);
            return;
        }

        Assert.Equal(3, result.Value!.SessionLeaseEpoch);
        Assert.Equal(
            variant == "order" ? [new SimulationCharacterOrder(order.orderId, sessionId)] : [],
            result.Value.CharacterOrders);
        if (variant == "valid")
        {
            var change = Assert.Single(result.Value.SessionChanges);
            Assert.Equal((sessionId, 8, 2), (change.SimulationSessionId, change.Revision, change.SessionGeneration));
            Assert.Equal(("account_session_replaced", 4), (change.Facts.AccountSessionEnded, change.Facts.BlockRevision));
        }
    }

    [Fact]
    public async Task SimulationWorkerHeartbeatRejectsAnotherQuestCatalogRevision()
    {
        var requestBody = CreateHeartbeatRequest();
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            workerId = "local-simulation-worker-1",
            runtimeId = requestBody.RuntimeId,
            fleetId = requestBody.FleetId,
            nodeId = requestBody.NodeId,
            shardId = requestBody.ShardId,
            worldId = "development-world-1",
            ruleSet = "mvp-open-risk",
            host = requestBody.Host,
            udpPort = requestBody.UdpPort,
            maxConnections = requestBody.MaxConnections,
            activeConnections = requestBody.ActiveConnections,
            protocolVersion = requestBody.ProtocolVersion,
            simulationRevision = requestBody.SimulationRevision,
            collisionRevision = requestBody.CollisionRevision,
            itemCatalogRevision = requestBody.ItemCatalogRevision,
            questCatalogRevision = "quest-catalog-revision-2",
            abilityCatalogRevision = requestBody.AbilityCatalogRevision,
            lastHeartbeatAt = DateTime.UtcNow,
            onlineUntil = DateTime.UtcNow.AddSeconds(30),
            sessionLeaseSeconds = 150,
            sessionLeaseEpoch = 1
        }));
        var client = CreateClient(handler);

        var result = await client.HeartbeatSimulationWorkerAsync(
            "local-simulation-worker-1",
            requestBody,
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("invalid_auth_response", result.Error!.Code);
    }

    [Fact]
    public async Task SimulationWorkerHeartbeatRejectsAnotherAbilityCatalogRevision()
    {
        var requestBody = CreateHeartbeatRequest();
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            workerId = "local-simulation-worker-1",
            runtimeId = requestBody.RuntimeId,
            fleetId = requestBody.FleetId,
            nodeId = requestBody.NodeId,
            shardId = requestBody.ShardId,
            worldId = "development-world-1",
            ruleSet = "mvp-open-risk",
            host = requestBody.Host,
            udpPort = requestBody.UdpPort,
            maxConnections = requestBody.MaxConnections,
            activeConnections = requestBody.ActiveConnections,
            protocolVersion = requestBody.ProtocolVersion,
            simulationRevision = requestBody.SimulationRevision,
            collisionRevision = requestBody.CollisionRevision,
            itemCatalogRevision = requestBody.ItemCatalogRevision,
            questCatalogRevision = requestBody.QuestCatalogRevision,
            abilityCatalogRevision = "ability-catalog-revision-2",
            lastHeartbeatAt = DateTime.UtcNow,
            onlineUntil = DateTime.UtcNow.AddSeconds(30),
            sessionLeaseSeconds = 150,
            sessionLeaseEpoch = 1
        }));
        var client = CreateClient(handler);

        var result = await client.HeartbeatSimulationWorkerAsync(
            "local-simulation-worker-1",
            requestBody,
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("invalid_auth_response", result.Error!.Code);
    }

    [Fact]
    public async Task SimulationWorkerOfflineUsesRuntimeGuardedRoute()
    {
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            workerId = "local-simulation-worker-1",
            runtimeId = "runtime-1",
            offlineAt = DateTime.UtcNow
        }));
        var client = CreateClient(handler);

        var result = await client.MarkSimulationWorkerOfflineAsync(
            "local-simulation-worker-1",
            "runtime-1",
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error?.Message);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(
            "/api/simulation-workers/local-simulation-worker-1/offline",
            request.Path);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("runtime-1", body.RootElement.GetProperty("runtimeId").GetString());
    }

    [Fact]
    public async Task DurableCorpseRestoreUsesExactRuntimeShardAndValidatesSnapshot()
    {
        var databaseTime = DateTime.UtcNow;
        var corpseId = Guid.NewGuid();
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            databaseTime,
            corpses = new[]
            {
                new
                {
                    corpseId,
                    sourceCharacterId = Guid.NewGuid(),
                    sourceCharacterName = "Fallen Hero",
                    shardId = "local-shard-1",
                    positionX = 1d,
                    positionY = 2d,
                    positionZ = 3d,
                    rotationX = 0d,
                    rotationY = 0d,
                    rotationZ = 0d,
                    rotationW = 1d,
                    presentationKey = "corpse.remains",
                    revision = 1,
                    createdAt = databaseTime.AddMinutes(-1),
                    expiresAt = databaseTime.AddMinutes(4),
                    isEmpty = true,
                    sections = CreateCorpseSections()
                }
            }
        }));
        var client = CreateClient(handler);

        var result = await client.RestoreDurableCorpsesAsync(
            "local-simulation-worker-1",
            "runtime-1",
            "local-shard-1",
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Equal(corpseId, Assert.Single(result.Value!.Corpses).CorpseId);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(
            "/api/simulation-workers/local-simulation-worker-1/corpses",
            request.Path);
        Assert.Contains("workerRuntimeId=runtime-1", request.Query, StringComparison.Ordinal);
        Assert.Contains("shardId=local-shard-1", request.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DurableCorpseRestoreRejectsExpiredOrCrossShardPayload()
    {
        var databaseTime = DateTime.UtcNow;
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            databaseTime,
            corpses = new[]
            {
                new
                {
                    corpseId = Guid.NewGuid(),
                    sourceCharacterId = Guid.NewGuid(),
                    sourceCharacterName = "Fallen Hero",
                    shardId = "another-shard",
                    positionX = 0d,
                    positionY = 0d,
                    positionZ = 0d,
                    rotationX = 0d,
                    rotationY = 0d,
                    rotationZ = 0d,
                    rotationW = 1d,
                    presentationKey = "corpse.remains",
                    revision = 0,
                    createdAt = databaseTime.AddMinutes(-5),
                    expiresAt = databaseTime,
                    isEmpty = true,
                    sections = CreateCorpseSections()
                }
            }
        }));

        var result = await CreateClient(handler).RestoreDurableCorpsesAsync(
            "local-simulation-worker-1",
            "runtime-1",
            "local-shard-1",
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(HttpStatusCode.BadGateway, (HttpStatusCode)result.StatusCode);
        Assert.Equal("invalid_auth_response", result.Error!.Code);
    }

    [Fact]
    public async Task CorpseOpenSendsExactSessionAuthorityAndValidatesFullView()
    {
        var simulationSessionId = Guid.NewGuid();
        var corpseId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var characterId = Guid.NewGuid();
        var requestBody = new SimulationCorpseOpenRequest(
            accountId,
            characterId,
            "local-simulation-worker-1",
            "runtime-1",
            "local-shard-1",
            "simulation-session-token");
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(
            CreateCorpseViewPayload(corpseId, characterId, "local-shard-1", 7)));

        var result = await CreateClient(handler).OpenCorpseAsync(
            simulationSessionId,
            corpseId,
            requestBody,
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Equal(7, result.Value!.Revision);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(
            $"/api/simulation-sessions/{simulationSessionId}/corpses/{corpseId}/open",
            request.Path);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal(accountId, body.RootElement.GetProperty("accountId").GetGuid());
        Assert.Equal(characterId, body.RootElement.GetProperty("characterId").GetGuid());
        Assert.Equal("runtime-1", body.RootElement.GetProperty("workerRuntimeId").GetString());
        Assert.Equal(
            "simulation-session-token",
            body.RootElement.GetProperty("sessionToken").GetString());
    }

    [Fact]
    public async Task CorpseMutationValidatesCommittedCarryAndAuthoritativeSnapshot()
    {
        var simulationSessionId = Guid.NewGuid();
        var corpseId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var characterId = Guid.NewGuid();
        var operationId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var destinationContainerId = Guid.NewGuid();
        var requestBody = new SimulationCorpseMutationRequest(
            operationId,
            accountId,
            characterId,
            "local-simulation-worker-1",
            "runtime-1",
            "local-shard-1",
            "simulation-session-token",
            "loot_item",
            7,
            itemId,
            2,
            DestinationContainerId: destinationContainerId,
            ExpectedDestinationContainerRevision: 3,
            DestinationSlotIndex: 1);
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            transaction = new
            {
                operationId,
                operationKind = "loot_corpse_item",
                succeeded = true,
                error = (object?)null,
                characterRevisions = new[]
                {
                    new
                    {
                        characterId,
                        revision = 13,
                        carriedWeight = 30,
                        carryCapacity = 200
                    }
                },
                containerRevisions = new[]
                {
                    new { containerId = destinationContainerId, revision = 4 }
                },
                itemRevisions = new[] { new { itemInstanceId = itemId, revision = 3 } },
                recoveryDeliveryIds = Array.Empty<Guid>()
            },
            characterState = CharacterStateTestData.Create(characterId, 13, 30),
            corpse = CreateCorpseViewPayload(
                corpseId,
                characterId,
                "local-shard-1",
                8)
        }));

        var result = await CreateClient(handler).MutateCorpseAsync(
            simulationSessionId,
            corpseId,
            requestBody,
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Equal(13, result.Value!.Transaction.CharacterRevisions[0].Revision);
        Assert.Equal(8, result.Value.Corpse!.Revision);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(
            $"/api/simulation-sessions/{simulationSessionId}/corpses/{corpseId}/item-operations",
            request.Path);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("loot_item", body.RootElement.GetProperty("operationKind").GetString());
        Assert.Equal(7, body.RootElement.GetProperty("expectedCorpseRevision").GetInt64());
    }

    [Theory]
    [InlineData("deposit_item", "deposit_corpse_item")]
    [InlineData("deposit_partial_stack", "deposit_corpse_partial_stack")]
    public async Task CorpseDepositMutationAcceptsCommittedAuthorityResponse(
        string requestOperationKind,
        string transactionOperationKind)
    {
        var simulationSessionId = Guid.NewGuid();
        var corpseId = Guid.NewGuid();
        var characterId = Guid.NewGuid();
        var operationId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var destinationContainerId = Guid.NewGuid();
        var requestBody = new SimulationCorpseMutationRequest(
            operationId,
            Guid.NewGuid(),
            characterId,
            "local-simulation-worker-1",
            "runtime-1",
            "local-shard-1",
            "simulation-session-token",
            requestOperationKind,
            7,
            itemId,
            2,
            Quantity: requestOperationKind == "deposit_partial_stack" ? 1 : null,
            DestinationContainerId: destinationContainerId,
            ExpectedDestinationContainerRevision: 3,
            DestinationSlotIndex: 1);
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            transaction = new
            {
                operationId,
                operationKind = transactionOperationKind,
                succeeded = true,
                error = (object?)null,
                characterRevisions = new[]
                {
                    new
                    {
                        characterId,
                        revision = 13,
                        carriedWeight = 20,
                        carryCapacity = 200
                    }
                },
                containerRevisions = new[]
                {
                    new { containerId = destinationContainerId, revision = 4 }
                },
                itemRevisions = new[] { new { itemInstanceId = itemId, revision = 3 } },
                recoveryDeliveryIds = Array.Empty<Guid>()
            },
            characterState = CharacterStateTestData.Create(characterId, 13, 20),
            corpse = CreateCorpseViewPayload(
                corpseId,
                characterId,
                "local-shard-1",
                8)
        }));

        var result = await CreateClient(handler).MutateCorpseAsync(
            simulationSessionId,
            corpseId,
            requestBody,
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Equal(transactionOperationKind, result.Value!.Transaction.OperationKind);
        Assert.Equal(8, result.Value.Corpse!.Revision);
    }

    [Theory]
    [InlineData("move_item", "move_corpse_item")]
    [InlineData("move_partial_stack", "move_corpse_partial_stack")]
    public async Task CorpseInternalMoveAcceptsAuthorityResponseWithoutCharacterRevision(
        string requestOperationKind,
        string transactionOperationKind)
    {
        var simulationSessionId = Guid.NewGuid();
        var corpseId = Guid.NewGuid();
        var characterId = Guid.NewGuid();
        var operationId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var destinationContainerId = Guid.NewGuid();
        var requestBody = new SimulationCorpseMutationRequest(
            operationId,
            Guid.NewGuid(),
            characterId,
            "local-simulation-worker-1",
            "runtime-1",
            "local-shard-1",
            "simulation-session-token",
            requestOperationKind,
            7,
            itemId,
            2,
            Quantity: requestOperationKind == "move_partial_stack" ? 1 : null,
            DestinationContainerId: destinationContainerId,
            ExpectedDestinationContainerRevision: 3,
            DestinationSlotIndex: 1);
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            transaction = new
            {
                operationId,
                operationKind = transactionOperationKind,
                succeeded = true,
                error = (object?)null,
                characterRevisions = Array.Empty<object>(),
                containerRevisions = new[]
                {
                    new { containerId = destinationContainerId, revision = 4 }
                },
                itemRevisions = new[] { new { itemInstanceId = itemId, revision = 3 } },
                recoveryDeliveryIds = Array.Empty<Guid>()
            },
            characterState = CharacterStateTestData.Create(characterId, 7),
            corpse = CreateCorpseViewPayload(
                corpseId,
                characterId,
                "local-shard-1",
                8)
        }));

        var result = await CreateClient(handler).MutateCorpseAsync(
            simulationSessionId,
            corpseId,
            requestBody,
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Equal(transactionOperationKind, result.Value!.Transaction.OperationKind);
        Assert.Empty(result.Value.Transaction.CharacterRevisions);
        Assert.Equal(8, result.Value.Corpse!.Revision);
    }

    [Fact]
    public async Task CorpseClientRejectsCrossShardViewAndInvalidCarryMutation()
    {
        var corpseId = Guid.NewGuid();
        var characterId = Guid.NewGuid();
        var openRequest = new SimulationCorpseOpenRequest(
            Guid.NewGuid(),
            characterId,
            "local-simulation-worker-1",
            "runtime-1",
            "local-shard-1",
            "token");
        var crossShardHandler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(
            CreateCorpseViewPayload(corpseId, characterId, "another-shard", 1)));

        var open = await CreateClient(crossShardHandler).OpenCorpseAsync(
            Guid.NewGuid(),
            corpseId,
            openRequest,
            CancellationToken.None);

        Assert.False(open.Succeeded);
        Assert.Equal("invalid_auth_response", open.Error!.Code);

        var operationId = Guid.NewGuid();
        var mutationRequest = new SimulationCorpseMutationRequest(
            operationId,
            openRequest.AccountId,
            characterId,
            openRequest.WorkerId,
            openRequest.WorkerRuntimeId,
            openRequest.ShardId,
            openRequest.SessionToken,
            "loot_item",
            1,
            Guid.NewGuid(),
            1,
            DestinationContainerId: Guid.NewGuid(),
            ExpectedDestinationContainerRevision: 1,
            DestinationSlotIndex: 0);
        var invalidCarryHandler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            transaction = new
            {
                operationId,
                operationKind = "loot_corpse_item",
                succeeded = true,
                error = (object?)null,
                characterRevisions = new[]
                {
                    new
                    {
                        characterId,
                        revision = 2,
                        carriedWeight = -1,
                        carryCapacity = 200
                    }
                },
                containerRevisions = Array.Empty<object>(),
                itemRevisions = Array.Empty<object>(),
                recoveryDeliveryIds = Array.Empty<Guid>()
            },
            characterState = CharacterStateTestData.Create(characterId, 2),
            corpse = CreateCorpseViewPayload(corpseId, characterId, "local-shard-1", 2)
        }));

        var mutation = await CreateClient(invalidCarryHandler).MutateCorpseAsync(
            Guid.NewGuid(),
            corpseId,
            mutationRequest,
            CancellationToken.None);

        Assert.False(mutation.Succeeded);
        Assert.Equal("invalid_auth_response", mutation.Error!.Code);
    }

    [Fact]
    public async Task NetworkFailureReturnsServiceUnavailable()
    {
        var handler = new RecordingHttpMessageHandler(
            _ => throw new HttpRequestException("offline"));
        var result = await ConsumeAsync(CreateClient(handler));

        Assert.False(result.Succeeded);
        Assert.Equal(503, result.StatusCode);
        Assert.Equal("auth_service_unavailable", result.Error!.Code);
    }

    [Fact]
    public async Task TimeoutReturnsGatewayTimeout()
    {
        var handler = new RecordingHttpMessageHandler(
            _ => throw new TaskCanceledException("timeout"));
        var result = await ConsumeAsync(CreateClient(handler));

        Assert.False(result.Succeeded);
        Assert.Equal(504, result.StatusCode);
        Assert.Equal("auth_service_timeout", result.Error!.Code);
    }

    [Fact]
    public async Task InvalidSuccessPayloadReturnsBadGateway()
    {
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            accountId = Guid.Empty,
            characterId = Guid.Empty
        }));
        var result = await ConsumeAsync(CreateClient(handler));

        Assert.False(result.Succeeded);
        Assert.Equal(502, result.StatusCode);
        Assert.Equal("invalid_auth_response", result.Error!.Code);
    }

    [Fact]
    public async Task CarryStateAboveTheHardCapIsAcceptedForAnInvoluntaryOverflow()
    {
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            accountId = Guid.NewGuid(),
            characterId = Guid.NewGuid(),
            characterName = "Hero One",
            shardId = "local-shard-1",
            worldId = "development-world-1",
            workerId = "local-simulation-worker-1",
            workerRuntimeId = "runtime-1",
            simulationSessionId = Guid.NewGuid(),
            simulationSessionToken = "simulation-session-token",
            sessionExpiresAt = DateTime.UtcNow.AddMinutes(1),
            sessionLeaseEpoch = 1,
            itemStateRevision = 1,
            carriedWeight = 348,
            carryCapacity = 200,
            isReconnect = false,
            appearance = Look(),
            transportKey = TransportKey
        }));

        var result = await ConsumeAsync(CreateClient(handler));

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Equal(348, result.Value!.CarriedWeight);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task APersonWithoutALookOrABotWithOneReturnsBadGateway(bool isSyntheticBot, bool withLook)
    {
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            accountId = Guid.NewGuid(),
            characterId = Guid.NewGuid(),
            characterName = "Hero One",
            shardId = "local-shard-1",
            worldId = "development-world-1",
            workerId = "local-simulation-worker-1",
            workerRuntimeId = "runtime-1",
            simulationSessionId = Guid.NewGuid(),
            simulationSessionToken = "simulation-session-token",
            sessionExpiresAt = DateTime.UtcNow.AddMinutes(1),
            sessionLeaseEpoch = isSyntheticBot ? (long?)null : 1,
            itemStateRevision = 1,
            carriedWeight = 0,
            carryCapacity = 200,
            isReconnect = false,
            isSyntheticBot,
            appearance = withLook ? Look() : null,
            transportKey = TransportKey
        }));

        var result = await ConsumeAsync(CreateClient(handler));

        Assert.False(result.Succeeded);
        Assert.Equal(502, result.StatusCode);
        Assert.Equal("invalid_auth_response", result.Error!.Code);
    }

    [Fact]
    public async Task AnAppearanceChangeUsesTheSessionRouteAndChecksTheStoredLook()
    {
        var simulationSessionId = Guid.NewGuid();
        var lookWithoutBody = false;
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(lookWithoutBody
            ? new { bodyModel = "", choices = Array.Empty<object>(), headwearLowered = true }
            : Look(headwearLowered: true)));
        var client = CreateClient(handler);
        var request = new SimulationAppearanceChangeRequest("runtime-1", "session-token", "headwear", true, null, null);

        var result = await client.ChangeAppearanceAsync(simulationSessionId, request, CancellationToken.None);
        lookWithoutBody = true;
        var invalid = await client.ChangeAppearanceAsync(simulationSessionId, request, CancellationToken.None);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.True(result.Value!.HeadwearLowered);
        Assert.Equal("Stubble", Assert.Single(result.Value.Choices).Option);
        Assert.False(invalid.Succeeded);
        Assert.Equal(502, invalid.StatusCode);
        Assert.Equal($"/api/simulation-sessions/{simulationSessionId}/appearance", handler.Requests[0].Path);
        using var body = JsonDocument.Parse(handler.Requests[0].Body);
        Assert.Equal("headwear", body.RootElement.GetProperty("change").GetString());
        Assert.True(body.RootElement.GetProperty("headwearLowered").GetBoolean());
    }

    [Fact]
    public async Task NegativeCarriedWeightReturnsBadGateway()
    {
        var handler = new RecordingHttpMessageHandler(_ => CreateJsonResponse(new
        {
            accountId = Guid.NewGuid(),
            characterId = Guid.NewGuid(),
            characterName = "Hero One",
            shardId = "local-shard-1",
            worldId = "development-world-1",
            workerId = "local-simulation-worker-1",
            workerRuntimeId = "runtime-1",
            simulationSessionId = Guid.NewGuid(),
            simulationSessionToken = "simulation-session-token",
            sessionExpiresAt = DateTime.UtcNow.AddMinutes(1),
            sessionLeaseEpoch = 1,
            itemStateRevision = 1,
            carriedWeight = -1,
            carryCapacity = 200,
            isReconnect = false,
            transportKey = TransportKey
        }));

        var result = await ConsumeAsync(CreateClient(handler));

        Assert.False(result.Succeeded);
        Assert.Equal(502, result.StatusCode);
        Assert.Equal("invalid_auth_response", result.Error!.Code);
    }

    [Fact]
    public async Task ProblemDetailsErrorIsMappedWithoutLosingItsCode()
    {
        var handler = new RecordingHttpMessageHandler(_ => new HttpResponseMessage(
            HttpStatusCode.Conflict)
        {
            Content = JsonContent.Create(new
            {
                type = "about:blank",
                title = "Conflict",
                status = 409,
                detail = "The ticket belongs to another worker runtime.",
                code = "wrong_simulation_worker"
            })
        });
        var result = await ConsumeAsync(CreateClient(handler));

        Assert.False(result.Succeeded);
        Assert.Equal(409, result.StatusCode);
        Assert.Equal("wrong_simulation_worker", result.Error!.Code);
        Assert.Equal(
            "The ticket belongs to another worker runtime.",
            result.Error.Message);
    }

    [Theory]
    [InlineData("item_slot_occupied", "item_slot_occupied")]
    [InlineData("", "auth_service_rejected")]
    [InlineData("Not-A-Code", "auth_service_rejected")]
    [InlineData("a_code_that_is_much_longer_than_the_sixty_four_character_protocol_limit", "auth_service_rejected")]
    public void ForwardedErrorCodesAlwaysFitTheRealtimeProtocol(string code, string expected)
    {
        Assert.Equal(expected, GameServiceClient.NormalizeForwardedErrorCode(code));
    }

    [Fact]
    public void ForwardedErrorMessagesAlwaysFitTheRealtimeProtocol()
    {
        Assert.Equal(
            "GameService rejected the request.",
            GameServiceClient.NormalizeForwardedErrorMessage(""));
        Assert.Equal(
            "GameService rejected the request.",
            GameServiceClient.NormalizeForwardedErrorMessage(null));
        Assert.Equal("Slot ? is taken.", GameServiceClient.NormalizeForwardedErrorMessage("Slot å is taken."));
        Assert.Equal(256, GameServiceClient.NormalizeForwardedErrorMessage(new string('x', 2_000)).Length);
        RealtimeProtocol.EncodeServerDisconnect(
            GameServiceClient.NormalizeForwardedErrorCode("Bad Code"),
            GameServiceClient.NormalizeForwardedErrorMessage(new string('å', 2_000)));
    }

    // A person's look as GameService sends it with a consumed ticket.
    private static object Look(bool headwearLowered = false)
    {
        return new
        {
            bodyModel = "Human_Male",
            choices = new[] { new { kind = "face", slot = "", option = "Stubble" } },
            headwearLowered
        };
    }

    private static readonly string TransportKey = Convert.ToBase64String(new byte[RealtimeTransportKeys.TransportKeySize]);

    private static readonly RealtimeJoinRequest JoinRequest = new(
        Guid.NewGuid(),
        Enumerable.Range(0, RealtimeProtocol.JoinNonceSize).Select(value => (byte)value).ToArray(),
        Enumerable.Range(100, RealtimeProtocol.JoinProofSize).Select(value => (byte)value).ToArray());

    private static Task<GameServiceResult<ConsumedSimulationJoinTicketResponse>> ConsumeAsync(
        GameServiceClient client)
    {
        return client.ConsumeJoinTicketAsync(
            JoinRequest,
            "local-simulation-worker-1",
            "runtime-1",
            "local-shard-1",
            CancellationToken.None);
    }

    private static SimulationWorkerHeartbeatRequest CreateHeartbeatRequest()
    {
        return new SimulationWorkerHeartbeatRequest(
            "local-fleet",
            "local-node-1",
            "local-shard-1",
            "development-world-1",
            "runtime-1",
            DateTime.UtcNow.AddMinutes(-1),
            "worker.example.test",
            28015,
            100,
            4,
            RealtimeProtocol.Version,
            GameSimulationCompatibility.Revision,
            "collision-revision-1",
            "item-catalog-revision-1",
            "quest-catalog-revision-1",
            "ability-catalog-revision-1",
            ServiceContract.Version);
    }

    private static object[] CreateCorpseSections()
    {
        return
        [
            new
            {
                sectionKind = "general_inventory",
                containerId = Guid.NewGuid(),
                containerRevision = 1,
                itemCount = 0
            },
            new
            {
                sectionKind = "equipment",
                containerId = Guid.NewGuid(),
                containerRevision = 1,
                itemCount = 0
            },
            new
            {
                sectionKind = "bag",
                containerId = Guid.NewGuid(),
                containerRevision = 1,
                itemCount = 0
            }
        ];
    }

    private static object CreateCorpseViewPayload(
        Guid corpseId,
        Guid sourceCharacterId,
        string shardId,
        long revision)
    {
        var createdAt = DateTime.UtcNow.AddMinutes(-1);
        return new
        {
            corpseId,
            sourceCharacterId,
            sourceCharacterName = "Fallen Hero",
            shardId,
            positionX = 1d,
            positionY = 2d,
            positionZ = 3d,
            presentationKey = "corpse.remains",
            revision,
            createdAt,
            expiresAt = createdAt.AddMinutes(5),
            sections = new object[]
            {
                CreateCorpseViewSection("general_inventory", "corpse_general_inventory"),
                CreateCorpseViewSection("equipment", "corpse_equipment"),
                CreateCorpseViewSection("bag", "corpse_bag_contents")
            },
            presentationSnapshots = Array.Empty<object>()
        };
    }

    private static object CreateCorpseViewSection(string sectionKind, string containerType)
    {
        return new
        {
            sectionKind,
            containerId = Guid.NewGuid(),
            containerType,
            containerRevision = 1,
            slotCapacity = 1,
            slots = new[]
            {
                new
                {
                    slotIndex = 0,
                    slotKind = "general",
                    acceptedTags = Array.Empty<string>(),
                    equipmentSlotId = string.Equals(
                        sectionKind,
                        "equipment",
                        StringComparison.Ordinal)
                        ? "head"
                        : string.Empty,
                    item = (object?)null
                }
            }
        };
    }

    private static SimulationAmmunitionConsumptionRequest CreateAmmunitionRequest()
    {
        return new SimulationAmmunitionConsumptionRequest(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "local-simulation-worker-1",
            "runtime-1",
            "local-shard-1",
            "simulation-session-token",
            12,
            Guid.NewGuid(),
            3,
            5);
    }

    private static SimulationItemTransactionResponse CreateAmmunitionResponse(
        SimulationAmmunitionConsumptionRequest request,
        SimulationCharacterState state)
    {
        return new SimulationItemTransactionResponse(
            request.OperationId,
            "consume_equipped_ammunition",
            true,
            null,
            [new SimulationItemCharacterRevision(request.CharacterId, 13, 0, 200)],
            [],
            [new SimulationItemInstanceRevision(request.ItemInstanceId, 4)],
            [],
            state);
    }

    private static GameServiceClient CreateClient(HttpMessageHandler handler)
    {
        return new GameServiceClient(new HttpClient(handler)
        {
            BaseAddress = new Uri("http://game-service.test")
        });
    }

    private static HttpResponseMessage CreateJsonResponse<T>(T value)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(value)
        };
    }

    private sealed class RecordingHttpMessageHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        public List<RecordedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);

            Requests.Add(new RecordedRequest(
                request.RequestUri!.AbsolutePath,
                body,
                request.RequestUri.Query,
                request.Headers.TryGetValues("X-Correlation-ID", out var correlationValues)
                    ? correlationValues.Single()
                    : string.Empty));
            return responseFactory(request);
        }
    }

    private sealed record RecordedRequest(
        string Path,
        string Body,
        string Query,
        string CorrelationId);
}
