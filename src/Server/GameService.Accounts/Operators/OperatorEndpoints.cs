using Mmorpg.GameService.Accounts.Opening;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Platform.Security;

namespace Mmorpg.GameService.Accounts.Operators;

// What the control panel's server asks the directory for an operator: which players there are, and
// what may be done to an account. The characters themselves belong to their Shard Groups.
internal static class OperatorEndpoints
{
    public static void MapOperatorEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(OperatorAuthentication.RoutePrefix + "/players")
            .RequireAuthorization(OperatorAuthentication.Policy)
            .WithMetadata(new SensitiveResponseAttribute());
        group.AddEndpointFilter(async (context, next) =>
        {
            await context.HttpContext.RequestServices.GetRequiredService<ClosedDatabases>()
                .EnsureDirectoryOpenAsync(context.HttpContext.RequestAborted);
            return await next(context);
        });

        group.MapGet("", async (
            PlayerSearch search, string? text, bool? online, bool? banned, Guid? after, int? limit, CancellationToken ct) =>
            text is { Length: > PlayerSearch.MaximumTextLength } || limit is < 1 or > PlayerSearch.MaximumLimit
                ? ServiceResult<PlayerPage>.BadRequest("invalid_player_search", "The search is invalid.").ToHttpResult()
                : Results.Ok(await search.FindAsync(
                    new PlayerSearchFilter(text, online == true, banned == true, after, limit ?? 50), ct)));
        group.MapGet("/totals", async (PlayerSearch search, CancellationToken ct) =>
            Results.Ok(await search.CountAsync(ct)));
        group.MapGet("/{accountId:guid}", async (Guid accountId, PlayerSearch search, CancellationToken ct) =>
            (await search.ReadAsync(accountId, ct) is { } player
                ? ServiceResult<PlayerDetail>.Ok(player)
                : ServiceResult<PlayerDetail>.NotFound("account_not_found", "Account was not found.")).ToHttpResult());

        foreach (var action in Enum.GetValues<AccountAction>())
        {
            group.MapPost("/{accountId:guid}/" + action.ToString().ToLowerInvariant(), async (
                Guid accountId, AccountActionRequest request, AccountModeration moderation, CancellationToken ct) =>
            {
                var result = await moderation.ExecuteAsync(accountId, action, request, ct);
                return result.Succeeded ? Results.NoContent() : result.ToHttpResult();
            });
        }
    }
}
