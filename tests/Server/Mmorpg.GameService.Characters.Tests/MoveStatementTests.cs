using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Moves;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.GameService.Characters.Tests;

// What the steps of a move ask of a group's database, over the tables of every module.
public sealed class MoveStatementTests
{
    // A move costs the same however many characters and items the group has.
    [PostgresIntegrationFact]
    public async Task AMoveReadsNoWholeTableAndTakesFewRoundTrips()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var characterId = player.Character.Id;
        var recorder = new SqlTraceRecorder();
        using var loggers = SqlTraceRecorder.CreateLoggerFactory(recorder);
        await using var dataSource = new NpgsqlDataSourceBuilder(context.ConnectionString)
            .UseLoggerFactory(loggers)
            .ConfigureTracing(recorder.ConfigureTracing)
            .Build();
        IGroupMoves moves = ActivatorUtilities.CreateInstance<GroupMoves>(context.Services, dataSource);
        var lines = new List<string>();
        var roundTrips = new List<string>();

        var needs = await TraceAsync("describe", () => moves.DescribeAsync(characterId, 1, CancellationToken.None));
        Assert.Null(await TraceAsync("check", () => moves.CheckAsync(needs!, CancellationToken.None)));
        var order = new SealOrder(Guid.NewGuid(), characterId, 1, "group-2");
        var sealing = await TraceAsync("seal", () => moves.SealAsync(order, CancellationToken.None));
        Assert.Null(sealing.Refusal);
        await TraceAsync("cancel", () => moves.CancelAsync(order with { MoveId = Guid.NewGuid() }, CancellationToken.None));
        var arrival = new CharacterArrival(
            Guid.NewGuid(), characterId, player.Registration.AccountId, "Hero", "HERO", 3, sealing.Package!);
        Assert.Null((await TraceAsync("unpack", () => moves.UnpackAsync(arrival, CancellationToken.None))).Refusal);
        Assert.Null((await TraceAsync("unpack again", () => moves.UnpackAsync(arrival, CancellationToken.None))).Refusal);
        await TraceAsync("confirm", async () =>
        {
            await moves.ConfirmAsync([order.MoveId], CancellationToken.None);
            return true;
        });

        Assert.Equal(
            ["describe 3", "check 2", "seal 7", "cancel 3", "unpack 10", "unpack again 6", "confirm 1"],
            roundTrips);
        await StatementPlans.AssertReadNoWholeTableAsync(lines, onlyWithoutIndex: true);

        async Task<T> TraceAsync<T>(string step, Func<Task<T>> execute)
        {
            recorder.Start();
            var result = await execute();
            var trace = recorder.StopTrace();
            lines.AddRange(trace.Lines.Select(line => $"  {line}"));
            roundTrips.Add($"{step} {trace.RoundTrips}");
            return result;
        }
    }
}
