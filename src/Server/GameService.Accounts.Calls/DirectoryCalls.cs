using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.Server.Common.Networking;

namespace Mmorpg.GameService.Accounts.Calls;

internal sealed record UnconfirmedNotesRequest(IReadOnlyCollection<Guid> ExceptAccountIds, int Maximum);

// What a Shard Group calls on the directory. No request names the group: the directory knows it
// from the credentials of the call.
internal static class DirectoryCalls
{
    public static readonly ServiceCall<IReadOnlyCollection<Guid>, IReadOnlyList<AccountFacts>> ReadFacts =
        Of<IReadOnlyCollection<Guid>, IReadOnlyList<AccountFacts>>(
            nameof(IAccountDirectory), nameof(IAccountDirectory.ReadFactsAsync), RepeatRule.Read);

    public static readonly ServiceCall<IReadOnlyCollection<Guid>, IReadOnlyDictionary<Guid, string>> ReadUsernames =
        Of<IReadOnlyCollection<Guid>, IReadOnlyDictionary<Guid, string>>(
            nameof(IAccountDirectory), nameof(IAccountDirectory.ReadUsernamesAsync), RepeatRule.Read);

    public static readonly ServiceCall<IReadOnlyCollection<PlayingLogin>, IReadOnlyList<PlayingLoginAnswer>>
        ReportPlayingLogins = Of<IReadOnlyCollection<PlayingLogin>, IReadOnlyList<PlayingLoginAnswer>>(
            nameof(IAccountDirectory), nameof(IAccountDirectory.ReportPlayingLoginsAsync), RepeatRule.Idempotent)
        with
        {
            // A worker waits for the comparison that asks this, 5 seconds by default. The group must
            // have given up on the directory by then, so it still compares with what it knows itself.
            TimeLimit = TimeSpan.FromSeconds(4)
        };

    public static readonly ServiceCall<IReadOnlyCollection<RegisteredCharacter>, Nothing> RegisterCharacters =
        Of<IReadOnlyCollection<RegisteredCharacter>, Nothing>(
            nameof(IAccountDirectory), nameof(IAccountDirectory.RegisterCharactersAsync), RepeatRule.Idempotent);

    public static readonly ServiceCall<Nothing, IReadOnlyList<CharacterLook>> ReadLooksWithoutHome =
        Of<Nothing, IReadOnlyList<CharacterLook>>(
            nameof(IAccountDirectory), nameof(IAccountDirectory.ReadLooksWithoutHomeAsync), RepeatRule.Read);

    public static readonly ServiceCall<IReadOnlyCollection<CharacterPreview>, Nothing> ReportPreviews =
        Of<IReadOnlyCollection<CharacterPreview>, Nothing>(
            nameof(IAccountDirectory), nameof(IAccountDirectory.ReportPreviewsAsync), RepeatRule.Idempotent);

    public static readonly ServiceCall<string, LoginAnswer> CheckLogin =
        Of<string, LoginAnswer>(
            nameof(IAccountLogins), nameof(IAccountLogins.CheckAsync), RepeatRule.Idempotent);

    public static readonly ServiceCall<ShardGroupReport, Nothing> ReportShards =
        Of<ShardGroupReport, Nothing>(
            nameof(IDirectoryShards), nameof(IDirectoryShards.ReportAsync), RepeatRule.Idempotent);

    public static readonly ServiceCall<UnconfirmedNotesRequest, IReadOnlyList<AccountNote>> ReadNotes =
        Of<UnconfirmedNotesRequest, IReadOnlyList<AccountNote>>(
            nameof(IDirectoryNotes), nameof(IDirectoryNotes.ReadAsync), RepeatRule.Read);

    public static readonly ServiceCall<IReadOnlyCollection<Guid>, Nothing> ConfirmNotes =
        Of<IReadOnlyCollection<Guid>, Nothing>(
            nameof(IDirectoryNotes), nameof(IDirectoryNotes.ConfirmAsync), RepeatRule.Idempotent);

    public static readonly ServiceCall<IReadOnlyCollection<PlayReport>, IReadOnlyCollection<Guid>> ReportPlays =
        Of<IReadOnlyCollection<PlayReport>, IReadOnlyCollection<Guid>>(
            nameof(IDirectoryPlays), nameof(IDirectoryPlays.ReportAsync), RepeatRule.Idempotent)
        with
        {
            TimeLimit = TimeSpan.FromSeconds(15)
        };

    private static ServiceCall<TRequest, TAnswer> Of<TRequest, TAnswer>(string contract, string method, RepeatRule rule)
    {
        return new ServiceCall<TRequest, TAnswer>(ServiceCalls.DirectoryRoot, contract, method, rule);
    }
}
