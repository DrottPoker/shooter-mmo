using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Social;
using Mmorpg.GameService.Placement;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing;

namespace Mmorpg.Integration.Tests;

// The release that gave the directory tables of its own, on a database with accounts, characters,
// players in the World and a ticket on its way. The players notice nothing.
public sealed class DirectoryUpgradeIntegrationTests
{
    private const string WorkerId = "local-simulation-worker-1";
    private const string RuntimeId = "integration-worker-runtime";
    private const string ShardId = "local-shard-1";

    // What the migrations from that release on did, undone, so the rows are as GameService from
    // before it wrote them.
    private const string UndoRelease = """
        drop table set_aside_items;
        drop index ix_item_instances_moved;
        drop index ix_item_destructions_moved;
        drop table character_holds;
        drop table closed_databases;
        alter table item_destructions drop column move_count;
        alter table item_instances drop column move_count;
        drop table character_arrivals;
        drop table character_departures;
        alter table characters
            drop column home_number,
            drop column moved_away_at;
        drop table character_moves;
        drop table account_character_previews;
        drop table account_plays;
        drop table shard_group_contacts;
        drop table shard_group_reports;
        drop trigger follow_simulation_session on character_simulation_sessions;
        drop function follow_simulation_session();
        drop trigger give_simulation_session_a_play on character_simulation_sessions;
        drop function give_simulation_session_a_play();
        alter table character_simulation_sessions drop column play_id;
        alter table simulation_join_tickets drop column play_id;
        drop table simulation_plays;
        drop sequence simulation_play_revisions;
        drop table account_notes;
        alter table accounts drop column facts_revision;
        drop sequence account_facts_revisions;
        drop table simulation_ended_logins;
        drop trigger use_up_ticket_of_ended_login on simulation_join_tickets;
        drop function use_up_ticket_of_ended_login();
        drop trigger use_up_tickets_with_login on account_sessions;
        drop function use_up_tickets_with_login();
        drop trigger register_account_character on characters;
        drop function register_account_character();
        drop table account_characters;
        drop table simulation_accounts;
        alter table characters
            add constraint characters_account_id_fkey
                foreign key (account_id) references accounts(id) on delete cascade;
        alter table character_simulation_sessions
            drop column account_session_end_reason,
            add constraint character_world_sessions_account_id_fkey
                foreign key (account_id) references accounts(id) on delete cascade,
            add constraint character_world_sessions_account_session_id_fkey
                foreign key (account_session_id) references account_sessions(id) on delete set null;
        alter table simulation_join_tickets
            drop column login_past_its_end,
            add constraint world_join_tickets_account_id_fkey
                foreign key (account_id) references accounts(id) on delete cascade,
            add constraint world_join_tickets_account_session_id_fkey
                foreign key (account_session_id) references account_sessions(id) on delete set null;
        alter table item_operations
            add constraint item_operations_actor_account_id_fkey
                foreign key (actor_account_id) references accounts(id) on delete set null;
        delete from schema_migrations where id >= '202612240900';
        delete from character_data_steps where id in ('directory_entries', 'directory_previews');
        """;

    [PostgresIntegrationFact]
    public async Task PlayersInTheWorldAndOnTheirWayGoOnAfterTheUpgrade()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var playing = await RegisterAsync(context, "playing");
        var playingSession = await JoinAsync(context, playing);
        var replaced = await RegisterAsync(context, "replaced");
        var replacedSession = await JoinAsync(context, replaced);
        var newLogin = await LogInAsync(context, "replaced");
        var muted = await RegisterAsync(context, "muted");
        var mutedSession = await JoinAsync(context, muted);
        var blocked = Guid.NewGuid();
        await MuteAsync(context, muted.Registration.AccountId);
        await BlockAsync(context, muted.Registration.AccountId, blocked);
        var arriving = await RegisterAsync(context, "arriving");
        var ticket = await TicketAsync(context, arriving);
        var world = new ItemScenarioWorld(context);
        var inventory = (await world.LoadStateAsync(playing.Character.Id)).PermanentInventoryContainerId;
        var itemId = await world.GrantAsync(playing.Character.Id, "fixture.potion", 1, inventory, 0);
        var deleted = await context.CharacterService.CreateAsync(
            playing.Registration.AccountId,
            new CreateCharacterRequest("Deleted Hero"),
            CancellationToken.None);
        await context.ExecuteAsync($"update characters set deleted_at = now() where id = '{deleted.Value!.Id}';");
        await context.ExecuteAsync(UndoRelease);
        context.DataSource.Clear();

        await context.InitializeDatabaseAsync();

