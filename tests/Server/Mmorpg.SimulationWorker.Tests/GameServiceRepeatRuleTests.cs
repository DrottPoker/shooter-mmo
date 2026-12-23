using System.Reflection;
using System.Text.RegularExpressions;
using Mmorpg.Server.Common.Networking;
using Mmorpg.SimulationWorker.GameServiceApi;

namespace Mmorpg.SimulationWorker.Tests;

// Which of the worker's calls may be sent once more to another GameService process when the first
// one was cut off, with why it is safe. A new call fails here until someone has decided it.
public sealed partial class GameServiceRepeatRuleTests
{
    // Reads change nothing. An operation id makes the item transaction kernel answer a repeat with
    // what it committed. An idempotent call sets a state, and the second one finds it set. A join
    // ticket works once, and the answer to it carries the session's only token.
    private static readonly Dictionary<string, RepeatRule> Expected = new(StringComparer.Ordinal)
    {
        [nameof(GameServiceClient.HeartbeatSimulationWorkerAsync)] = RepeatRule.Idempotent,
        [nameof(GameServiceClient.MarkSimulationWorkerOfflineAsync)] = RepeatRule.Idempotent,
        [nameof(GameServiceClient.CompareSimulationSessionsAsync)] = RepeatRule.Idempotent,
        [nameof(GameServiceClient.ChangeAppearanceAsync)] = RepeatRule.Idempotent,
        [nameof(GameServiceClient.ChangeAbilityBarAsync)] = RepeatRule.Idempotent,
        [nameof(GameServiceClient.ChangeActionBarAsync)] = RepeatRule.Idempotent,
        [nameof(GameServiceClient.ReleaseSimulationSessionAsync)] = RepeatRule.Idempotent,
        [nameof(GameServiceClient.CheckpointCharacterStatesAsync)] = RepeatRule.Idempotent,
        [nameof(GameServiceClient.CreatePersistentMobCorpseAsync)] = RepeatRule.OperationId,
        [nameof(GameServiceClient.GrantLiveMobLootAsync)] = RepeatRule.OperationId,
        [nameof(GameServiceClient.GrantLiveMobLootAllAsync)] = RepeatRule.OperationId,
        [nameof(GameServiceClient.MutateCorpseAsync)] = RepeatRule.OperationId,
        [nameof(GameServiceClient.ProcessPlayerDeathAsync)] = RepeatRule.OperationId,
        [nameof(GameServiceClient.ConsumeAmmunitionAsync)] = RepeatRule.OperationId,
        [nameof(GameServiceClient.MutateSimulationItemsAsync)] = RepeatRule.OperationId,
        [nameof(GameServiceClient.MutateSimulationQuestsAsync)] = RepeatRule.OperationId,
        [nameof(GameServiceClient.CheckReadinessAsync)] = RepeatRule.Read,
        [nameof(GameServiceClient.RestoreDurableCorpsesAsync)] = RepeatRule.Read,
        [nameof(GameServiceClient.ResolveQuestDropsAsync)] = RepeatRule.Read,
        [nameof(GameServiceClient.OpenCorpseAsync)] = RepeatRule.Read,
        [nameof(GameServiceClient.ReadSimulationQuestLogAsync)] = RepeatRule.Read,
        [nameof(GameServiceClient.ConsumeJoinTicketAsync)] = RepeatRule.Never
    };

    [Fact]
    public void EveryCallHasTheRuleThatWasDecidedForIt()
    {
        var source = File.ReadAllText(Path.Combine(
            Mmorpg.Testing.RepositoryPaths.Root,
            "src", "Server", "SimulationWorker", "GameServiceApi", "GameServiceClient.cs"));
        var actual = MethodWithRule()
            .Matches(source)
            .ToDictionary(match => match.Groups["method"].Value, match => Enum.Parse<RepeatRule>(match.Groups["rule"].Value));

        Assert.Equal(Expected.OrderBy(entry => entry.Key), actual.OrderBy(entry => entry.Key));
        var calls = typeof(GameServiceClient)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.Name.EndsWith("Async", StringComparison.Ordinal))
            .Select(method => method.Name)
            .Distinct()
            .Order(StringComparer.Ordinal);
        Assert.Equal(calls, actual.Keys.Order(StringComparer.Ordinal));
    }

    // A public method and the first rule it names, before the next public method starts.
    [GeneratedRegex(@"\n    public (?:(?!\n    public )[\s\S])*?\b(?<method>\w+Async)\((?:(?!\n    public )[\s\S])*?RepeatRule\.(?<rule>\w+)[,)]")]
    private static partial Regex MethodWithRule();
}
