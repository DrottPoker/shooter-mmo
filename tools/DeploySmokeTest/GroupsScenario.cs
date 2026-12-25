using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using Mmorpg.Tools.SimulationBotClient;

namespace Mmorpg.Tools.DeploySmokeTest;

// Two Shard Groups as players meet them: a character moves to the other group and back with
// everything that it has, the second group goes away and comes back while the first one plays on, its
// database goes back to a backup, and it is emptied and kept. The caller takes the Docker steps in
// between, when the test prints that it waits for one:
//
//   stop-group-2, start-group-2        GameService of the second group
//   back-up-group-2, restore-group-2   its database, and the opening check
//   empty-group-2, keep-group-2        the commands of the directory
public sealed class GroupsScenario(SmokeOptions options, StackApi api, SmokeReport report, TextWriter output)
{
    private const string PasswordAlphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    // A group that is silent for 15 seconds has no Shard online, and it reports every 5.
    private static readonly TimeSpan OfflineLimit = TimeSpan.FromSeconds(20);

    // What a player accepts between choosing a Shard and standing in the World.
    private static readonly TimeSpan JoinLimit = TimeSpan.FromSeconds(2);

    private readonly GroupSteps steps = new(
        options.StepsDirectory ?? throw new SmokeException("groups needs --steps-directory, where the caller says that it took a step."),
        output);

    private Uri? firstGroup;
    private Uri? secondGroup;

    private Uri FirstGroup => firstGroup ?? throw new SmokeException("The first group is not known.");

