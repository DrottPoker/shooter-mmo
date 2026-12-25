using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// The Shard list of the directory, which every Shard Group reports its part of, as
// docs/GAME_SERVICE_MODULES.md describes under The Shard List.
public sealed class ShardReportIntegrationTests
{
    // Shards are in the order of their groups, each with the address that the directory has for its
    // group. An id that both groups have is the first one's, where a join also goes. A group that
    // stopped reporting is offline, and the others are as they were.
    [PostgresIntegrationFact]
    public async Task ASilentGroupIsOfflineAndTheOthersAreNot()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("counted");
        var character = await game.CreateCharacterAsync(account, game.First, "Counted");
        await game.EnterAsync(account, game.First, character);
        await game.First.Context.ReportShardsAsync();
        await AddFirstShardToSecondAsync(game);

        Assert.Equal(
            [
                ("first-shard-1", true, 1, "http://127.0.0.1/groups/group-1"),
                ("second-shard-1", true, 0, "http://127.0.0.1/groups/group-2")
            ],
            await ListAsync(game));

        await AgeReportAsync(game, game.First, seconds: 16);
        Assert.Equal(
            [
                ("first-shard-1", false, 0, "http://127.0.0.1/groups/group-1"),
                ("second-shard-1", true, 0, "http://127.0.0.1/groups/group-2")
            ],
            await ListAsync(game));

        // A silent group still has its Shards, so its players are not told that there is no such one.
        game.First.FromDirectory.Fault = LineFault.LosesTheRequest;
        var silent = await game.JoinAsync(account, game.First, character);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, silent.StatusCode);

        await game.First.Context.ReportShardsAsync();
        Assert.True((await ListAsync(game))[0].IsOnline);
    }

    [PostgresIntegrationFact]
    public async Task ATicketNamesTheAddressOfItsGroup()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("address");
        var character = await game.CreateCharacterAsync(account, game.Second, "Address");

        var ticket = await game.JoinAsync(account, game.Second, character);
        Assert.Equal("http://127.0.0.1/groups/group-2", ticket.Value!.Shard.GameServiceAddress);

        await game.Directory.ExecuteAsync($"delete from shard_group_reports where group_id = '{game.Second.Id}';");
        var unknown = await game.JoinAsync(account, game.Second, character);
        Assert.Equal(StatusCodes.Status404NotFound, unknown.StatusCode);
    }

    // What the alerts of the groups read. Both groups have first-shard-1.
    [PostgresIntegrationFact]
    public async Task TheDirectorySeesWhichGroupIsSilentAndWhichShardIsDisputed()
    {
        await using var game = await SplitGameService.CreateAsync();
        Assert.Equal(["group-1 True ", "group-2 True "], await StatesAsync(game));
        await AddFirstShardToSecondAsync(game);
        Assert.Equal(["group-1 True ", "group-2 True first-shard-1"], await StatesAsync(game));

        await AgeReportAsync(game, game.First, seconds: 16);
        await game.Directory.ExecuteAsync("delete from shard_group_reports where group_id = 'group-2';");
        Assert.Equal(["group-1 False ", "group-2 False "], await StatesAsync(game));
    }

    [PostgresIntegrationFact]
    public async Task ADisputedShardIsLoggedOnceForAsLongAsItLasts()
    {
        await using var game = await SplitGameService.CreateAsync();
        var log = new CollectingLogger<ShardGroupMetricsReporterService>();
        using var reporter = ActivatorUtilities.CreateInstance<ShardGroupMetricsReporterService>(game.Directory.Services, log);

        await AddFirstShardToSecondAsync(game);
        await reporter.RefreshAsync(CancellationToken.None);
        await reporter.RefreshAsync(CancellationToken.None);

        var line = Assert.Single(log.Lines);
        Assert.Contains("group-2", line, StringComparison.Ordinal);
        Assert.Contains("first-shard-1", line, StringComparison.Ordinal);
    }

    // As when the settings of two groups name the same Shard.
    private static async Task AddFirstShardToSecondAsync(SplitGameService game)
    {
        await game.Second.Context.AddShardAsync(game.First.ShardId);
        await game.Second.Context.ReportShardsAsync();
    }

    private static async Task<string[]> StatesAsync(SplitGameService game)
    {
        var states = await game.Directory.Services.GetRequiredService<ShardGroupReports>().ReadStatesAsync(CancellationToken.None);
        return [.. states.Select(state => $"{state.GroupId} {state.IsAnswering} {string.Join(",", state.DisputedShardIds)}")];
    }

    private static async Task<(string Id, bool IsOnline, int ActivePlayers, string? Address)[]> ListAsync(SplitGameService game)
    {
        var shards = await game.Directory.Services.GetRequiredService<ShardGroupReports>().ListAsync(CancellationToken.None);
        return [.. shards.Select(shard => (shard.Id, shard.IsOnline, shard.ActivePlayers, shard.GameServiceAddress))];
    }

    private static Task AgeReportAsync(SplitGameService game, SplitShardGroup group, int seconds)
    {
        return game.Directory.ExecuteAsync(
            $"update shard_group_reports set reported_at = reported_at - interval '{seconds} seconds' where group_id = '{group.Id}';");
    }

    private sealed class CollectingLogger<T> : ILogger<T>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Lines.Add(formatter(state, exception));
        }
    }
}
