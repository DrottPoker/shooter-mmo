using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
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
        [nameof(GameServiceClient.CarryOutOperatorOrderAsync)] = RepeatRule.OperationId,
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

    // The first process still holds the operation when the second one gives up waiting for it, and
    // may commit it afterwards. So the rollback of the second one is no answer, and the caller asks
    // again with the same operation id. Without a repeat a rollback is what it says.
    [Theory]
    [InlineData(true, "auth_service_timeout", true)]
    [InlineData(false, "item_transaction_timeout", false)]
    public async Task ARollbackAfterARepeatLeavesTheOutcomeOpen(bool cutOff, string code, bool mayHaveCommitted)
    {
        using var pool = new ServiceEndpointPool(
            "GameService",
            [new Uri("http://first.test"), new Uri("http://second.test")],
            NullLogger<ServiceEndpointPool>.Instance,
            probeHandler: new Answers(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var calls = 0;
        using var http = new HttpClient(new ServiceEndpointHandler(pool)
        {
            InnerHandler = new Answers(_ => cutOff && ++calls == 1
                ? throw new HttpRequestException(HttpRequestError.ResponseEnded, "The process went silent.")
                : new HttpResponseMessage(HttpStatusCode.Conflict)
                {
                    Content = JsonContent.Create(new { code = "item_transaction_timeout", detail = "Try again." })
                })
        })
        {
            BaseAddress = new Uri("http://first.test")
        };

        var result = await new GameServiceClient(http).ConsumeAmmunitionAsync(
            Guid.NewGuid(),
            new SimulationAmmunitionConsumptionRequest(
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "worker-1", "runtime-1", "local-shard-1", "token", 12, Guid.NewGuid(), 3, 1),
            TestContext.Current.CancellationToken);

        Assert.Equal(code, result.Error?.Code);
        Assert.Equal(mayHaveCommitted, GameServiceOutcome.MayHaveCommitted(result.Error!.Code, result.StatusCode));
        Assert.Equal(cutOff ? 1 : 0, pool.CallsRepeated);
    }

    private sealed class Answers(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(answer(request));
        }
    }

    // A public method and the first rule it names, before the next public method starts.
    [GeneratedRegex(@"\n    public (?:(?!\n    public )[\s\S])*?\b(?<method>\w+Async)\((?:(?!\n    public )[\s\S])*?RepeatRule\.(?<rule>\w+)[,)]")]
    private static partial Regex MethodWithRule();
}
