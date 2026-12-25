using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Opening;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Placement.Development;
using Mmorpg.GameService.Platform.Security;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.GameService.Placement.Tests;

// About once a minute a worker sends the complete list of its sessions, and GameService answers
// with what differs. It repairs what a lost message left behind: a session that ended on one side
// only, a fact that never arrived, and a session that no worker holds.
public sealed class SimulationSessionComparisonIntegrationTests
{
    private const string WorkerId = JoinedPlayers.WorkerId;
    private const string RuntimeId = JoinedPlayers.RuntimeId;
    private const string ShardId = JoinedPlayers.ShardId;

    private static readonly TimeSpan MustFinishWithin = TimeSpan.FromSeconds(20);

    // The list runs beside the players' operations, so while everything agrees it only reads, with
    // the same statements for any number of sessions.
    [PostgresIntegrationFact]
    public async Task AListThatAgreesAnswersNothingAndTakesNoLock()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var sessions = new List<ConsumedSimulationJoinTicketResponse>();
        for (var index = 0; index < 5; index++)
        {
            sessions.Add(await JoinedPlayers.JoinAsync(context, $"agreed{index}"));
        }

        var recorder = new SqlTraceRecorder();
        using var loggerFactory = SqlTraceRecorder.CreateLoggerFactory(recorder);
        await using var tracedDataSource = new NpgsqlDataSourceBuilder(context.ConnectionString)
            .UseLoggerFactory(loggerFactory)
            .Build();
        var service = ActivatorUtilities.CreateInstance<SimulationSessionComparisonService>(
            context.Services,
            tracedDataSource,
            ActivatorUtilities.CreateInstance<DirectoryDoor>(
                context.Services,
                ActivatorUtilities.CreateInstance<AccountDirectory>(context.Services, tracedDataSource)));
        await using (await tracedDataSource.OpenConnectionAsync())
        {
            // The first connection loads the database types; the trace holds only the comparison.
        }

        // A session that something else holds never makes the comparison wait.
        await using var held = await HeldRowLock.SessionAsync(context, sessions[2].SimulationSessionId);
        recorder.Start();
        var comparison = await service.CompareAsync(
            WorkerId,
            new SimulationSessionComparisonRequest(RuntimeId, sessions.Select(Entry).ToArray()),
            CancellationToken.None).WaitAsync(MustFinishWithin);
        var trace = recorder.Stop();

