using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.Server.Common.Contracts;

namespace Mmorpg.GameService.Accounts.Calls;

// The answering end of the calls. The routes are for the private network only: the proxy answers
// 404 for everything below /internal, and each call needs the credentials of a Shard Group.
internal static class ServiceCallEndpoints
{
    // Room for a character's package and for the login list of a full worker. The limit of the
    // public routes is far lower.
    public const long MaximumRequestBytes = 8 * 1024 * 1024;

    public static void MapGroupCalls(this IEndpointRouteBuilder endpoints)
    {
        Map<IGroupPlays, JoinOrder, JoinAnswer>(endpoints, GroupCalls.Join,
            (plays, _, order, ct) => plays.JoinAsync(order, ct));
        Map<IGroupPlays, IReadOnlyCollection<PlayAttempt>, IReadOnlyList<PlayReport>>(endpoints, GroupCalls.Settle,
            (plays, _, asked, ct) => plays.SettleAsync(asked, ct));
        Map<IGroupPlays, PlayAttempt, Nothing>(endpoints, GroupCalls.Disconnect,
            (plays, _, play, ct) => Done(plays.DisconnectAsync(play, ct)));
        Map<IGroupPlays, IdPageRequest, IReadOnlyList<PlayReport>>(endpoints, GroupCalls.ReadOpenPlays,
            (plays, _, page, ct) => plays.ReadOpenAsync(page.After, page.Maximum, ct));

        Map<IGroupNotes, IReadOnlyCollection<AccountNote>, Nothing>(endpoints, GroupCalls.StoreNotes,
            (notes, _, sent, ct) => Done(notes.StoreAsync(sent, ct)));
        Map<IGroupNotes, IdPageRequest, IReadOnlyList<AccountFacts>>(endpoints, GroupCalls.ReadFacts,
            (notes, _, page, ct) => notes.ReadFactsAsync(page.After, page.Maximum, ct));

        Map<IGroupCharacters, Nothing, CharacterAppearanceCatalogResponse>(endpoints, GroupCalls.ReadAppearances,
            (characters, _, _, ct) => characters.ReadAppearancesAsync(ct));
        Map<IGroupCharacters, PrepareCharacterRequest, NewCharacterAnswer>(endpoints, GroupCalls.PrepareCharacter,
            (characters, _, look, ct) => characters.PrepareAsync(look.BodyModel, look.Choices, ct));
        Map<IGroupCharacters, IReadOnlyCollection<Guid>, IReadOnlyList<CharacterPreview>>(endpoints, GroupCalls.ReadPreviews,
            (characters, _, ids, ct) => characters.ReadPreviewsAsync(ids, ct));

        Map<IGroupShards, Nothing, IReadOnlyList<string>>(endpoints, GroupCalls.ReadOnlineShards,
            (shards, _, _, ct) => shards.ReadOnlineIdsAsync(ct));

        Map<IGroupMoves, DescribeCharacterRequest, PackageNeeds?>(endpoints, GroupCalls.Describe,
            (moves, _, asked, ct) => moves.DescribeAsync(asked.CharacterId, asked.HomeNumber, ct));
        Map<IGroupMoves, PackageNeeds, ErrorResponse?>(endpoints, GroupCalls.Check,
            (moves, _, needs, ct) => moves.CheckAsync(needs, ct));
        Map<IGroupMoves, SealOrder, SealAnswer>(endpoints, GroupCalls.Seal,
            (moves, _, order, ct) => moves.SealAsync(order, ct));
        Map<IGroupMoves, SealOrder, SealAnswer>(endpoints, GroupCalls.Cancel,
            (moves, _, order, ct) => moves.CancelAsync(order, ct));
        Map<IGroupMoves, CharacterArrival, ArrivalAnswer>(endpoints, GroupCalls.Unpack,
            (moves, _, arrival, ct) => moves.UnpackAsync(arrival, ct));
        Map<IGroupMoves, IReadOnlyCollection<Guid>, Nothing>(endpoints, GroupCalls.ConfirmMoves,
            (moves, _, ids, ct) => Done(moves.ConfirmAsync(ids, ct)));
        Map<IGroupMoves, IdPageRequest, IReadOnlyList<Guid>>(endpoints, GroupCalls.ReadCharacterIds,
            (moves, _, page, ct) => moves.ReadCharacterIdsAsync(page.After, page.Maximum, ct));
        Map<IGroupMoves, IReadOnlyCollection<Guid>, IReadOnlyList<CharacterEvidence>>(endpoints, GroupCalls.FindEvidence,
            (moves, _, ids, ct) => moves.FindEvidenceAsync(ids, ct));
        Map<IGroupMoves, SealOrder, ErrorResponse?>(endpoints, GroupCalls.SetAsideCharacter,
            (moves, _, order, ct) => moves.SetAsideAsync(order, ct));

        Map<IGroupItems, MovedItemsRequest, IReadOnlyList<ItemCopy>>(endpoints, GroupCalls.ReadMovedItems,
            (items, _, page, ct) => items.ReadMovedAsync(page.After, page.Maximum, ct));
        Map<IGroupItems, IReadOnlyCollection<Guid>, IReadOnlyList<ItemCopy>>(endpoints, GroupCalls.FindItems,
            (items, _, ids, ct) => items.FindAsync(ids, ct));
        Map<IGroupItems, IReadOnlyCollection<ItemCopy>, int>(endpoints, GroupCalls.SetAsideItems,
            (items, _, copies, ct) => items.SetAsideOlderAsync(copies, ct));
        Map<IGroupItems, IReadOnlyCollection<Guid>, IReadOnlyList<PackageContents>>(endpoints, GroupCalls.ReadPackages,
            (items, _, ids, ct) => items.ReadPackagesAsync(ids, ct));
    }

