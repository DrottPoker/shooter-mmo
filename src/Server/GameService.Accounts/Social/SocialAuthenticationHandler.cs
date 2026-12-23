using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Mmorpg.GameService.Accounts.Social;

internal sealed class SocialAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    SocialServiceKey serviceKey)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string Policy = "SocialService";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (serviceKey.Get() is not { } secret
            || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(Request.Headers.Authorization.ToString()),
                Encoding.UTF8.GetBytes("Social " + secret)))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var principal = new ClaimsPrincipal(new ClaimsIdentity(Policy));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Policy)));
    }
}
