using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Mmorpg.GameService.Accounts.Calls;

// The secrets that this service accepts, by the id of the Shard Group. The directory has one per
// group and a group has only its own, so a call that reaches the wrong group is refused there, and
// one leaked secret names one group. Ids are compared with their case.
internal sealed class ShardGroupSecrets(IEnumerable<KeyValuePair<string, string>> secrets)
{
    private readonly Dictionary<string, byte[]> hashes = secrets.ToDictionary(
        entry => entry.Key,
        entry => Hash(entry.Value),
        StringComparer.Ordinal);

    public bool Accepts(string groupId, string secret)
    {
        return hashes.TryGetValue(groupId, out var expected)
            && CryptographicOperations.FixedTimeEquals(expected, Hash(secret));
    }

    private static byte[] Hash(string secret)
    {
        return SHA256.HashData(Encoding.UTF8.GetBytes(secret));
    }
}

// Knows a call between the directory and a Shard Group by the group's id and secret, in both
// directions. The id in the claims is the only one that a call can speak for.
internal sealed class ShardGroupAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    ShardGroupSecrets secrets)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string Policy = "ShardGroup";
    public const string GroupIdHeader = "X-Shard-Group-ID";
    public const string SecretHeader = "X-Shard-Group-Secret";
    public const string InvalidCredentialsCode = "invalid_service_credentials";

    private const string GroupIdClaim = "shard_group_id";

    public static string GroupIdOf(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return principal.FindFirstValue(GroupIdClaim)
            ?? throw new InvalidOperationException("The authenticated service has no Shard Group id claim.");
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var groupId = Request.Headers[GroupIdHeader].ToString();
        var secret = Request.Headers[SecretHeader].ToString();
        if (groupId.Length == 0 || secret.Length == 0)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (!secrets.Accepts(groupId, secret))
        {
            return Task.FromResult(AuthenticateResult.Fail("Shard Group credentials are invalid."));
        }

        var identity = new ClaimsIdentity([new Claim(GroupIdClaim, groupId)], Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        return Results.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Unauthorized",
                detail: "Valid Shard Group credentials are required.",
                extensions: new Dictionary<string, object?> { ["code"] = InvalidCredentialsCode })
            .ExecuteAsync(Context);
    }
}
