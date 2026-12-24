using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts.Contracts;

namespace Mmorpg.GameService.Testing;

// The group's steps of a move, for the tests of one group that need a character which has left it.
internal static class MovedCharacters
{
    // The character leaves for another group. Returns its package, which the group keeps.
    public static async Task<CharacterPackage> LeaveAsync(PostgresIntegrationTestContext context, IntegrationPlayer player)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(player);
        var homeNumber = await context.ExecuteScalarIntAsync(
            $"select home_number::integer from characters where id = '{player.Character.Id}';");
        var answer = await context.Services.GetRequiredService<IGroupMoves>().SealAsync(
            new SealOrder(Guid.NewGuid(), player.Character.Id, homeNumber, "group-2"), CancellationToken.None);
        return answer.Package
            ?? throw new InvalidOperationException($"The character was not sealed: {answer.Refusal?.Code}.");
    }

    // The character comes back with the package, as from another group that it was in meanwhile.
    public static async Task ComeBackAsync(
        PostgresIntegrationTestContext context,
        IntegrationPlayer player,
        CharacterPackage package)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(player);
        var homeNumber = await context.ExecuteScalarIntAsync(
            $"select home_number::integer + 2 from characters where id = '{player.Character.Id}';");
        var answer = await context.Services.GetRequiredService<IGroupMoves>().UnpackAsync(
            new CharacterArrival(
                Guid.NewGuid(),
                player.Character.Id,
                player.Registration.AccountId,
                player.Character.Name,
                player.Character.Name.ToUpperInvariant(),
                homeNumber,
                package),
            CancellationToken.None);
        if (answer.Refusal is { } refusal)
        {
            throw new InvalidOperationException($"The character did not come back: {refusal.Code}.");
        }
    }

    // The directory confirmed every package long ago, and retention has deleted them.
    public static async Task ForgetPackagesAsync(PostgresIntegrationTestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        await context.ExecuteAsync(
            """
            update character_departures set settled_at = now() - interval '1 year';
            update character_arrivals set arrived_at = now() - interval '1 year';
            """);
        await RetentionPasses.RunAsync(context, TimeSpan.FromDays(1), TimeSpan.FromDays(1));
    }
}