    public static void MapDirectoryCalls(this IEndpointRouteBuilder endpoints)
    {
        Map<IAccountDirectory, IReadOnlyCollection<Guid>, IReadOnlyList<AccountFacts>>(endpoints, DirectoryCalls.ReadFacts,
            (directory, groupId, ids, ct) => directory.ReadFactsAsync(groupId, ids, ct));
        Map<IAccountDirectory, IReadOnlyCollection<Guid>, IReadOnlyDictionary<Guid, string>>(endpoints, DirectoryCalls.ReadUsernames,
            (directory, groupId, ids, ct) => directory.ReadUsernamesAsync(groupId, ids, ct));
        Map<IAccountDirectory, IReadOnlyCollection<PlayingLogin>, IReadOnlyList<PlayingLoginAnswer>>(endpoints, DirectoryCalls.ReportPlayingLogins,
            (directory, groupId, logins, ct) => directory.ReportPlayingLoginsAsync(groupId, logins, ct));
        Map<IAccountDirectory, IReadOnlyCollection<RegisteredCharacter>, Nothing>(endpoints, DirectoryCalls.RegisterCharacters,
            (directory, groupId, characters, ct) => Done(directory.RegisterCharactersAsync(groupId, characters, ct)));
        Map<IAccountDirectory, Nothing, IReadOnlyList<CharacterLook>>(endpoints, DirectoryCalls.ReadLooksWithoutHome,
            (directory, _, _, ct) => directory.ReadLooksWithoutHomeAsync(ct));
        Map<IAccountDirectory, IReadOnlyCollection<CharacterPreview>, Nothing>(endpoints, DirectoryCalls.ReportPreviews,
            (directory, groupId, previews, ct) => Done(directory.ReportPreviewsAsync(groupId, previews, ct)));

        Map<IDirectoryNotes, UnconfirmedNotesRequest, IReadOnlyList<AccountNote>>(endpoints, DirectoryCalls.ReadNotes,
            (notes, groupId, asked, ct) => notes.ReadAsync(groupId, asked.ExceptAccountIds, asked.Maximum, ct));
        Map<IDirectoryNotes, IReadOnlyCollection<Guid>, Nothing>(endpoints, DirectoryCalls.ConfirmNotes,
            (notes, groupId, ids, ct) => Done(notes.ConfirmAsync(groupId, ids, ct)));

        Map<IDirectoryPlays, IReadOnlyCollection<PlayReport>, IReadOnlyCollection<Guid>>(endpoints, DirectoryCalls.ReportPlays,
            (plays, groupId, reports, ct) => plays.ReportAsync(groupId, reports, ct));

        Map<IDirectoryShards, ShardGroupReport, Nothing>(endpoints, DirectoryCalls.ReportShards,
            (shards, groupId, report, ct) => Done(shards.ReportAsync(groupId, report, ct)));

        Map<IAccountLogins, string, LoginAnswer>(endpoints, DirectoryCalls.CheckLogin,
            (logins, _, tokenHash, ct) => logins.CheckAsync(tokenHash, ct));
    }

    private static void Map<TService, TRequest, TAnswer>(
        IEndpointRouteBuilder endpoints,
        ServiceCall<TRequest, TAnswer> call,
        Func<TService, string, TRequest, CancellationToken, Task<TAnswer>> answer)
        where TService : class
    {
        endpoints.MapPost(call.Path, async (HttpContext context) =>
            {
                var version = context.Request.Headers[ServiceCalls.VersionHeader].ToString();
                if (version != ServiceCalls.Version.ToString(CultureInfo.InvariantCulture))
                {
                    return Refused(
                        StatusCodes.Status409Conflict,
                        ServiceContract.MismatchCode,
                        $"The call has contract version {(version.Length == 0 ? "none" : version)} and this service runs version {ServiceCalls.Version}. Update the older side.");
                }

                TRequest? request;
                try
                {
                    request = await context.Request.ReadFromJsonAsync<TRequest>(ServiceCalls.Json, context.RequestAborted);
                }
                catch (JsonException)
                {
                    request = default;
                }

                if (request is null)
                {
                    return Refused(StatusCodes.Status400BadRequest, "invalid_request", "The call has no body that fits it.");
                }

                var value = await answer(
                    context.RequestServices.GetRequiredService<TService>(),
                    ShardGroupAuthentication.GroupIdOf(context.User),
                    request,
                    context.RequestAborted);
                return Results.Json(new ServiceAnswer<TAnswer>(ServiceCalls.Version, value), ServiceCalls.Json);
            })
            .RequireAuthorization(ShardGroupAuthentication.Policy)
            .WithMetadata(new SensitiveResponseAttribute(), new RequestSizeLimitAttribute(MaximumRequestBytes));
    }

    private static IResult Refused(int statusCode, string code, string message)
    {
        return Results.Problem(
            statusCode: statusCode,
            detail: message,
            extensions: new Dictionary<string, object?> { ["code"] = code });
    }

    private static async Task<Nothing> Done(Task work)
    {
        await work;
        return Nothing.Value;
    }
}
