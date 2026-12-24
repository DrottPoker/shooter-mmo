using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Accounts;

// Notes that a transaction added for a group, to be sent once it committed.
internal sealed record PendingNotes(ShardGroup Group, IReadOnlyList<AccountNote> Notes);

// What the directory tells the Shard Groups about their accounts, as docs/SCALING_DESIGN.md
// describes under Notes To A Group. A note commits with its change and goes out right after. It
// stays until the group confirmed it, and each group asks for the ones that it missed.
internal sealed class AccountNotes(
    NpgsqlDataSource dataSource,
    ShardGroups groups,
    ILogger<AccountNotes> logger)
{
    // How long the change that a note is about waits for a group to answer. The group asks for the
    // note itself when this was not enough.
    public static readonly TimeSpan DeliveryTime = TimeSpan.FromSeconds(2);

    private const string NoteColumns = $"""
        note.id as "NoteId",
               note.group_id as "GroupId",
               note.account_session_id as "EndedLoginId",
               note.end_reason as "EndReason",
               {AccountFactsSql.Columns}
        """;

    // Adds a note of every given login that the caller's transaction ended, or without one a note
    // that the facts of the account changed, for each group where the account has an open play. A
    // later play brings the facts and a login that counts with its join. The caller holds the
    // account's lock.
    public async Task<IReadOnlyList<PendingNotes>> AddAsync(
        PostgresTransactionScope scope,
        Guid accountId,
        IReadOnlyCollection<EndedLogin> endedLogins,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(endedLogins);
        var about = endedLogins.Count == 0 ? [null] : endedLogins.Cast<EndedLogin?>().ToArray();
        var rows = await scope.Connection.QueryAsync<NoteRow>(new CommandDefinition(
            $"""
            with note as (
                insert into account_notes (id, group_id, account_id, account_session_id, end_reason)
                select gen_random_uuid(), playing.group_id, @AccountId, ended.account_session_id, ended.end_reason
                from (
                    select distinct group_id
                    from account_plays
                    where account_id = @AccountId and ended_at is null
                ) playing
                cross join unnest(@EndedLoginIds::uuid[], @EndReasons::text[]) as ended(account_session_id, end_reason)
                returning id, group_id, account_id, account_session_id, end_reason
            )
            select {NoteColumns}
            from note
            join {AccountFactsSql.From} on account.id = note.account_id;
            """,
            new
            {
                AccountId = accountId,
                EndedLoginIds = about.Select(ended => ended?.AccountSessionId).ToArray(),
                EndReasons = about.Select(ended => ended?.Reason).ToArray()
            },
            scope.Transaction,
            cancellationToken: cancellationToken));
        return rows
            .GroupBy(row => row.GroupId, StringComparer.Ordinal)
            .Select(ofGroup => (Group: groups.Find(ofGroup.Key), Notes: ofGroup.Select(row => row.ToNote()).ToArray()))
            .Where(pending => pending.Group is not null)
            .Select(pending => new PendingNotes(pending.Group!, pending.Notes))
            .ToArray();
    }

    // Sends the notes that a committed transaction added. The change stands whatever happens here,
    // so nothing is thrown, and a caller that gave up does not stop it. The caller holds no
    // connection.
    public async Task SendAsync(IReadOnlyList<PendingNotes> pending)
    {
        ArgumentNullException.ThrowIfNull(pending);
        if (pending.Count == 0)
        {
            return;
        }

        using var timeout = new CancellationTokenSource(DeliveryTime);
        await Task.WhenAll(pending.Select(notes => SendAsync(notes, timeout.Token)));
    }

    // A directory that did not run heard nobody, which says nothing of the groups, so their silence
    // begins anew.
    public async Task ForgetSilenceAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            "update shard_group_contacts set heard_at = greatest(heard_at, clock_timestamp());",
            cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyList<AccountNote>> ReadAsync(
        string groupId,
        IReadOnlyCollection<Guid> exceptAccountIds,
        int maximum,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(exceptAccountIds);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        // Every group asks all the time, also when there is nothing for it, so this is how the
        // directory knows that it is there.
        var rows = await connection.QueryAsync<NoteRow>(new CommandDefinition(
            $"""
            insert into shard_group_contacts (group_id, heard_at)
            values (@GroupId, clock_timestamp())
            on conflict (group_id) do update set heard_at = greatest(shard_group_contacts.heard_at, excluded.heard_at);

            select {NoteColumns}
            from (
                select id, group_id, account_id, account_session_id, end_reason, noted_at
                from account_notes
                where group_id = @GroupId
                  and account_id <> all(@ExceptAccountIds)
                order by noted_at, id
                limit @Maximum
            ) note
            join {AccountFactsSql.From} on account.id = note.account_id
            order by note.noted_at, note.id;
            """,
            new { GroupId = groupId, ExceptAccountIds = exceptAccountIds.ToArray(), Maximum = maximum },
            cancellationToken: cancellationToken));
        return rows.Select(row => row.ToNote()).ToArray();
    }

    public async Task ConfirmAsync(
        string groupId,
        IReadOnlyCollection<Guid> noteIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(noteIds);
        if (noteIds.Count == 0)
        {
            return;
        }

        // Two confirmations of the same notes delete them once, and neither waits for the other.
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            with confirmed as materialized (
                select id from account_notes
                where id = any(@NoteIds) and group_id = @GroupId
                for update skip locked
            )
            delete from account_notes note
            using confirmed
            where note.id = confirmed.id;
            """,
            new { GroupId = groupId, NoteIds = noteIds.ToArray() },
            cancellationToken: cancellationToken));
    }

    private async Task SendAsync(PendingNotes pending, CancellationToken cancellationToken)
    {
        try
        {
            await pending.Group.Notes.StoreAsync(pending.Notes, cancellationToken);
            await ConfirmAsync(
                pending.Group.Id,
                pending.Notes.Select(note => note.Id).ToArray(),
                cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "Shard Group {GroupId} did not confirm {NoteCount} account notes. It asks for them itself.",
                pending.Group.Id,
                pending.Notes.Count);
        }
    }

    private sealed class NoteRow : AccountFactsRow
    {
        public Guid NoteId { get; init; }

        public string GroupId { get; init; } = string.Empty;

        public Guid? EndedLoginId { get; init; }

        public string? EndReason { get; init; }

        public AccountNote ToNote()
        {
            return new AccountNote(
                NoteId,
                ToFacts(),
                EndedLoginId is { } login ? new EndedLogin(login, EndReason!) : null);
        }
    }
}