        Assert.True(comparison.Succeeded, comparison.Error?.Message);
        Assert.Empty(comparison.Value!.Differences);
        string[] expected =
        [
            "as requested(id, session_token_hash, block_revision)",
            "update account_sessions account_session set expires_at",
            "from character_item_states state where state.character_id = any(",
            "as listed(id) on listed.id = simulation_session.id"
        ];
        Assert.True(
            trace.Count == expected.Length
                && trace.Zip(expected).All(pair => pair.First.Contains(pair.Second, StringComparison.Ordinal)),
            string.Join(Environment.NewLine, trace));
    }

    // While the directory is gone, the group compares with what it heard before. Whoever is in the
    // World plays on, and only the directory can say that an account does not exist.
    [PostgresIntegrationFact]
    public async Task WhoeverIsInTheWorldPlaysOnWithoutTheDirectory()
    {
        await using var game = await SplitGameService.CreateAsync();
        var players = new List<ConsumedSimulationJoinTicketResponse>();
        foreach (var name in new[] { "stays", "leaves", "uncopied" })
        {
            var account = await game.RegisterAsync(name);
            players.Add(await game.EnterAsync(account, game.First, await game.CreateCharacterAsync(account, game.First, name)));
        }

        await game.LogInAsync("leaves");
        await game.First.Context.Services.GetRequiredService<DirectoryNoteInbox>().CollectAsync(CancellationToken.None);
        await game.First.Context.ExecuteAsync(
            $"delete from simulation_accounts where account_id = '{players[2].AccountId}';");
        game.First.ToDirectory.Fault = LineFault.LosesTheRequest;

        var alone = Assert.Single(await CompareAsync());
        Assert.Equal(players[1].SimulationSessionId, alone.SimulationSessionId);
        Assert.Null(alone.Error);
        Assert.Equal(SimulationAccountSessionEndCodes.Replaced, alone.Facts!.AccountSessionEnded);

        game.First.ToDirectory.Fault = LineFault.None;
        Assert.Equal(players[1].SimulationSessionId, Assert.Single(await CompareAsync()).SimulationSessionId);
        Assert.Equal(1, await game.First.Context.ExecuteScalarIntAsync(
            $"select count(*) from simulation_accounts where account_id = '{players[2].AccountId}';"));

        Task<SimulationSessionDifference[]> CompareAsync() => game.First.Context.CompareSessionsAsync(
            players.Select(PostgresIntegrationTestContext.CreateComparisonEntry), game.First.WorkerId, game.First.RuntimeId);
    }

    // A worker whose heartbeat fails loses the lease of all its players, so one account that only the
    // directory knows may not stop it.
    [PostgresIntegrationFact]
    public async Task AHeartbeatNamesTheChangesThatItKnowsWithoutTheDirectory()
    {
        await using var game = await SplitGameService.CreateAsync();
        var players = new List<ConsumedSimulationJoinTicketResponse>();
        foreach (var name in new[] { "copied", "uncopied" })
        {
            var account = await game.RegisterAsync(name);
            players.Add(await game.EnterAsync(account, game.First, await game.CreateCharacterAsync(account, game.First, name)));
            await game.LogInAsync(name);
        }

        await game.First.Context.Services.GetRequiredService<DirectoryNoteInbox>().CollectAsync(CancellationToken.None);
        await game.First.Context.ExecuteAsync(
            $"delete from simulation_accounts where account_id = '{players[1].AccountId}';");
        game.First.ToDirectory.Fault = LineFault.LosesTheRequest;
        Assert.Equal([players[0].SimulationSessionId], await ReadChangesAsync());

        game.First.ToDirectory.Fault = LineFault.None;
        Assert.Equal(players.Select(player => player.SimulationSessionId).Order(), (await ReadChangesAsync()).Order());

        async Task<Guid[]> ReadChangesAsync()
        {
            var heartbeat = await game.First.Context.SimulationWorkerRegistryService.HeartbeatAsync(
                game.First.WorkerId,
                PostgresIntegrationTestContext.CreateHeartbeatRequest(
                    game.First.RuntimeId, udpPort: 27016, workerShardId: game.First.ShardId),
                CancellationToken.None);
            Assert.True(heartbeat.Succeeded, heartbeat.Error?.Message);
            return [.. heartbeat.Value!.SessionChanges.Select(change => change.SimulationSessionId)];
        }
    }

    // Only the sessions that the worker may not go on with are named, each on its own.
    [PostgresIntegrationFact]
    public async Task EverySessionThatIsNotTheRuntimesLiveOneIsRefusedOnItsOwn()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var valid = await JoinedPlayers.JoinAsync(context, "valid");
        var released = await JoinedPlayers.JoinAsync(context, "released");
        var stolen = await JoinedPlayers.JoinAsync(context, "stolen");
        await JoinedPlayers.ReleaseAsync(context, released);
        var unknown = Guid.NewGuid();

        var differences = await context.CompareSessionsAsync(
        [
            Entry(stolen) with { SessionToken = "a-token-that-proves-nothing" },
            Entry(released),
            new SimulationSessionComparisonEntry(unknown, "unknown-token"),
            Entry(valid)
        ]);

        Assert.Equal(
            [stolen.SimulationSessionId, released.SimulationSessionId, unknown],
            differences.Select(difference => difference.SimulationSessionId));
        Assert.All(differences, difference =>
        {
            Assert.Equal("invalid_simulation_session", difference.Error!.Code);
            Assert.Null(difference.Facts);
            Assert.Null(difference.ItemState);
        });

        // Another runtime of the same worker holds none of them.
        Assert.Equal(
            "invalid_simulation_session",
            (await context.CompareSessionAsync(valid, "another-runtime"))!.Error!.Code);
        Assert.Equal("live", await JoinedPlayers.StateAsync(context, valid.SimulationSessionId));
    }

    // Each fact is compared with what the worker says it holds, and only what differs is answered.
    // Applying the answer makes the next list agree.
    [PostgresIntegrationFact]
    public async Task AFactThatNeverReachedTheWorkerIsNamedUntilTheListHoldsIt()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "uninformed");
        var session = await JoinedPlayers.JoinAsync(context, player);
        var untouched = await JoinedPlayers.JoinAsync(context, "untouched");
        var blocked = Guid.NewGuid();
        await context.ExecuteAsync(
            $"""
            update accounts
            set chat_muted_until = now() + interval '1 hour', chat_mute_reason = 'spam'
            where id = '{player.Registration.AccountId}';
            insert into social_block_filters (account_id, revision, blocked)
            values ('{player.Registration.AccountId}', 3, array['{blocked}'::uuid]);
            """);
        await LogOutAsync(context, player);

        var difference = Assert.Single(await context.CompareSessionsAsync([Entry(session), Entry(untouched)]));

        Assert.Equal(session.SimulationSessionId, difference.SimulationSessionId);
        Assert.Null(difference.Error);
        Assert.Null(difference.ItemState);
        Assert.Equal(SimulationAccountSessionEndCodes.Ended, difference.Facts!.AccountSessionEnded);
        Assert.NotNull(difference.Facts.ChatMutedUntil);
        Assert.Equal("spam", difference.Facts.ChatMuteReason);
        Assert.Equal(3, difference.Facts.BlockRevision);
        Assert.Equal([blocked], difference.Facts.BlockedAccounts!);

        var informed = Entry(session) with
        {
            AccountSessionEnded = true,
            ChatMutedUntil = difference.Facts.ChatMutedUntil,
            BlockRevision = 3
        };
        Assert.Empty(await context.CompareSessionsAsync([informed, Entry(untouched)]));

        // A lifted mute differs as a new one does, and the known block list is not sent again.
        await context.ExecuteAsync("update accounts set chat_muted_until = null, chat_mute_reason = null;");
        var lifted = Assert.Single(await context.CompareSessionsAsync([informed, Entry(untouched)]));
        Assert.Null(lifted.Facts!.ChatMutedUntil);
        Assert.Null(lifted.Facts.BlockedAccounts);
        Assert.Equal(3, lifted.Facts.BlockRevision);
    }

    // The worker's clock and JSON must not make an equal time differ.
    [PostgresIntegrationFact]
    public async Task AMuteThatTheWorkerKnowsAgreesAfterItTravelledAsJson()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "muted");
        await context.ExecuteAsync(
            $"update accounts set chat_muted_until = now() + interval '1 hour', chat_mute_reason = 'spam' where id = '{player.Registration.AccountId}';");
        var session = await JoinedPlayers.JoinAsync(context, player);
        Assert.NotNull(session.ChatMutedUntil);
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        var travelled = JsonSerializer.Deserialize<SimulationSessionComparisonEntry>(
            JsonSerializer.Serialize(Entry(session), web),
            web)!;

        Assert.Empty(await context.CompareSessionsAsync([travelled]));
    }

    [PostgresIntegrationFact]
    public async Task AnItemStateThatTheWorkerMissedIsNamedWithItsCarryStateAndEquipment()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var session = await JoinedPlayers.JoinAsync(context, "carrier");
        await context.ExecuteAsync(
            $"update character_item_states set revision = revision + 1, carried_weight = 7 where character_id = '{session.CharacterId}';");

        var difference = await context.CompareSessionAsync(session);

        Assert.Null(difference!.Error);
        Assert.Null(difference.Facts);
        Assert.Equal(
            (session.ItemStateRevision + 1, 7L, session.CarryCapacity),
            (difference.ItemState!.ItemStateRevision, difference.ItemState.CarriedWeight, difference.ItemState.CarryCapacity));
        Assert.Equal(session.Equipment, difference.ItemState.Equipment);

        // The worker is ahead when an item operation committed after GameService read its state.
        Assert.Empty(await context.CompareSessionsAsync(
            [Entry(session) with { ItemStateRevision = session.ItemStateRevision + 2 }]));
    }

    // The account session ended without the message that marks its simulation session.
    [PostgresIntegrationFact]
    public async Task AnAccountSessionThatEndedUnnoticedIsMarkedAndNamed()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "unnoticed");
        var session = await JoinedPlayers.JoinAsync(context, player);
        await context.ExecuteAsync(
            $"update account_sessions set revoked_at = now() where id = '{player.Registration.SessionId}';");

        var difference = await context.CompareSessionAsync(session);

        Assert.Equal(SimulationAccountSessionEndCodes.Ended, difference!.Facts!.AccountSessionEnded);
        Assert.Equal(
            1,
            await context.ExecuteScalarIntAsync(
                $"select count(*) from character_simulation_sessions where id = '{session.SimulationSessionId}' and released_at is null and account_session_ended_at is not null;"));
    }

    // The worker lost the session, for example with the answer to its join. The first list that
    // misses it may have crossed that answer, so only a later one releases it.
    [PostgresIntegrationFact]
    public async Task ASessionThatTwoListsMissIsReleased()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var held = await JoinedPlayers.JoinAsync(context, "held");
        var lost = await JoinedPlayers.JoinAsync(context, "lost");

        Assert.Empty(await context.CompareSessionsAsync([Entry(held)]));
        Assert.Equal("live", await JoinedPlayers.StateAsync(context, lost.SimulationSessionId));
        Assert.Equal([lost.SimulationSessionId], await MissingAsync(context));

        // A list right after it, as after a retry, is no second one.
        Assert.Empty(await context.CompareSessionsAsync([Entry(held)]));
        Assert.Equal("live", await JoinedPlayers.StateAsync(context, lost.SimulationSessionId));

        await PassMissingTimeAsync(context);
        Assert.Empty(await context.CompareSessionsAsync([Entry(held)]));
        Assert.Equal("released", await JoinedPlayers.StateAsync(context, lost.SimulationSessionId));
        Assert.Equal("live", await JoinedPlayers.StateAsync(context, held.SimulationSessionId));
        Assert.Equal(
            1,
            await context.ExecuteScalarIntAsync(
                $"select count(*) from social_account_changes where account_id = '{lost.AccountId}';"));
    }

    // A session that an operation of its player holds never makes the comparison wait while it holds
    // the others. The next comparison does for it what this one did for the rest.
    [PostgresIntegrationFact]
    public async Task ASessionThatSomethingElseHoldsIsLeftToTheNextComparison()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var sessions = new List<ConsumedSimulationJoinTicketResponse>();
        for (var index = 0; index < 4; index++)
        {
            sessions.Add(await JoinedPlayers.JoinAsync(context, $"held{index}"));
        }

        var ids = sessions.Select(session => session.SimulationSessionId).ToArray();
        await context.ExecuteAsync(
            $"""
            update character_simulation_sessions
            set missing_since = now() - interval '{SimulationSessionComparisonService.MissingTime.TotalSeconds} seconds';
            update account_sessions set revoked_at = now()
            where id in (select account_session_id from character_simulation_sessions where id in ('{ids[0]}', '{ids[1]}'));
            """);

        // The list names the first two, whose account sessions ended, and misses the last two.
        var listed = sessions.Take(2).Select(Entry).ToArray();
        await using (await HeldRowLock.SessionAsync(context, ids[0]))
        await using (await HeldRowLock.SessionAsync(context, ids[2]))
        {
            await CompareAsync();
        }

        Assert.Equal([ids[1]], await IdsAsync("account_session_ended_at is not null"));
        Assert.Equal(new[] { ids[0], ids[2] }.Order(), (await MissingAsync(context)).Order());
        Assert.Equal([ids[3]], await IdsAsync("released_at is not null"));

        await CompareAsync();

        Assert.Equal(ids.Take(2).Order(), (await IdsAsync("account_session_ended_at is not null")).Order());
        Assert.Equal(2, await context.ExecuteScalarIntAsync("select count(*) from simulation_ended_logins;"));
        Assert.Empty(await MissingAsync(context));
        Assert.Equal(ids.Skip(2).Order(), (await IdsAsync("released_at is not null")).Order());

        async Task CompareAsync()
        {
            var comparison = await context.SimulationSessionComparisonService.CompareAsync(
                WorkerId,
                new SimulationSessionComparisonRequest(RuntimeId, listed),
                CancellationToken.None).WaitAsync(MustFinishWithin);
            Assert.True(comparison.Succeeded, comparison.Error?.Message);
        }

        async Task<Guid[]> IdsAsync(string condition)
        {
            var found = new List<Guid>();
            await using var command = context.DataSource.CreateCommand(
                $"select id from character_simulation_sessions where {condition};");
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                found.Add(reader.GetGuid(0));
            }

            return found.ToArray();
        }
    }

    // A session that is back on the list, or that a reconnect gave a new token, was never lost.
    [PostgresIntegrationFact]
    public async Task ASessionThatComesBackStartsItsMissingTimeOver()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "returning");
        var session = await JoinedPlayers.JoinAsync(context, player);
        await context.CompareSessionsAsync([]);
        await PassMissingTimeAsync(context);

        Assert.Empty(await context.CompareSessionsAsync([Entry(session)]));
        Assert.Empty(await MissingAsync(context));
        await context.CompareSessionsAsync([]);
        Assert.Equal("live", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));

        await PassMissingTimeAsync(context);
        var reconnected = await JoinedPlayers.JoinAsync(context, player);
        Assert.True(reconnected.IsReconnect);
        Assert.Empty(await MissingAsync(context));
        await context.CompareSessionsAsync([]);
        Assert.Equal("live", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));
    }

    // A worker without players still sends its empty list, which is how the last lost session goes.
    [PostgresIntegrationFact]
    public async Task AnEmptyListReleasesEverySessionThatNobodyHoldsAndNoneOfAnotherRuntime()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var session = await JoinedPlayers.JoinAsync(context, "alone");
        await context.CompareSessionsAsync([]);
        await PassMissingTimeAsync(context);

        await context.CompareSessionsAsync([], runtimeId: "another-runtime");
        Assert.Equal("live", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));
        await context.CompareSessionsAsync([]);

        Assert.Equal("released", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));
    }

    // A registration that failed before it released the sessions of the runtime before it leaves
    // them ended but not released, and the new runtime's lists clear them away.
    [PostgresIntegrationFact]
    public async Task ASessionThatARegistrationLeftBehindIsReleased()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var left = await JoinedPlayers.JoinAsync(context, "left");
        await context.ExpireSessionLeasesAsync();
        await context.ExecuteAsync("update simulation_workers set last_heartbeat_at = now() - interval '1 minute';");
        await context.HeartbeatWorkerAsync(runtimeId: "restarted-runtime");
        await context.ExecuteAsync("update character_simulation_sessions set released_at = null;");
        Assert.Equal("expired", await JoinedPlayers.StateAsync(context, left.SimulationSessionId));

        await context.CompareSessionsAsync([], runtimeId: "restarted-runtime");
        await PassMissingTimeAsync(context);
        await context.CompareSessionsAsync([], runtimeId: "restarted-runtime");

        Assert.Equal("released", await JoinedPlayers.StateAsync(context, left.SimulationSessionId));
    }

    // The sessions of development bots live in memory and share the list with the stored ones.
    [PostgresIntegrationFact]
    public async Task DevelopmentBotSessionsAreComparedBesideTheStoredOnes()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.JoinAsync(context, "player");
        var bots = new DevelopmentSimulationBotAuthority(
            new DevelopmentSimulationBotOptions(true, new string('s', 32), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(130), "Active Bot", 0),
            TimeProvider.System);
        var ticket = bots.IssueTicket(
            new DevelopmentSimulationBotTicketRequest(Guid.NewGuid(), 1, ShardId),
            new DevelopmentSimulationBotPlacement(ShardId, "development-world-1", WorkerId, RuntimeId, "127.0.0.1", 27015, 100, 0, 0, 0, 1, "simulation-revision", "collision-revision"));
        Assert.True(ticket.Succeeded, ticket.Error?.Message);
        Assert.True(bots.TryConsumeTicket(
            JoinTicketProofs.Consume(ticket.Value!, WorkerId, RuntimeId, ShardId),
            out var bot));
        var service = ActivatorUtilities.CreateInstance<SimulationSessionComparisonService>(context.Services, bots);

        var agreed = await service.CompareAsync(
            WorkerId,
            new SimulationSessionComparisonRequest(RuntimeId, [Entry(bot.Value!), Entry(player)]),
            CancellationToken.None);
        var stolen = await service.CompareAsync(
            WorkerId,
            new SimulationSessionComparisonRequest(RuntimeId, [Entry(bot.Value!) with { SessionToken = "another-token" }, Entry(player)]),
            CancellationToken.None);

        Assert.Empty(agreed.Value!.Differences);
        var difference = Assert.Single(stolen.Value!.Differences);
        Assert.Equal(bot.Value!.SimulationSessionId, difference.SimulationSessionId);
        Assert.Equal("invalid_simulation_session", difference.Error!.Code);
    }

    [PostgresIntegrationFact]
    public async Task AMalformedListIsRefusedAsAWhole()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var session = await JoinedPlayers.JoinAsync(context, "malformed");
        var entry = Entry(session);
        var tooMany = Enumerable.Range(0, SimulationSessionComparisonService.MaximumSessions + 1)
            .Select(_ => new SimulationSessionComparisonEntry(Guid.NewGuid(), "token"))
            .ToArray();

        (SimulationSessionComparisonRequest Request, string Code)[] cases =
        [
            (new SimulationSessionComparisonRequest(null, [entry]), "invalid_simulation_worker_identity"),
            (new SimulationSessionComparisonRequest("bad runtime", [entry]), "invalid_simulation_worker_identity"),
            (new SimulationSessionComparisonRequest(RuntimeId, null), SimulationSessionComparisonService.InvalidComparisonCode),
            (new SimulationSessionComparisonRequest(RuntimeId, tooMany), SimulationSessionComparisonService.InvalidComparisonCode),
            (new SimulationSessionComparisonRequest(RuntimeId, [entry, entry]), SimulationSessionComparisonService.InvalidComparisonCode),
            (new SimulationSessionComparisonRequest(RuntimeId, [entry with { SimulationSessionId = Guid.Empty }]), "invalid_simulation_session_id"),
            (new SimulationSessionComparisonRequest(RuntimeId, [entry with { SimulationSessionId = Guid.NewGuid(), SessionToken = " " }]), "invalid_simulation_session_token")
        ];

        foreach (var (request, code) in cases)
        {
            var refused = await context.SimulationSessionComparisonService.CompareAsync(
                WorkerId,
                request,
                CancellationToken.None);

            Assert.Equal(400, refused.StatusCode);
            Assert.Equal(code, refused.Error!.Code);
        }

        // A refused list says nothing about the sessions that it did not name.
        Assert.Empty(await MissingAsync(context));
    }

    // The route takes the largest list that a worker can send, with every optional value set.
    [Fact]
    public void TheLargestListFitsTheRequestLimitOfItsRoute()
    {
        var token = TokenGenerator.CreateToken();
        var entries = Enumerable.Range(0, SimulationSessionComparisonService.MaximumSessions)
            .Select(_ => new SimulationSessionComparisonEntry(Guid.NewGuid(), token)
            {
                ItemStateRevision = long.MaxValue,
                BlockRevision = long.MaxValue,
                ChatMutedUntil = DateTime.UtcNow,
                AccountSessionEnded = true
            })
            .ToArray();

        var body = JsonSerializer.SerializeToUtf8Bytes(
            new SimulationSessionComparisonRequest(new string('r', 128), entries),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.True(
            body.Length <= SimulationSessionComparisonService.MaximumRequestBytes,
            $"{body.Length} bytes do not fit {SimulationSessionComparisonService.MaximumRequestBytes}.");
    }

    private static SimulationSessionComparisonEntry Entry(ConsumedSimulationJoinTicketResponse session)
    {
        return PostgresIntegrationTestContext.CreateComparisonEntry(session);
    }

    private static async Task LogOutAsync(PostgresIntegrationTestContext context, IntegrationPlayer player)
    {
        var logout = await context.SessionService.RevokeAsync(
            player.Registration.AccountId,
            player.Registration.SessionId,
            AccountSessionRevocationReason.Logout,
            CancellationToken.None);
        Assert.True(logout.Succeeded, logout.Error?.Message);
    }

    // As if the sessions that are missing now had been missing for the whole time.
    private static Task PassMissingTimeAsync(PostgresIntegrationTestContext context)
    {
        return context.ExecuteAsync(
            $"""
            update character_simulation_sessions
            set missing_since = missing_since - interval '{SimulationSessionComparisonService.MissingTime.TotalSeconds} seconds'
            where missing_since is not null;
            """);
    }

    private static async Task<Guid[]> MissingAsync(PostgresIntegrationTestContext context)
    {
        var missing = new List<Guid>();
        await using var command = context.DataSource.CreateCommand(
            "select id from character_simulation_sessions where missing_since is not null and released_at is null order by id;");
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            missing.Add(reader.GetGuid(0));
        }

        return missing.ToArray();
    }
}
