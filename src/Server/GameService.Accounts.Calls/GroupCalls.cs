using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.Server.Common.Networking;

namespace Mmorpg.GameService.Accounts.Calls;

internal sealed record PrepareCharacterRequest(string? BodyModel, IReadOnlyList<CharacterLookChoice>? Choices);

internal sealed record DescribeCharacterRequest(Guid CharacterId, long HomeNumber);

internal sealed record IdPageRequest(Guid After, int Maximum);

internal sealed record MovedItemsRequest(ItemCopy? After, int Maximum);

// What the directory calls on a Shard Group. The contracts say what makes each repeat safe.
internal static class GroupCalls
{
    // Any group can answer these, so one that hangs is left in time to ask the next one before the
    // client gives up, after 10 seconds.
    private static readonly TimeSpan AnyGroupTimeLimit = TimeSpan.FromSeconds(4);

    // The next join of the player is a new order, so this one is never sent twice.
    public static readonly ServiceCall<JoinOrder, JoinAnswer> Join =
        Of<JoinOrder, JoinAnswer>(nameof(IGroupPlays), nameof(IGroupPlays.JoinAsync), RepeatRule.Never);

    public static readonly ServiceCall<IReadOnlyCollection<PlayAttempt>, IReadOnlyList<PlayReport>> Settle =
        Of<IReadOnlyCollection<PlayAttempt>, IReadOnlyList<PlayReport>>(
            nameof(IGroupPlays), nameof(IGroupPlays.SettleAsync), RepeatRule.Idempotent)
        with
        {
            TimeLimit = TimeSpan.FromSeconds(15)
        };

    public static readonly ServiceCall<PlayAttempt, Nothing> Disconnect =
        Of<PlayAttempt, Nothing>(nameof(IGroupPlays), nameof(IGroupPlays.DisconnectAsync), RepeatRule.Idempotent);

    public static readonly ServiceCall<IdPageRequest, IReadOnlyList<PlayReport>> ReadOpenPlays =
        Of<IdPageRequest, IReadOnlyList<PlayReport>>(
            nameof(IGroupPlays), nameof(IGroupPlays.ReadOpenAsync), RepeatRule.Read);

    public static readonly ServiceCall<IReadOnlyCollection<AccountNote>, Nothing> StoreNotes =
        Of<IReadOnlyCollection<AccountNote>, Nothing>(
            nameof(IGroupNotes), nameof(IGroupNotes.StoreAsync), RepeatRule.Idempotent);

    public static readonly ServiceCall<IdPageRequest, IReadOnlyList<AccountFacts>> ReadFacts =
        Of<IdPageRequest, IReadOnlyList<AccountFacts>>(
            nameof(IGroupNotes), nameof(IGroupNotes.ReadFactsAsync), RepeatRule.Read);

    public static readonly ServiceCall<Nothing, CharacterAppearanceCatalogResponse> ReadAppearances =
        Of<Nothing, CharacterAppearanceCatalogResponse>(
            nameof(IGroupCharacters), nameof(IGroupCharacters.ReadAppearancesAsync), RepeatRule.Read)
        with
        {
            TimeLimit = AnyGroupTimeLimit
        };

    public static readonly ServiceCall<PrepareCharacterRequest, NewCharacterAnswer> PrepareCharacter =
        Of<PrepareCharacterRequest, NewCharacterAnswer>(
            nameof(IGroupCharacters), nameof(IGroupCharacters.PrepareAsync), RepeatRule.Read)
        with
        {
            TimeLimit = AnyGroupTimeLimit
        };

    public static readonly ServiceCall<IReadOnlyCollection<Guid>, IReadOnlyList<CharacterPreview>> ReadPreviews =
        Of<IReadOnlyCollection<Guid>, IReadOnlyList<CharacterPreview>>(
            nameof(IGroupCharacters), nameof(IGroupCharacters.ReadPreviewsAsync), RepeatRule.Read);

    public static readonly ServiceCall<Nothing, IReadOnlyList<string>> ReadOnlineShards =
        Of<Nothing, IReadOnlyList<string>>(
            nameof(IGroupShards), nameof(IGroupShards.ReadOnlineIdsAsync), RepeatRule.Read);

