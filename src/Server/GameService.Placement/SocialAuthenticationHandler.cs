using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Mmorpg.GameService.Placement;

internal sealed class SocialAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IConfiguration configuration)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string Policy = "SocialService";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (configuration["Social:ServiceKey"] is not { Length: >= 32 } secret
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
