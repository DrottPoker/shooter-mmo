using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Accounts.Contracts;

// The two limits that AccountRateLimitPolicies names. Routes on both sides of the seam carry them,
// so the host registers them once for the whole process and no module does. Actions counts the
// requests per account and window of each route that creates work or state, Reads those of the
// routes that read, together.
public sealed record AccountRateLimits(FixedWindowRateLimit Actions, FixedWindowRateLimit Reads)
{
    public const string ActionsSection = "RateLimiting:AccountActions";
    public const string ReadsSection = "RateLimiting:AccountReads";
    public const int MaximumPermitLimit = 100_000;

    public static AccountRateLimits Default { get; } = new(
        new FixedWindowRateLimit(20, TimeSpan.FromSeconds(60)),
        new FixedWindowRateLimit(300, TimeSpan.FromSeconds(60)));

    public static AccountRateLimits Read(IConfiguration configuration, ICollection<string> errors)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(errors);

        return new AccountRateLimits(
            FixedWindowRateLimit.Read(configuration, ActionsSection, Default.Actions, MaximumPermitLimit, errors),
            FixedWindowRateLimit.Read(configuration, ReadsSection, Default.Reads, MaximumPermitLimit, errors));
    }
}

public static class AccountRateLimitServiceCollectionExtensions
{
    private const string RejectionDetail = "Too many requests for this account. Try again later.";

    // The account routes count per account, as docs/SERVICE_FEATURES.md describes under Rate Limits.
    public static IServiceCollection AddAccountRateLimits(this IServiceCollection services, AccountRateLimits limits)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(limits);

        return services.AddRateLimiter(rateLimiterOptions =>
        {
            rateLimiterOptions.AddPolicy(
                AccountRateLimitPolicies.Action,
                new FixedWindowRateLimitPolicy(
                    AccountRateLimitPolicies.Action,
                    limits.Actions,
                    context => $"{RouteOf(context)}:{AccountOf(context)}",
                    RejectionDetail));
            rateLimiterOptions.AddPolicy(
                AccountRateLimitPolicies.Read,
                new FixedWindowRateLimitPolicy(
                    AccountRateLimitPolicies.Read,
                    limits.Reads,
                    AccountOf,
                    RejectionDetail));
        });
    }

    // The limiter runs after authorization, so an account route always has its account. A
    // request without one would have been refused first; it counts by address all the same.
    private static string AccountOf(HttpContext context)
    {
        var accountId = context.User.FindFirst(AuthenticationConstants.AccountIdClaim)?.Value;
        return string.IsNullOrEmpty(accountId)
            ? "address:" + ClientAddress.PartitionKey(context)
            : "account:" + accountId;
    }

    private static string RouteOf(HttpContext context)
    {
        return context.GetEndpoint() is RouteEndpoint endpoint
            ? $"{context.Request.Method} {endpoint.RoutePattern.RawText}"
            : $"{context.Request.Method} {context.Request.Path}";
    }
}
