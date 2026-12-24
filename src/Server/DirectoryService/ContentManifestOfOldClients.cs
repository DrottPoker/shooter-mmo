using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.DirectoryService;

// The content is a Shard Group's, and a client asks the group for it. A client from before the
// directory had an address of its own asks here for the content manifest and reads only format 1.
// The empty manifest of format 2 makes it tell the player to update, which a 404 would not.
internal static class ContentManifestOfOldClients
{
    public static void MapContentManifestOfOldClients(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/content", (HttpContext context) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                return Results.Ok(new
                {
                    FormatVersion = 2,
                    ContentRevision = string.Empty,
                    AssetReleaseUrl = string.Empty,
                    Files = Array.Empty<object>()
                });
            })
            .RequireRateLimiting(PublicRateLimitPolicy.PolicyName);
    }
}