    private Uri SecondGroup => secondGroup ?? throw new SmokeException("The second group is not known.");

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var players = new List<GroupPlayer>();
        try
        {
            var isReady = await report.StepAsync("two groups", async () =>
            {
                firstGroup = await api.FindGroupAsync(options.ShardId, cancellationToken);
                secondGroup = await api.FindGroupAsync(options.SecondShardId, cancellationToken);
                report.Check(
                    "two groups",
                    firstGroup != secondGroup,
                    $"{options.ShardId} is at {firstGroup.AbsolutePath} and {options.SecondShardId} at {secondGroup.AbsolutePath}");
                foreach (var name in new[] { "Traveller", "Resident", "Neighbour" })
                {
                    players.Add(await CreateAsync(name, cancellationToken));
                }
            });
            if (!isReady)
            {
                return;
            }

            var (traveller, resident, neighbour) = (players[0], players[1], players[2]);
            _ = await report.StepAsync("moves", () => MoveThereAndBackAsync(traveller, cancellationToken))
                && await report.StepAsync("outage", () => LoseTheSecondGroupAsync(resident, neighbour, cancellationToken))
                && await report.StepAsync("restore", () => RestoreTheSecondGroupAsync(traveller, resident, cancellationToken))
                && await report.StepAsync("emptying", () => EmptyTheSecondGroupAsync(traveller, resident, cancellationToken));
        }
        finally
        {
            foreach (var player in players)
            {
                player.Dispose();
            }
        }
    }

    private async Task<GroupPlayer> CreateAsync(string kind, CancellationToken cancellationToken)
    {
        var account = await api.RegisterAsync(
            $"{kind}.{options.RunId}@example.test",
            $"{kind[..4].ToLowerInvariant()}{options.RunId}",
            RandomNumberGenerator.GetString(PasswordAlphabet, 24),
            cancellationToken);
        var character = await api.CreateCharacterAsync(account.SessionToken, $"{kind[..4]}{options.RunId}", cancellationToken);
        return new GroupPlayer(api, account, character);
    }

    private async Task MoveThereAndBackAsync(GroupPlayer traveller, CancellationToken cancellationToken)
    {
        var born = await traveller.JoinAsync(options.ShardId, cancellationToken);
        await traveller.TradeAsync(arrows: 10, potions: 3, cancellationToken);
        await traveller.ArrangeBarsAsync(cancellationToken);
        await traveller.WalkAsync(1.5f, 2f, cancellationToken);
        await traveller.LeaveAsync(cancellationToken);
        report.Check(
            "items and gold gained",
            CharacterState.ItemDifferences(born.State.Items, traveller.LeftWith!.Items).Count() > 3
                && born.State.Gold != traveller.LeftWith.Gold,
            $"{traveller.Name} traded with the vendor: {born.State.Gold} gold became {traveller.LeftWith.Gold}");

        await JoinWithEverythingAsync("move to the second group", traveller, options.SecondShardId, cancellationToken);
        await traveller.TradeAsync(arrows: 5, potions: 0, cancellationToken);
        await traveller.WalkAsync(-1.5f, 1f, cancellationToken);
        await traveller.LeaveAsync(cancellationToken);

        await JoinWithEverythingAsync("move back to the first group", traveller, options.ShardId, cancellationToken);
        await traveller.LeaveAsync(cancellationToken);
    }

    private async Task LoseTheSecondGroupAsync(
        GroupPlayer resident,
        GroupPlayer neighbour,
        CancellationToken cancellationToken)
    {
        await resident.JoinAsync(options.SecondShardId, cancellationToken);
        await resident.TradeAsync(arrows: 10, potions: 3, cancellationToken);
        await resident.LeaveAsync(cancellationToken);

        // A client asks for these before it joins, and the group that will be away answers no question.
        var firstVersions = await api.ReadJoinVersionsAsync(options.ShardId, cancellationToken);
        var secondVersions = await api.ReadJoinVersionsAsync(options.SecondShardId, cancellationToken);
        await resident.WaitForBodyAsync(cancellationToken);

        await neighbour.JoinAsync(options.ShardId, cancellationToken);
        using var stopWatching = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var watching = new UndisturbedWatch(
            neighbour.Bot!,
            async token => await neighbour.ReadItemsAsync(FirstGroup, token) is not null).RunAsync(stopWatching.Token);
        try
        {
            try
            {
                await LoseAsync(resident, firstVersions, secondVersions, cancellationToken);
            }
            finally
            {
                await steps.TakenAsync("start-group-2", cancellationToken);
            }

            report.Check(
                "second group back",
                await PollShardAsync(shard => shard is { IsOnline: true }, TimeSpan.FromSeconds(60), cancellationToken),
                $"{options.SecondShardId} is online again");
            await JoinWithEverythingAsync("play in the group that came back", resident, options.SecondShardId, cancellationToken);
            await resident.TradeAsync(arrows: 5, potions: 0, cancellationToken);
            await resident.LeaveAsync(cancellationToken);
        }
        finally
        {
            await stopWatching.CancelAsync();
        }

        var (isUndisturbed, detail) = await watching;
        report.Check("first group plays on", isUndisturbed, detail);
        await neighbour.LeaveAsync(cancellationToken);
    }

    // What a player meets while no process of the second group answers.
    private async Task LoseAsync(
        GroupPlayer resident,
        JoinVersions firstVersions,
        JoinVersions secondVersions,
        CancellationToken cancellationToken)
    {
        await steps.TakenAsync("stop-group-2", cancellationToken);
        var stopped = Stopwatch.GetTimestamp();
        var isOffline = await PollShardAsync(shard => shard is { IsOnline: false }, OfflineLimit, cancellationToken);
        report.Check(
            "second group offline",
            isOffline,
            $"{options.SecondShardId} is offline in the list {Stopwatch.GetElapsedTime(stopped).TotalSeconds:0.0} s after its GameService stopped");
        var first = (await api.ListShardsAsync(cancellationToken)).Single(shard => shard.Id == options.ShardId);
        report.Check("first group online", first.IsOnline, $"{first.Id} is online meanwhile");

        var listed = await api.ListCharactersAsync(resident.SessionToken, cancellationToken);
        report.Check(
            "character of the lost group listed",
            listed.Any(character => character.Id == resident.CharacterId && character.Level == resident.LeftWith!.Level),
            $"{resident.Name} lives in the group that is away and is listed with its level");

        // The Shard of the first group answers and keeps a place, and then nobody can fetch the
        // character. This one comes first: a join that the lost group did not answer stays open there.
        await CheckRefusalAsync(
            "join to the first group refused", resident, options.ShardId, firstVersions, "character_unavailable", cancellationToken);
        await CheckRefusalAsync(
            "join to the lost group refused", resident, options.SecondShardId, secondVersions, "shard_group_unavailable", cancellationToken);
    }

    private async Task RestoreTheSecondGroupAsync(
        GroupPlayer traveller,
        GroupPlayer resident,
        CancellationToken cancellationToken)
    {
        // It trades nothing in the second group before it leaves: a character whose old group remembers
        // other amounts of gold and stacks waits for support, as the opening check decides.
        await JoinWithEverythingAsync("move before the backup", traveller, options.SecondShardId, cancellationToken);
        await traveller.LeaveAsync(cancellationToken);
        await traveller.WaitForBodyAsync(cancellationToken);
        await resident.WaitForBodyAsync(cancellationToken);
        var residentInBackup = resident.LeftWith!;
        await steps.TakenAsync("back-up-group-2", cancellationToken);

        await JoinWithEverythingAsync("move after the backup", traveller, options.ShardId, cancellationToken);
        await traveller.TradeAsync(arrows: 7, potions: 0, cancellationToken);
        await traveller.LeaveAsync(cancellationToken);
        await resident.JoinAsync(options.SecondShardId, cancellationToken);
        await resident.TradeAsync(arrows: 3, potions: 0, cancellationToken);
        await resident.LeaveAsync(cancellationToken);
        await traveller.WaitForBodyAsync(cancellationToken);
        await resident.WaitForBodyAsync(cancellationToken);
        await steps.TakenAsync("restore-group-2", cancellationToken);

        await CheckItemsAsync("items of the character that had left", traveller, FirstGroup, SecondGroup, traveller.LeftWith!, cancellationToken);
        await CheckItemsAsync("items of the character that went back", resident, SecondGroup, FirstGroup, residentInBackup, cancellationToken);
        await JoinWithEverythingAsync("move into the restored group", traveller, options.SecondShardId, cancellationToken);
        await traveller.LeaveAsync(cancellationToken);
        await JoinWithEverythingAsync("play in the restored group", resident, options.SecondShardId, residentInBackup, cancellationToken);
        await resident.LeaveAsync(cancellationToken);
    }

    private async Task EmptyTheSecondGroupAsync(
        GroupPlayer traveller,
        GroupPlayer resident,
        CancellationToken cancellationToken)
    {
        var versions = await api.ReadJoinVersionsAsync(options.SecondShardId, cancellationToken);
        await traveller.WaitForBodyAsync(cancellationToken);
        await resident.WaitForBodyAsync(cancellationToken);
        await steps.TakenAsync("empty-group-2", cancellationToken);
        foreach (var player in new[] { traveller, resident })
        {
            await CheckItemsAsync($"items of {player.Name} after the emptying", player, FirstGroup, SecondGroup, player.LeftWith!, cancellationToken);
        }

        report.Check(
            "emptied group not listed",
            await PollShardAsync(shard => shard is null, OfflineLimit, cancellationToken),
            $"{options.SecondShardId} is not in the Shard list");
        await CheckRefusalAsync(
            "join to the emptied group refused", resident, options.SecondShardId, versions, "shard_not_found", cancellationToken);
        await JoinWithEverythingAsync("play after the emptying", traveller, options.ShardId, cancellationToken);
        await traveller.LeaveAsync(cancellationToken);

        await steps.TakenAsync("keep-group-2", cancellationToken);
        report.Check(
            "kept group listed",
            await PollShardAsync(shard => shard is { IsOnline: true }, OfflineLimit, cancellationToken),
            $"{options.SecondShardId} is in the Shard list again and online");
        await JoinWithEverythingAsync("move to the kept group", resident, options.SecondShardId, cancellationToken);
        await resident.LeaveAsync(cancellationToken);
        await resident.WaitForBodyAsync(cancellationToken);
    }

    private Task JoinWithEverythingAsync(
        string check, GroupPlayer player, string shardId, CancellationToken cancellationToken)
    {
        return JoinWithEverythingAsync(check, player, shardId, player.LeftWith!, cancellationToken);
    }

    private async Task JoinWithEverythingAsync(
        string check,
        GroupPlayer player,
        string shardId,
        CharacterState expected,
        CancellationToken cancellationToken)
    {
        var join = await player.JoinAsync(shardId, cancellationToken);
        var differences = expected.DifferencesTo(join.State);
        report.Check(
            check,
            differences.Count == 0,
            differences.Count == 0
                ? $"{player.Name} has the same {join.State.Items.Count} item values, {join.State.Gold} gold, level {join.State.Level},"
                    + $" bars and place {CharacterState.Text(join.State.Place)} on {shardId}"
                : $"{player.Name} on {shardId}: {string.Join("; ", differences.Take(5))}");
        report.Check(
            $"{check} time",
            join.InWorld < JoinLimit,
            $"the directory answered the join after {join.Answered.TotalMilliseconds:0} ms, and {player.Name} was in the World after {join.InWorld.TotalMilliseconds:0} ms");
    }

    // The character is in one group with everything it should have, and the other one does not have it.
    private async Task CheckItemsAsync(
        string check,
        GroupPlayer player,
        Uri home,
        Uri other,
        CharacterState expected,
        CancellationToken cancellationToken)
    {
        var items = await player.ReadItemsAsync(home, cancellationToken);
        var elsewhere = await player.ReadItemsAsync(other, cancellationToken);
        var differences = items is null
            ? [$"{home.AbsolutePath} does not have {player.Name}"]
            : CharacterState.ItemDifferences(expected.Items, items).Take(5).ToArray();
        report.Check(
            check,
            differences.Length == 0 && elsewhere is null,
            differences.Length > 0 ? string.Join("; ", differences)
                : elsewhere is not null ? $"{other.AbsolutePath} has {player.Name} too"
                : $"{player.Name} is only at {home.AbsolutePath}, with the same items and {expected.Gold} gold");
    }

    private async Task CheckRefusalAsync(
        string check,
        GroupPlayer player,
        string shardId,
        JoinVersions versions,
        string code,
        CancellationToken cancellationToken)
    {
        var response = await api.AskToJoinAsync(player.SessionToken, shardId, player.CharacterId, versions, cancellationToken);
        var expected = code == "shard_not_found" ? HttpStatusCode.NotFound : HttpStatusCode.ServiceUnavailable;
        report.Check(
            check,
            response.Status == expected && response.ProblemCode == code,
            $"{player.Name} joining {shardId} got {(int)response.Status} {response.ProblemCode}");
    }

    private async Task<bool> PollShardAsync(
        Func<ShardAnswer?, bool> condition,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        while (!condition((await api.ListShardsAsync(cancellationToken)).SingleOrDefault(shard => shard.Id == options.SecondShardId)))
        {
            if (Stopwatch.GetElapsedTime(started) > timeout)
            {
                return false;
            }

            await Task.Delay(500, cancellationToken);
        }

        return true;
    }
}
