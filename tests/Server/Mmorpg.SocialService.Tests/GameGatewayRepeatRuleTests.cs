using System.Net;
using System.Net.Http.Json;
using Mmorpg.Server.Common.Networking;
using Mmorpg.Server.Common.Social;

namespace Mmorpg.SocialService.Tests;

// Which of the questions to GameService may be asked once more of another process when the first
// one was cut off. A ticket works once, so a repeat would refuse a player who was let in.
public sealed class GameGatewayRepeatRuleTests
{
    [Fact]
    public async Task EveryCallHasTheRuleThatWasDecidedForIt()
    {
        var calls = new RecordingHandler();
        using var http = new HttpClient(calls) { BaseAddress = new Uri("http://game-service.test/internal/social/") };
        var game = new GameGateway(http);
        var cancellationToken = TestContext.Current.CancellationToken;

        await game.ConsumeAsync("ticket", cancellationToken);
        await game.LookupAsync("Name", cancellationToken);
        await game.ValidateAsync([Guid.NewGuid()], cancellationToken);
        await game.ChangesAsync([], cancellationToken);
        await game.PublishAsync(new BlockFilter(Guid.NewGuid(), 1, []), cancellationToken);

        Assert.Equal(
            [
                ("consume", RepeatRule.Never),
                ("lookup", RepeatRule.Read),
                ("sessions", RepeatRule.Read),
                ("changes", RepeatRule.Idempotent),
                ("filters", RepeatRule.Idempotent)
            ],
            calls.Seen);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<(string Call, RepeatRule Rule)> Seen { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var call = request.RequestUri!.Segments[^1];
            Seen.Add((call, request.GetRepeatRule()));
            return Task.FromResult(call switch
            {
                "consume" => new HttpResponseMessage(HttpStatusCode.Unauthorized),
                "lookup" => new HttpResponseMessage(HttpStatusCode.NotFound),
                "sessions" => new HttpResponseMessage { Content = JsonContent.Create(Array.Empty<SocialAccount>()) },
                "changes" => new HttpResponseMessage { Content = JsonContent.Create(new SocialChanges([], [])) },
                _ => new HttpResponseMessage(HttpStatusCode.NoContent)
            });
        }
    }
}
