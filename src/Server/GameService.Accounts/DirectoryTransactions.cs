using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Social;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Accounts;

internal sealed class DirectoryTransactions : IDirectoryTransactions
{
    private const string AdmissionSql = $"""
        select {AccountFactsSql.Columns},
               account_session.id is not null as "SessionExists",
               account_session.expires_at > now() as "SessionLasts",
               account_session.revoked_at is not null as "SessionRevoked",
               account_session.revocation_reason as "RevocationReason"
        from {AccountFactsSql.From}
        left join account_sessions account_session
          on account_session.id = @AccountSessionId and account_session.account_id = account.id
        where account.id = @AccountId;
        """;

    public async Task<JoinAdmission?> AdmitJoinAsync(
        PostgresTransactionScope scope,
        Guid accountId,
        Guid accountSessionId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        // The second statement has a snapshot of its own, taken once the first holds the account.
        var batch = new PostgresBatch(scope);
        batch.QuerySingleOrDefault<Guid?>(AccountLocks.LockSql, new { AccountId = accountId });
        var admission = batch.QuerySingleOrDefault<AdmissionRow>(
            AdmissionSql,
            new { AccountId = accountId, AccountSessionId = accountSessionId });
        await batch.ExecuteAsync(cancellationToken);
        return admission.Value is { } row ? new JoinAdmission(row.Login, row.ToFacts()) : null;
    }

    public Task NotePlacesChangedAsync(
        PostgresTransactionScope scope,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(accountIds);
        return SocialAccountChanges.NoteAsync(scope, accountIds, cancellationToken);
    }

    private sealed class AdmissionRow : AccountFactsRow
    {
        public bool SessionExists { get; init; }

        public bool? SessionLasts { get; init; }

        public bool SessionRevoked { get; init; }

        public string? RevocationReason { get; init; }

        public JoiningLogin Login =>
            !SessionExists ? JoiningLogin.Ended
            : RevocationReason == AccountSessionRevocationReason.SessionReplaced ? JoiningLogin.Replaced
            : SessionRevoked ? JoiningLogin.Ended
            : SessionLasts == true ? JoiningLogin.Active
            : JoiningLogin.PastItsEnd;
    }
}
