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
    ILogger<AccountNotes> logger) : IDirectoryNotes
{
    // How long the change that a note is about waits for a group to answer. The group asks for the
    // note itself when this was not enough.
    public static readonly TimeSpan DeliveryTime = TimeSpan.FromSeconds(2);

    private const string NoteColumns = $"""
        note.id as "NoteId",
               note.account_session_id as "EndedLoginId",
               note.end_reason as "EndReason",
               {AccountFactsSql.Columns}
        """;

    // Adds a note of every given login that the caller's transaction ended, or without one a note
    // that the facts of the account changed. The caller holds the account's lock.
    public async Task<IReadOnlyList<PendingNotes>> AddAsync(
        PostgresTransactionScope scope,
        Guid accountId,
        IReadOnlyCollection<EndedLogin> endedLogins,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(endedLogins);
        var about = endedLogins.Count == 0 ? [null] : endedLogins.Cast<EndedLogin?>().ToArray();
        var added = groups.All
            .SelectMany(group => about.Select(ended => (Group: group, Id: Guid.NewGuid(), Ended: ended)))
            .ToArray();
        var rows = await scope.Connection.QueryAsync<NoteRow>(new CommandDefinition(
            $"""
            with note as (
                insert into account_notes (id, group_id, account_id, account_session_id, end_reason)
                select added.id, added.group_id, @AccountId, added.account_session_id, added.end_reason
                from unnest(@Ids::uuid[], @GroupIds::text[], @EndedLoginIds::uuid[], @EndReasons::text[])
                    as added(id, group_id, account_session_id, end_reason)
                returning id, account_id, account_session_id, end_reason
            )
            select {NoteColumns}
            from note
            join {AccountFactsSql.From} on account.id = note.account_id;
            """,
            new
            {
                AccountId = accountId,
                Ids = added.Select(note => note.Id).ToArray(),
                GroupIds = added.Select(note => note.Group.Id).ToArray(),
                EndedLoginIds = added.Select(note => note.Ended?.AccountSessionId).ToArray(),
                EndReasons = added.Select(note => note.Ended?.Reason).ToArray()
            },
            scope.Transaction,
            cancellationToken: cancellationToken));
        var groupOfNote = added.ToDictionary(note => note.Id, note => note.Group);
        return rows
            .Select(row => row.ToNote())
            .GroupBy(note => groupOfNote[note.Id])
            .Select(notes => new PendingNotes(notes.Key, notes.ToArray()))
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

    public async Task<IReadOnlyList<AccountNote>> ReadAsync(
        string groupId,
        IReadOnlyCollection<Guid> exceptAccountIds,
        int maximum,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(exceptAccountIds);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<NoteRow>(new CommandDefinition(
            $"""
            select {NoteColumns}
            from (
                select id, account_id, account_session_id, end_reason, noted_at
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
