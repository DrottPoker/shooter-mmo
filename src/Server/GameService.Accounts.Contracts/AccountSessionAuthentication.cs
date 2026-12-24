using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;

namespace Mmorpg.GameService.Accounts.Contracts;

// How the directory and a group read the login of a client's request and answer it, so a client
// sees no difference between them.
public static class AccountSessionAuthentication
{
    private const string NoTokenMessage = "A valid bearer session token is required.";

    public static string? ReadToken(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        const string prefix = "Bearer ";
        var header = request.Headers.Authorization.ToString();
        if (!header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var token = header[prefix.Length..].Trim();
        return token.Length == 0 ? null : token;
    }

    // A group does not know the username.
    public static AuthenticateResult Accept(string scheme, ActiveLogin login, string? username = null)
    {
        ArgumentNullException.ThrowIfNull(login);
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, login.AccountId.ToString()),
            new(AuthenticationConstants.AccountIdClaim, login.AccountId.ToString()),
            new(AuthenticationConstants.SessionIdClaim, login.AccountSessionId.ToString())
        };
        if (username is not null)
        {
            claims.Add(new Claim(ClaimTypes.Name, username));
        }

        return AuthenticateResult.Success(new AuthenticationTicket(
            new ClaimsPrincipal(new ClaimsIdentity(claims, scheme)), scheme));
    }

    // Without a code the request had no token.
    public static Task RefuseAsync(HttpContext context, string? errorCode)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Results.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Unauthorized",
                detail: errorCode switch
                {
                    null => NoTokenMessage,
                    AccountSessionErrorCode.SessionReplaced => AccountSessionErrorCode.SessionReplacedMessage,
                    _ => AccountSessionErrorCode.InvalidTokenMessage
                },
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = errorCode ?? AccountSessionErrorCode.InvalidToken
                })
            .ExecuteAsync(context);
    }
}
