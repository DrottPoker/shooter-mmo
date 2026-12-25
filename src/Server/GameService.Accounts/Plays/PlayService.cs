using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Moves;
using Mmorpg.GameService.Accounts.Opening;
using Mmorpg.GameService.Accounts.Social;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.Server.Common.Identity;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Plays;

// The join of a character. The directory decides whether the login and the account may play and
// writes the play in a transaction of its own. Then it asks the Shard's group for a ticket, without
// a lock or a connection. A play that was opened and got no ticket is settled by the next join of
// the account, or within about a minute by the sweep.
internal sealed class PlayService(
    NpgsqlDataSource dataSource,
    ShardGroupReports shards,
    AccountPlays plays,
    CharacterMoves moves)
{
    public const string ShardGroupUnavailableCode = "shard_group_unavailable";
    public const string CharacterUnavailableCode = "character_unavailable";
    public const string OtherCharacterUnavailableCode = "account_character_unavailable";

    // How often a join begins again because something changed under it: a play in its way ended, or
    // another join of the account came first.
    private const int MaximumRounds = 5;

    // Opens a play when the login is active, the character is the account's, and no play is in the
    // way. None opens in a group that is retiring. The account's lock comes in the statement before. A
    // report of a group takes no such lock, so its insert can still come first.
    private const string OpenSql = $"""
        insert into account_plays (id, account_id, character_id, account_session_id, group_id, shard_id, attempt)
        select @PlayId, character.account_id, character.id, account_session.id, @GroupId, @ShardId, 1
        from account_characters character
        join account_sessions account_session
          on account_session.id = @AccountSessionId
         and account_session.account_id = character.account_id
         and account_session.revoked_at is null
         and account_session.expires_at > now()
        where character.id = @CharacterId
          and character.account_id = @AccountId
          and character.deleted_at is null
          and not exists (
              select 1
              from account_plays play
              where play.account_id = @AccountId
                and play.ended_at is null
                and (play.left_behind_at is null or play.character_id = @CharacterId))
          and not {ShardGroupEmptying.IsRetiringSql}
        on conflict do nothing;
        """;

    private static readonly string AdmissionSql = $"""
        select {AccountFactsSql.Columns},
               account_session.id is not null as "LoginExists",
               account_session.token_hash as "LoginTokenHash",
               account_session.expires_at > now() as "LoginLasts",
               account_session.revoked_at is not null as "LoginRevoked",
               account_session.revocation_reason as "RevocationReason",
               character.id is not null as "OwnsCharacter",
               character.home_number > 0 as "HasHome",
               character.home_number = 0
                   or character.home_group <> @GroupId
                   or exists (
                       select 1 from character_moves move
                       where move.character_id = character.id and move.ended_at is null) as "MayHaveToMove",
               {CharacterHolds.IsHeldSql("character.id")} as "IsHeld",
               {ShardGroupEmptying.IsRetiringSql} as "IsRetiring",
               array(select name from closed_databases) as "ClosedDatabases"
        from {AccountFactsSql.From}
        left join account_sessions account_session
          on account_session.id = @AccountSessionId and account_session.account_id = account.id
        left join account_characters character
          on character.id = @CharacterId
         and character.account_id = account.id
         and character.deleted_at is null
        where account.id = @AccountId;
        """;

    public async Task<ServiceResult<JoinShardResponse>> JoinAsync(
        AuthenticatedAccount account,
        string shardId,
        JoinShardRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(request);
        if (request.CharacterId == Guid.Empty)
        {
            return ServiceResult<JoinShardResponse>.BadRequest("invalid_character_id", "Character id is required.");
        }

        if (!Identifiers.IsServiceIdentifier(shardId))
        {
            return ServiceResult<JoinShardResponse>.BadRequest("invalid_shard_id", "Shard id is invalid.");
        }

        var normalizedShardId = shardId.Trim();
        if (await shards.FindGroupAsync(normalizedShardId, cancellationToken) is not { } group)
        {
            return ShardNotFound();
        }

        for (var round = 0; round < MaximumRounds; round++)
        {
            var step = await OpenAsync(account, group, normalizedShardId, request, cancellationToken);
            if (step.Refusal is { } refusal)
            {
                return refusal;
            }

            if (step.InTheWay is { } other)
            {
                if (await ClearAsync(other, group, request.CharacterId, cancellationToken) is { } conflict)
                {
                    return conflict;
                }

                continue;
            }

            if (step.Order is not { } order)
            {
                continue;
            }

            // A character that does not live in the group moves in between: the Shard keeps a place
            // for it, so nobody moves to a Shard that then has no room.
            var answer = await AskAsync(group, order, cancellationToken);
            var hasReservation = answer?.Outcome == JoinOutcome.Reserved;
            if (hasReservation)
            {
                var move = await moves.BringAsync(request.CharacterId, group, order.Play.PlayId, cancellationToken);
                if (move.Refusal is { } reason)
                {
                    await plays.SettleAsync(group.Id, [new PlayAttempt(order.Play, order.Attempt)], cancellationToken);
                    return ServiceResult<JoinShardResponse>.Conflict(reason.Code, reason.Message);
                }

                // The Shard answered a moment ago, so it is where the character lives that does not.
                if (move.IsOpen)
                {
                    return CharacterUnavailable();
                }

                // Another join may have ended the play while the group did not answer it, and then the
                // group does not know that the play is over.
                if (!await plays.IsOpenAsync(order.Play.PlayId, cancellationToken))
                {
                    if (order.Attempt == 1)
                    {
                        return Overtaken();
                    }

                    continue;
                }

                answer = await AskAsync(group, order with { Arriving = false }, cancellationToken);
            }

            switch (answer?.Outcome)
            {
                case null:
                    // The ticket may exist, so the play stays open.
                    return Unavailable();
                case JoinOutcome.Issued:
                    return Reachable(answer.Result!.Value!, group);
                case JoinOutcome.Refused:
                    if (hasReservation)
                    {
                        await plays.SettleAsync(group.Id, [new PlayAttempt(order.Play, order.Attempt)], cancellationToken);
                    }
                    else if (order.Attempt == 1)
                    {
                        await plays.ForgetRefusedAsync(order.Play.PlayId, cancellationToken);
                    }

                    return answer.Result!;
                case JoinOutcome.PlayEnded:
                    await plays.ReportAsync(group.Id, [new PlayReport(order.Play, PlayState.Ended)], isAwaited: true, cancellationToken);
                    if (order.Attempt == 1)
                    {
                        return Overtaken();
                    }

                    break;
                case JoinOutcome.OtherPlay:
                    await plays.ReportAsync(group.Id, [answer.Other!], isAwaited: true, cancellationToken);
                    break;
                case JoinOutcome.Outdated:
                    break;
                default:
                    throw new InvalidOperationException($"Unknown join outcome {answer.Outcome}.");
            }
        }

        return Unavailable();
    }

    // The ticket with the address of the group, which the directory alone decides.
    private static ServiceResult<JoinShardResponse> Reachable(JoinShardResponse ticket, ShardGroup group)
    {
        return ServiceResult<JoinShardResponse>.Ok(ticket with
        {
            Shard = ticket.Shard with { GameServiceAddress = group.PublicAddress }
        });
    }

    // Null when the group did not answer.
    private static async Task<JoinAnswer?> AskAsync(
        ShardGroup group,
        JoinOrder order,
        CancellationToken cancellationToken)
    {
        try
        {
            return await group.Plays.JoinAsync(order, cancellationToken);
        }
        catch (ShardGroupUnavailableException)
        {
            return null;
        }
    }

    // Decides under the account's lock, in one round trip and the commit. A login, a logout, a mute
    // or a filter either came before, and is seen, or finds the play and tells its group.
    private async Task<JoinStep> OpenAsync(
        AuthenticatedAccount account,
        ShardGroup group,
        string shardId,
        JoinShardRequest request,
        CancellationToken cancellationToken)
    {
        var play = new PlayKey(Guid.NewGuid(), account.AccountId, request.CharacterId, shardId);
        var parameters = new
        {
            play.PlayId,
            play.AccountId,
            play.CharacterId,
            play.ShardId,
            GroupId = group.Id,
            AccountSessionId = account.SessionId
        };
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var scope = new PostgresTransactionScope(connection, transaction);
        var batch = new PostgresBatch(scope);
        batch.QuerySingleOrDefault<Guid?>(AccountLocks.LockSql, parameters);
        batch.Execute(OpenSql, parameters);
        var admission = batch.QuerySingleOrDefault<AdmissionRow>(AdmissionSql, parameters);
        var open = batch.Query<OpenPlay>(OpenPlay.OfAccountSql, parameters);
        await batch.ExecuteAsync(cancellationToken);

        if (admission.Value is not { } admitted)
        {
            return JoinStep.Refuse(CharacterNotFound());
        }

        if (admitted.LoginEnd is { } loginEnd)
        {
            return JoinStep.Refuse(loginEnd);
        }

        if (!admitted.OwnsCharacter)
        {
            return JoinStep.Refuse(CharacterNotFound());
        }

        if (admitted.IsHeld)
        {
            return JoinStep.Refuse(ServiceResult<JoinShardResponse>.Conflict(
                CharacterHolds.ClosedCode, "The character is closed until support has corrected it."));
        }

        // A character leaves no home while a database is checked, and nobody plays in one that is.
        if (admitted.ClosedDatabases is { Length: > 0 } closed
            && ((admitted.MayHaveToMove == true && admitted.HasHome == true)
                || closed.Contains(ClosedDatabases.Directory, StringComparer.Ordinal)
                || closed.Contains(group.Id, StringComparer.Ordinal)))
        {
            return JoinStep.Refuse(Unavailable());
        }

        if (open.Value.Any(candidate => candidate.Id == play.PlayId))
        {
            await transaction.CommitAsync(cancellationToken);
            return JoinStep.Ask(new JoinOrder(
                play,
                1,
                admitted.ToFacts(),
                account.SessionId,
                admitted.LoginTokenHash!,
                LoginPastItsEnd: false,
                request,
                admitted.MayHaveToMove == true));
        }

        // The same character on the same Shard goes on with its play: a reconnect, or a join whose
        // ticket was not used.
        var own = open.Value.FirstOrDefault(candidate =>
            candidate.CharacterId == play.CharacterId && candidate.ShardId == shardId && candidate.GroupId == group.Id);
        var other = open.Value.FirstOrDefault(candidate =>
            candidate != own && (!candidate.LeftBehind || candidate.CharacterId == play.CharacterId));

        // Who plays in a group that is retiring may come back to it. Nobody else begins there, and no
        // play elsewhere ends for it.
        if (own is null && admitted.IsRetiring)
        {
            return JoinStep.Refuse(ShardNotFound());
        }

        if (other is not null)
        {
            return JoinStep.Clear(other);
        }

        // The clock does not end a login while its character is in the World, and nothing else
        // begins with it.
        if (admitted.LoginLasts != true && own?.AccountSessionId != account.SessionId)
        {
            return JoinStep.Refuse(InvalidLogin());
        }

        if (own is null)
        {
            return JoinStep.Again;
        }

        if (await GoOnAsync(scope, own, account.SessionId, admitted.LoginLasts == true, cancellationToken) is not { } attempt)
        {
            return JoinStep.Again;
        }

        if (own.Started && own.AccountSessionId != account.SessionId)
        {
            await SocialAccountChanges.NoteAsync(scope, [account.AccountId], cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return JoinStep.Ask(new JoinOrder(
            own.Key,
            attempt,
            admitted.ToFacts(),
            account.SessionId,
            admitted.LoginTokenHash!,
            admitted.LoginLasts != true,
            request,
            admitted.MayHaveToMove == true));
    }

    // The number of the next order of the play. Null when a report or a refusal, which take no lock
    // of the account, ended or forgot it in this moment, or brought another open one. A login whose
    // time ran out counts only if the character is in the World already, so its joins never make an
    // unfinished play last longer, and with it the login.
    private static async Task<int?> GoOnAsync(
        PostgresTransactionScope scope,
        OpenPlay own,
        Guid accountSessionId,
        bool loginLasts,
        CancellationToken cancellationToken)
    {
        try
        {
            return await scope.Connection.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
                """
                update account_plays
                set attempt = attempt + 1,
                    attempted_at = case when @LoginLasts then clock_timestamp() else attempted_at end,
                    account_session_id = @AccountSessionId,
                    left_behind_at = null
                where id = @PlayId and ended_at is null
                returning attempt;
                """,
                new { PlayId = own.Id, AccountSessionId = accountSessionId, LoginLasts = loginLasts },
                scope.Transaction,
                cancellationToken: cancellationToken));
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return null;
        }
    }

    // Asks the group of a play that is in the way to end it. Null when the way is free, or when the
    // play was renewed meanwhile, so the join must look again.
    private async Task<ServiceResult<JoinShardResponse>?> ClearAsync(
        OpenPlay other,
        ShardGroup group,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        var sameCharacter = other.CharacterId == characterId;
        var reports = await plays.SettleAsync(other.GroupId, [other.AsOfNow], cancellationToken);
        if (reports is not { Count: > 0 })
        {
            // An answer without the play comes from a group that is only busy.
            if (reports is null && await plays.EndBeforeArrivalAsync(other, cancellationToken))
            {
                return null;
            }

            if (!sameCharacter && await plays.LeaveBehindAsync(other.GroupId, other.Id, cancellationToken))
            {
                return null;
            }

            // The player reads that the chosen Shard is silent only when it is.
            return other.GroupId == group.Id ? Unavailable()
                : sameCharacter ? CharacterUnavailable()
                : OtherCharacterUnavailable();
        }

        if (reports.All(report => report.State != PlayState.InWorld))
        {
            return null;
        }

        return sameCharacter
            ? ServiceResult<JoinShardResponse>.Conflict(
                "character_already_active",
                $"Character is already active on shard {other.ShardId}.")
            : ServiceResult<JoinShardResponse>.Conflict(
                "account_character_already_active",
                "Another character on this account already has an active simulation session.");
    }

    private static ServiceResult<JoinShardResponse> CharacterNotFound()
    {
        return ServiceResult<JoinShardResponse>.NotFound("character_not_found", "Character was not found.");
    }

    private static ServiceResult<JoinShardResponse> ShardNotFound()
    {
        return ServiceResult<JoinShardResponse>.NotFound("shard_not_found", "Shard was not found.");
    }

    // Another join of the account ended the play that this one had just opened. That one goes on, so
    // this one must not: two joins at once would end each other's plays until both gave up.
    private static ServiceResult<JoinShardResponse> Overtaken()
    {
        return ServiceResult<JoinShardResponse>.Conflict(
            "account_character_already_active",
            "Another join of the account came after this one.");
    }

    private static ServiceResult<JoinShardResponse> InvalidLogin()
    {
        return ServiceResult<JoinShardResponse>.Unauthorized(
            AccountSessionErrorCode.InvalidToken,
            AccountSessionErrorCode.InvalidTokenMessage);
    }

    private static ServiceResult<JoinShardResponse> Unavailable()
    {
        return ServiceResult<JoinShardResponse>.ServiceUnavailable(
            ShardGroupUnavailableCode,
            "The Shard does not answer right now. Try again in a moment.");
    }

    private static ServiceResult<JoinShardResponse> CharacterUnavailable()
    {
        return ServiceResult<JoinShardResponse>.ServiceUnavailable(
            CharacterUnavailableCode,
            "The character last played on a Shard that does not answer right now. Try again in a moment.");
    }

    private static ServiceResult<JoinShardResponse> OtherCharacterUnavailable()
    {
        return ServiceResult<JoinShardResponse>.ServiceUnavailable(
            OtherCharacterUnavailableCode,
            "Another character on this account was last on a Shard that does not answer right now. Try again in a few minutes.");
    }

    // What a round of a join does next: refuse it, clear a play that is in the way, ask the group
    // for a ticket, or, with nothing set, begin again.
    private sealed record JoinStep(
        ServiceResult<JoinShardResponse>? Refusal,
        OpenPlay? InTheWay,
        JoinOrder? Order)
    {
        public static JoinStep Again { get; } = new(null, null, null);

        public static JoinStep Refuse(ServiceResult<JoinShardResponse> refusal) => new(refusal, null, null);

        public static JoinStep Clear(OpenPlay other) => new(null, other, null);

        public static JoinStep Ask(JoinOrder order) => new(null, null, order);
    }

    private sealed class AdmissionRow : AccountFactsRow
    {
        public bool LoginExists { get; init; }

        public string? LoginTokenHash { get; init; }

        public bool? LoginLasts { get; init; }

        public bool LoginRevoked { get; init; }

        public bool IsRetiring { get; init; }

        public string? RevocationReason { get; init; }

        public bool OwnsCharacter { get; init; }

        public bool? HasHome { get; init; }

        public bool? MayHaveToMove { get; init; }

        public bool IsHeld { get; init; }

        public string[]? ClosedDatabases { get; init; }

        // The answer of the authentication, which the login passed when its end was cached or had
        // not come yet. Null while nobody ended it.
        public ServiceResult<JoinShardResponse>? LoginEnd =>
            RevocationReason == AccountSessionRevocationReason.SessionReplaced
                ? ServiceResult<JoinShardResponse>.Unauthorized(
                    AccountSessionErrorCode.SessionReplaced,
                    AccountSessionErrorCode.SessionReplacedMessage)
                : !LoginExists || LoginRevoked ? InvalidLogin() : null;
    }
}
