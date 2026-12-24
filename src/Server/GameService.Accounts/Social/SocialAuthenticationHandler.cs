using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Mmorpg.GameService.Accounts.Opening;

namespace Mmorpg.GameService.Accounts.Social;

internal sealed class SocialAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    SocialServiceKey serviceKey,
    ClosedDatabases databases)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string Policy = "SocialService";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (serviceKey.Get() is not { } secret
            || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(Request.Headers.Authorization.ToString()),
                Encoding.UTF8.GetBytes("Social " + secret)))
        {
            return AuthenticateResult.NoResult();
        }

        await databases.EnsureDirectoryOpenAsync(Context.RequestAborted);

        var principal = new ClaimsPrincipal(new ClaimsIdentity(Policy));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Policy));
    }
}
