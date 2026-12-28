using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Mmorpg.GameService.Platform.Security;

// Who runs the game, as the control panel's server acts for them. One key opens the operator routes
// of the directory and of every Shard Group, and nothing else opens them: no player session, no
// worker, and no other service. The routes are off while no key is configured.
public static class OperatorAuthentication
{
    public const string Policy = "Operator";

    public const string KeySetting = "Operator:ServiceKey";

    // Below /internal, which the reverse proxy of a deployment never forwards.
    public const string RoutePrefix = "/internal/operator";

    public static IServiceCollection AddOperatorAuthentication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(service => service.ServiceType == typeof(OperatorKey)))
        {
            return services;
        }

        services.AddSingleton(provider => new OperatorKey(
            provider.GetRequiredService<IConfiguration>()[KeySetting],
            provider.GetRequiredService<IHostEnvironment>().IsDevelopment(),
            TimeProvider.System,
            Directory.GetCurrentDirectory(),
            AppContext.BaseDirectory));
        services
            .AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, OperatorAuthenticationHandler>(Policy, _ => { });
        services.AddAuthorization(options => options.AddPolicy(Policy, policy =>
        {
            policy.AddAuthenticationSchemes(Policy);
            policy.RequireAuthenticatedUser();
        }));
        return services;
    }

    // A key that is set must be a real one. Without one the operator routes are off, which is a
    // valid choice everywhere.
    public static void ValidateKey(IConfiguration configuration, bool isDevelopment, ICollection<string> errors)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!string.IsNullOrEmpty(configuration[KeySetting]))
        {
            ServiceSecretSetting.Validate(KeySetting, configuration[KeySetting], isDevelopment, errors);
        }
    }
}

public sealed class OperatorKey(string? configured, bool development, TimeProvider clock, params string[] searchRoots)
    : ServiceKey(OperatorAuthentication.KeySetting, configured, development, clock, searchRoots);

internal sealed class OperatorAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    OperatorKey key)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (key.Get() is not { } secret
            || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(Request.Headers.Authorization.ToString()),
                Encoding.UTF8.GetBytes($"{OperatorAuthentication.Policy} {secret}")))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var principal = new ClaimsPrincipal(new ClaimsIdentity(OperatorAuthentication.Policy));
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(principal, OperatorAuthentication.Policy)));
    }
}