    // The moves have their own id as the key of every change.
    public static readonly ServiceCall<DescribeCharacterRequest, PackageNeeds?> Describe =
        Of<DescribeCharacterRequest, PackageNeeds?>(
            nameof(IGroupMoves), nameof(IGroupMoves.DescribeAsync), RepeatRule.Read)
        with
        {
            MayAnswerNone = true
        };

    public static readonly ServiceCall<PackageNeeds, ErrorResponse?> Check =
        Of<PackageNeeds, ErrorResponse?>(nameof(IGroupMoves), nameof(IGroupMoves.CheckAsync), RepeatRule.Read)
        with
        {
            MayAnswerNone = true
        };

    public static readonly ServiceCall<SealOrder, SealAnswer> Seal =
        Of<SealOrder, SealAnswer>(nameof(IGroupMoves), nameof(IGroupMoves.SealAsync), RepeatRule.OperationId);

    public static readonly ServiceCall<SealOrder, SealAnswer> Cancel =
        Of<SealOrder, SealAnswer>(nameof(IGroupMoves), nameof(IGroupMoves.CancelAsync), RepeatRule.OperationId);

    public static readonly ServiceCall<CharacterArrival, ArrivalAnswer> Unpack =
        Of<CharacterArrival, ArrivalAnswer>(
            nameof(IGroupMoves), nameof(IGroupMoves.UnpackAsync), RepeatRule.OperationId);

    public static readonly ServiceCall<IReadOnlyCollection<Guid>, Nothing> ConfirmMoves =
        Of<IReadOnlyCollection<Guid>, Nothing>(
            nameof(IGroupMoves), nameof(IGroupMoves.ConfirmAsync), RepeatRule.Idempotent);

    public static readonly ServiceCall<IdPageRequest, IReadOnlyList<Guid>> ReadCharacterIds =
        Of<IdPageRequest, IReadOnlyList<Guid>>(
            nameof(IGroupMoves), nameof(IGroupMoves.ReadCharacterIdsAsync), RepeatRule.Read);

    public static readonly ServiceCall<IReadOnlyCollection<Guid>, IReadOnlyList<CharacterEvidence>> FindEvidence =
        Of<IReadOnlyCollection<Guid>, IReadOnlyList<CharacterEvidence>>(
            nameof(IGroupMoves), nameof(IGroupMoves.FindEvidenceAsync), RepeatRule.Read);

    public static readonly ServiceCall<SealOrder, ErrorResponse?> SetAsideCharacter =
        Of<SealOrder, ErrorResponse?>(
            nameof(IGroupMoves), nameof(IGroupMoves.SetAsideAsync), RepeatRule.OperationId)
        with
        {
            MayAnswerNone = true
        };

    public static readonly ServiceCall<MovedItemsRequest, IReadOnlyList<ItemCopy>> ReadMovedItems =
        Of<MovedItemsRequest, IReadOnlyList<ItemCopy>>(
            nameof(IGroupItems), nameof(IGroupItems.ReadMovedAsync), RepeatRule.Read);

    public static readonly ServiceCall<IReadOnlyCollection<Guid>, IReadOnlyList<ItemCopy>> FindItems =
        Of<IReadOnlyCollection<Guid>, IReadOnlyList<ItemCopy>>(
            nameof(IGroupItems), nameof(IGroupItems.FindAsync), RepeatRule.Read);

    // Each item is a transaction of its own, and only the opening check waits for them.
    public static readonly ServiceCall<IReadOnlyCollection<ItemCopy>, int> SetAsideItems =
        Of<IReadOnlyCollection<ItemCopy>, int>(
            nameof(IGroupItems), nameof(IGroupItems.SetAsideOlderAsync), RepeatRule.Idempotent)
        with
        {
            TimeLimit = TimeSpan.FromMinutes(1)
        };

    public static readonly ServiceCall<IReadOnlyCollection<Guid>, IReadOnlyList<PackageContents>> ReadPackages =
        Of<IReadOnlyCollection<Guid>, IReadOnlyList<PackageContents>>(
            nameof(IGroupItems), nameof(IGroupItems.ReadPackagesAsync), RepeatRule.Read);

    private static ServiceCall<TRequest, TAnswer> Of<TRequest, TAnswer>(string contract, string method, RepeatRule rule)
    {
        return new ServiceCall<TRequest, TAnswer>(ServiceCalls.GroupRoot, contract, method, rule);
    }
}
