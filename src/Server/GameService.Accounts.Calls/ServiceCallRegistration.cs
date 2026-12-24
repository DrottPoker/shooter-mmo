using Microsoft.AspNetCore.Authentication;

namespace Mmorpg.GameService.Accounts.Calls;

internal static class ServiceCallRegistration
{
    // Lets this service answer calls that carry one of the secrets.
    public static IServiceCollection AddShardGroupAuthentication(
        this IServiceCollection services,
        ShardGroupSecrets secrets)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        services.AddSingleton(secrets);
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, ShardGroupAuthentication>(ShardGroupAuthentication.Policy, null);
        services.AddAuthorizationBuilder()
            .AddPolicy(ShardGroupAuthentication.Policy, policy => policy
                .AddAuthenticationSchemes(ShardGroupAuthentication.Policy)
                .RequireAuthenticatedUser());
        return services;
    }
}