        // Every character has its entry, and nobody needed a copy of an account yet.
        Assert.Equal(5, await context.ExecuteScalarIntAsync("select count(*) from account_characters;"));
        Assert.Equal(0, await context.ExecuteScalarIntAsync(
            """
            select count(*)
            from account_characters entry
            full join characters character on character.id = entry.id
            where (entry.id, entry.account_id, entry.name, entry.normalized_name, entry.created_at, entry.deleted_at)
                is distinct from (character.id, character.account_id, character.name, character.normalized_name,
                    character.created_at, character.deleted_at)
               or (entry.home_group, entry.home_number) is distinct from ('group-1', 1);
            """));
        Assert.Equal(0, await context.ExecuteScalarIntAsync("select count(*) from simulation_accounts;"));
        Assert.Equal(
            ["Playing Hero"],
            (await context.CharacterService.ListAsync(playing.Registration.AccountId, CancellationToken.None))
                .Value!.Select(character => character.Name));
        var taken = await context.CharacterService.CreateAsync(
            playing.Registration.AccountId,
            new CreateCharacterRequest("deleted hero"),
            CancellationToken.None);
        Assert.Equal("character_name_taken", taken.Error!.Code);

        // The players in the World have a play each, which the directory hears of at once.
        Assert.Equal(3, await context.ExecuteScalarIntAsync(
            "select count(*) from simulation_plays where started_at is not null and unreported;"));
        await context.ReportPlaysAsync();
        Assert.Equal(3, await OpenPlaysAsync(context));

        // The change feed names what it had named, now with facts that the group fetched.
        var changes = (await context.HeartbeatWorkerAsync()).SessionChanges
            .ToDictionary(change => change.SimulationSessionId);
        Assert.Equal(
            new[] { replacedSession.SimulationSessionId, mutedSession.SimulationSessionId }.Order(),
            changes.Keys.Order());
        Assert.NotNull(changes[replacedSession.SimulationSessionId].Facts.AccountSessionEnded);
        Assert.Equal("spam", changes[mutedSession.SimulationSessionId].Facts.ChatMuteReason);
        Assert.Equal([blocked], changes[mutedSession.SimulationSessionId].Facts.BlockedAccounts!);

        // The first comparison fills in why the replaced login ended, and leaves the player alone
        // whose session and login agree.
        var differences = (await context.CompareSessionsAsync(
                new[] { playingSession, replacedSession, mutedSession }
                    .Select(PostgresIntegrationTestContext.CreateComparisonEntry)))
            .ToDictionary(difference => difference.SimulationSessionId);
        Assert.Equal(
            SimulationAccountSessionEndCodes.Replaced,
            differences[replacedSession.SimulationSessionId].Facts!.AccountSessionEnded);
        Assert.Null(differences[playingSession.SimulationSessionId].Facts);
        Assert.Equal(3, await context.ExecuteScalarIntAsync("select count(*) from simulation_accounts;"));

