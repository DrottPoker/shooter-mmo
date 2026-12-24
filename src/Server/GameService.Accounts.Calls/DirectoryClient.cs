using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Accounts.Calls;

// The directory in another process, as a Shard Group calls it. The group's id goes with the
// credentials, so one that a caller names must be the group's own.
internal sealed class DirectoryClient(ServiceCaller caller, string ownGroupId)
    : IAccountDirectory, IAccountLogins, IDirectoryNotes, IDirectoryPlays, IDirectoryShards
{
    // The API answers 503 with the code and the text. A directory that is closed says so itself.
    public static Exception Unavailable(CallFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return failure.Code == DirectoryAvailability.ClosedCode
            ? new ServiceUnavailableException(DirectoryAvailability.ClosedCode, DirectoryAvailability.ClosedMessage)
            : new ServiceUnavailableException(DirectoryAvailability.UnavailableCode, DirectoryAvailability.UnavailableMessage);
    }

    public Task<IReadOnlyList<AccountFacts>> ReadFactsAsync(
        string groupId,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken)
    {
        EnsureOwn(groupId);
        return caller.CallAsync(DirectoryCalls.ReadFacts, accountIds, cancellationToken);
    }

    public Task<IReadOnlyDictionary<Guid, string>> ReadUsernamesAsync(
        string groupId,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken)
    {
        EnsureOwn(groupId);
        return caller.CallAsync(DirectoryCalls.ReadUsernames, accountIds, cancellationToken);
    }

    public Task<IReadOnlyList<PlayingLoginAnswer>> ReportPlayingLoginsAsync(
        string groupId,
        IReadOnlyCollection<PlayingLogin> logins,
        CancellationToken cancellationToken)
    {
        EnsureOwn(groupId);
        return caller.CallAsync(DirectoryCalls.ReportPlayingLogins, logins, cancellationToken);
    }

    public Task RegisterCharactersAsync(
        string groupId,
        IReadOnlyCollection<RegisteredCharacter> characters,
        CancellationToken cancellationToken)
    {
        EnsureOwn(groupId);
        return caller.CallAsync(DirectoryCalls.RegisterCharacters, characters, cancellationToken);
    }

    public Task<IReadOnlyList<CharacterLook>> ReadLooksWithoutHomeAsync(CancellationToken cancellationToken)
    {
        return caller.CallAsync(DirectoryCalls.ReadLooksWithoutHome, Nothing.Value, cancellationToken);
    }

    public Task ReportPreviewsAsync(
        string groupId,
        IReadOnlyCollection<CharacterPreview> previews,
        CancellationToken cancellationToken)
    {
        EnsureOwn(groupId);
        return caller.CallAsync(DirectoryCalls.ReportPreviews, previews, cancellationToken);
    }

    public Task<IReadOnlyList<AccountNote>> ReadAsync(
        string groupId,
        IReadOnlyCollection<Guid> exceptAccountIds,
        int maximum,
        CancellationToken cancellationToken)
    {
        EnsureOwn(groupId);
        return caller.CallAsync(
            DirectoryCalls.ReadNotes, new UnconfirmedNotesRequest(exceptAccountIds, maximum), cancellationToken);
    }

    public Task ConfirmAsync(string groupId, IReadOnlyCollection<Guid> noteIds, CancellationToken cancellationToken)
    {
        EnsureOwn(groupId);
        return caller.CallAsync(DirectoryCalls.ConfirmNotes, noteIds, cancellationToken);
    }

    public Task<IReadOnlyCollection<Guid>> ReportAsync(
        string groupId,
        IReadOnlyCollection<PlayReport> reports,
        CancellationToken cancellationToken)
    {
        EnsureOwn(groupId);
        return caller.CallAsync(DirectoryCalls.ReportPlays, reports, cancellationToken);
    }

    public Task ReportAsync(string groupId, ShardGroupReport report, CancellationToken cancellationToken)
    {
        EnsureOwn(groupId);
        return caller.CallAsync(DirectoryCalls.ReportShards, report, cancellationToken);
    }

    public Task<LoginAnswer> CheckAsync(string tokenHash, CancellationToken cancellationToken)
    {
        return caller.CallAsync(DirectoryCalls.CheckLogin, tokenHash, cancellationToken);
    }

    private void EnsureOwn(string groupId)
    {
        if (!string.Equals(groupId, ownGroupId, StringComparison.Ordinal))
        {
            throw new ArgumentException($"This service calls the directory as {ownGroupId} and not as {groupId}.", nameof(groupId));
        }
    }
}
