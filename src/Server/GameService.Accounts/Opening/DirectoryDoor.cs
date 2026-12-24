using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Plays;

namespace Mmorpg.GameService.Accounts.Opening;

// What the groups reach of the directory. While its database is closed it answers no question of
// play, so a group never acts on what a directory says that may have forgotten something. The group
// asks again later, as when no answer comes.
internal sealed class DirectoryDoor(
    ClosedDatabases databases,
    AccountDirectory directory,
    AccountNotes notes,
    AccountPlays plays) : IAccountDirectory, IDirectoryNotes, IDirectoryPlays
{
    public async Task<IReadOnlyList<AccountFacts>> ReadFactsAsync(
        string groupId,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken)
    {
        await databases.EnsureDirectoryOpenAsync(cancellationToken);
        return await directory.ReadFactsAsync(groupId, accountIds, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> ReadUsernamesAsync(
        string groupId,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken)
    {
        await databases.EnsureDirectoryOpenAsync(cancellationToken);
        return await directory.ReadUsernamesAsync(groupId, accountIds, cancellationToken);
    }

    public async Task<IReadOnlyList<PlayingLoginAnswer>> ReportPlayingLoginsAsync(
        string groupId,
        IReadOnlyCollection<PlayingLogin> logins,
        CancellationToken cancellationToken)
    {
        await databases.EnsureDirectoryOpenAsync(cancellationToken);
        return await directory.ReportPlayingLoginsAsync(groupId, logins, cancellationToken);
    }

    // Asked by a process that starts with new appearance content. The opening check needs that
    // process, so the answer does not wait for it.
    public Task<IReadOnlyList<CharacterLook>> ReadLooksWithoutHomeAsync(CancellationToken cancellationToken)
    {
        return directory.ReadLooksWithoutHomeAsync(cancellationToken);
    }

    // This and the previews belong to the update from before the directory, which a directory that
    // came back has behind it.
    public async Task RegisterCharactersAsync(
        string groupId,
        IReadOnlyCollection<RegisteredCharacter> characters,
        CancellationToken cancellationToken)
    {
        await databases.EnsureDirectoryOpenAsync(cancellationToken);
        await directory.RegisterCharactersAsync(groupId, characters, cancellationToken);
    }

    public async Task ReportPreviewsAsync(
        string groupId,
        IReadOnlyCollection<CharacterPreview> previews,
        CancellationToken cancellationToken)
    {
        await databases.EnsureDirectoryOpenAsync(cancellationToken);
        await directory.ReportPreviewsAsync(groupId, previews, cancellationToken);
    }

    public async Task<IReadOnlyList<AccountNote>> ReadAsync(
        string groupId,
        IReadOnlyCollection<Guid> exceptAccountIds,
        int maximum,
        CancellationToken cancellationToken)
    {
        await databases.EnsureDirectoryOpenAsync(cancellationToken);
        return await notes.ReadAsync(groupId, exceptAccountIds, maximum, cancellationToken);
    }

    public async Task ConfirmAsync(
        string groupId,
        IReadOnlyCollection<Guid> noteIds,
        CancellationToken cancellationToken)
    {
        await databases.EnsureDirectoryOpenAsync(cancellationToken);
        await notes.ConfirmAsync(groupId, noteIds, cancellationToken);
    }

    public async Task<IReadOnlyCollection<Guid>> ReportAsync(
        string groupId,
        IReadOnlyCollection<PlayReport> reports,
        CancellationToken cancellationToken)
    {
        await databases.EnsureDirectoryOpenAsync(cancellationToken);
        return await plays.ReportAsync(groupId, reports, isAwaited: true, cancellationToken);
    }
}
