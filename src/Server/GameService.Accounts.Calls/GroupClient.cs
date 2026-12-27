using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Accounts.Calls;

// A Shard Group in another process, as the directory calls it.
public sealed class GroupClient(ServiceCaller caller)
    : IGroupPlays, IGroupNotes, IGroupCharacters, IGroupMoves, IGroupItems, IGroupShards
{
    public static Exception Unavailable(CallFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return failure.Cause is { } cause
            ? new ShardGroupUnavailableException(failure.Message, cause) { HasFailed = failure.HasFailed }
            : new ShardGroupUnavailableException(failure.Message) { HasFailed = failure.HasFailed };
    }

    public Task<JoinAnswer> JoinAsync(JoinOrder order, CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.Join, order, cancellationToken);
    }

    public Task<IReadOnlyList<PlayReport>> SettleAsync(
        IReadOnlyCollection<PlayAttempt> plays,
        CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.Settle, plays, cancellationToken);
    }

    public Task DisconnectAsync(PlayAttempt play, CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.Disconnect, play, cancellationToken);
    }

    public Task<IReadOnlyList<PlayReport>> ReadOpenAsync(
        Guid afterPlayId,
        int maximum,
        CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.ReadOpenPlays, new IdPageRequest(afterPlayId, maximum), cancellationToken);
    }

    public Task StoreAsync(IReadOnlyCollection<AccountNote> notes, CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.StoreNotes, notes, cancellationToken);
    }

    public Task<IReadOnlyList<AccountFacts>> ReadFactsAsync(
        Guid afterAccountId,
        int maximum,
        CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.ReadFacts, new IdPageRequest(afterAccountId, maximum), cancellationToken);
    }

    public Task<CharacterAppearanceCatalogResponse> ReadAppearancesAsync(CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.ReadAppearances, Nothing.Value, cancellationToken);
    }

    public Task<NewCharacterAnswer> PrepareAsync(
        string? bodyModel,
        IReadOnlyList<CharacterLookChoice>? choices,
        CancellationToken cancellationToken)
    {
        return caller.CallAsync(
            GroupCalls.PrepareCharacter, new PrepareCharacterRequest(bodyModel, choices), cancellationToken);
    }

    public Task<IReadOnlyList<CharacterPreview>> ReadPreviewsAsync(
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.ReadPreviews, characterIds, cancellationToken);
    }

    public Task<PackageNeeds?> DescribeAsync(Guid characterId, long homeNumber, CancellationToken cancellationToken)
    {
        return caller.CallAsync(
            GroupCalls.Describe, new DescribeCharacterRequest(characterId, homeNumber), cancellationToken);
    }

    public Task<ErrorResponse?> CheckAsync(PackageNeeds needs, CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.Check, needs, cancellationToken);
    }

    public Task<SealAnswer> SealAsync(SealOrder order, CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.Seal, order, cancellationToken);
    }

    public Task<SealAnswer> CancelAsync(SealOrder order, CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.Cancel, order, cancellationToken);
    }

    public Task<ArrivalAnswer> UnpackAsync(CharacterArrival arrival, CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.Unpack, arrival, cancellationToken);
    }

    public Task ConfirmAsync(IReadOnlyCollection<Guid> moveIds, CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.ConfirmMoves, moveIds, cancellationToken);
    }

    public Task<IReadOnlyList<Guid>> ReadCharacterIdsAsync(
        Guid afterCharacterId,
        int maximum,
        CancellationToken cancellationToken)
    {
        return caller.CallAsync(
            GroupCalls.ReadCharacterIds, new IdPageRequest(afterCharacterId, maximum), cancellationToken);
    }

    public Task<IReadOnlyList<CharacterEvidence>> FindEvidenceAsync(
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.FindEvidence, characterIds, cancellationToken);
    }

    public Task<ErrorResponse?> SetAsideAsync(SealOrder order, CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.SetAsideCharacter, order, cancellationToken);
    }

    public Task<IReadOnlyList<ItemCopy>> ReadMovedAsync(ItemCopy? after, int maximum, CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.ReadMovedItems, new MovedItemsRequest(after, maximum), cancellationToken);
    }

    public Task<IReadOnlyList<ItemCopy>> FindAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.FindItems, itemIds, cancellationToken);
    }

    public Task<int> SetAsideOlderAsync(IReadOnlyCollection<ItemCopy> items, CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.SetAsideItems, items, cancellationToken);
    }

    public Task<IReadOnlyList<PackageContents>> ReadPackagesAsync(
        IReadOnlyCollection<Guid> moveIds,
        CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.ReadPackages, moveIds, cancellationToken);
    }

    public Task<IReadOnlyList<string>> ReadOnlineIdsAsync(CancellationToken cancellationToken)
    {
        return caller.CallAsync(GroupCalls.ReadOnlineShards, Nothing.Value, cancellationToken);
    }
}