        // The player on the way arrives, the one in the World comes back and leaves, and the one
        // whose login was replaced comes back with the new one.
        var arrived = await ConsumeAsync(context, ticket);
        Assert.False(arrived.IsReconnect);
        await context.ReportPlaysAsync();
        Assert.Equal(4, await OpenPlaysAsync(context));
        var again = await JoinAsync(context, playing);
        Assert.Equal(playingSession.SimulationSessionId, again.SimulationSessionId);
        Assert.Equal(0, (await world.LoadItemAsync(itemId)).ContainerSlotIndex);
        var moved = await JoinAsync(context, replaced with { Account = newLogin });
        Assert.Equal(replacedSession.SimulationSessionId, moved.SimulationSessionId);
        var logout = await context.SessionService.RevokeAsync(
            playing.Registration.AccountId,
            playing.Registration.SessionId,
            AccountSessionRevocationReason.Logout,
            CancellationToken.None);
        Assert.True(logout.Succeeded, logout.Error?.Message);
        var ended = (await context.HeartbeatWorkerAsync()).SessionChanges
            .Single(change => change.SimulationSessionId == playingSession.SimulationSessionId);
        Assert.Equal(SimulationAccountSessionEndCodes.Ended, ended.Facts.AccountSessionEnded);
        await EconomyAudit.AssertCleanAsync(context);
    }

    // GameService from before the release runs beside the new one while it is rolled out, and after a
    // rollback. These are its statements for a logout, a mute and a new character.
    [PostgresIntegrationFact]
    public async Task WhatTheVersionBeforeWritesReachesThePlayerWithTheNextComparison()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var loggedOut = await RegisterAsync(context, "leaving");
        var loggedOutSession = await JoinAsync(context, loggedOut);
        var muted = await RegisterAsync(context, "loud");
        var mutedSession = await JoinAsync(context, muted);
        var characterId = Guid.NewGuid();
        await context.ExecuteAsync(
            $"""
            update account_sessions set revoked_at = now(), revocation_reason = 'session_replaced'
            where id = '{loggedOut.Registration.SessionId}';
            update character_simulation_sessions set account_session_ended_at = now()
            where id = '{loggedOutSession.SimulationSessionId}';
            update accounts set chat_muted_until = now() + interval '1 hour', chat_mute_reason = 'spam'
            where id = '{muted.Registration.AccountId}';
            insert into characters (id, account_id, name, normalized_name)
            values ('{characterId}', '{muted.Registration.AccountId}', 'Older Hero', 'OLDER HERO');
            """);

        var differences = (await context.CompareSessionsAsync(
                new[] { loggedOutSession, mutedSession }.Select(PostgresIntegrationTestContext.CreateComparisonEntry)))
            .ToDictionary(difference => difference.SimulationSessionId);

        Assert.Equal(
            SimulationAccountSessionEndCodes.Replaced,
            differences[loggedOutSession.SimulationSessionId].Facts!.AccountSessionEnded);
        Assert.Equal("spam", differences[mutedSession.SimulationSessionId].Facts!.ChatMuteReason);
        Assert.Equal(
            AccountSessionRevocationReason.SessionReplaced,
            await context.ExecuteScalarStringAsync(
                $"select account_session_end_reason from character_simulation_sessions where id = '{loggedOutSession.SimulationSessionId}';"));
        Assert.Equal(1, await context.ExecuteScalarIntAsync(
            $"select count(*) from account_characters where id = '{characterId}' and account_id = '{muted.Registration.AccountId}';"));
    }

    // The plays that are in the World and that both sides know as the same.
    private static Task<int> OpenPlaysAsync(PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarIntAsync(
            """
            select count(*)
            from account_plays play
            join simulation_plays known on known.id = play.id and not known.unreported
            join character_simulation_sessions session on session.play_id = play.id and session.released_at is null
            where play.ended_at is null
              and play.started_at is not null
              and known.ended_at is null
              and (play.account_id, play.character_id, play.shard_id, play.account_session_id)
                  is not distinct from (session.account_id, session.character_id, session.shard_id, session.account_session_id);
            """);
    }

    private static Task<IntegrationPlayer> RegisterAsync(PostgresIntegrationTestContext context, string name)
    {
        return context.RegisterPlayerAsync(
            $"{name}@example.com",
            $"{name}_player",
            $"{char.ToUpperInvariant(name[0])}{name[1..]} Hero");
    }

    private static async Task<AuthenticatedAccount> LogInAsync(PostgresIntegrationTestContext context, string name)
    {
        var login = await context.AccountService.LoginAsync(
            new LoginAccountRequest($"{name}_player", "TestPass123!"),
            CancellationToken.None);
        Assert.True(login.Succeeded, login.Error?.Message);
        return (await context.SessionService.AuthenticateTokenAsync(login.Value!.SessionToken, CancellationToken.None))!;
    }

    private static async Task<JoinShardResponse> TicketAsync(
        PostgresIntegrationTestContext context,
        IntegrationPlayer player)
    {
        var ticket = await context.PlayService.JoinAsync(
            player.Account,
            ShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(ticket.Succeeded, ticket.Error?.Message);
        return ticket.Value!;
    }

    private static async Task<ConsumedSimulationJoinTicketResponse> ConsumeAsync(
        PostgresIntegrationTestContext context,
        JoinShardResponse ticket)
    {
        var consumed = await context.ShardService.ConsumeJoinTicketAsync(
            JoinTicketProofs.Consume(ticket, WorkerId, RuntimeId, ShardId),
            CancellationToken.None);
        Assert.True(consumed.Succeeded, consumed.Error?.Message);
        return consumed.Value!;
    }

    private static async Task<ConsumedSimulationJoinTicketResponse> JoinAsync(
        PostgresIntegrationTestContext context,
        IntegrationPlayer player)
    {
        return await ConsumeAsync(context, await TicketAsync(context, player));
    }

    private static async Task MuteAsync(PostgresIntegrationTestContext context, Guid accountId)
    {
        Assert.Equal(
            0,
            await ChatCommandLine.TryRunAsync(context.Services, ["chat-mute", accountId.ToString(), "60", "spam"]));
    }

    private static Task BlockAsync(PostgresIntegrationTestContext context, Guid account, Guid blocked)
    {
        return SocialEndpoints.Project(
            new BlockFilter(account, 1, [blocked]),
            context.Services.GetRequiredService<AccountNotes>(),
            context.DataSource,
            CancellationToken.None);
    }
}
