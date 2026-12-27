using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.Server.Common.Contracts;

namespace Mmorpg.GameService.Accounts.Calls.Tests;

public sealed class ServiceCallTests
{
    private static readonly SealOrder Order = new(Guid.NewGuid(), Guid.NewGuid(), 3, "group-2");

    [Fact]
    public async Task ARefusedJoinKeepsItsReasonAndItsRetryTime()
    {
        await using var host = await CallTestHost.StartAsync();
        var refusal = ServiceResult<JoinShardResponse>.ServiceUnavailable("busy", "Try later.", TimeSpan.FromSeconds(7));
        host.Answers[nameof(IGroupPlays.JoinAsync)] = _ => Task.FromResult(JoinAnswer.Refused(refusal));

        var answer = await host.CreateGroupClient().JoinAsync(CreateJoin(), CancellationToken.None);

        Assert.Equal(JoinOutcome.Refused, answer.Outcome);
        Assert.Equal(refusal, answer.Result);
    }

    [Fact]
    public async Task ATicketArrivesWithItsKey()
    {
        await using var host = await CallTestHost.StartAsync();
        var order = CreateJoin();
        var ticket = new JoinShardResponse(
            new ShardResponse("shard", "Shard", "world", "fleet", "Fleet", "eu", "pve", true, 1, 100),
            new SimulationEndpointResponse("worker", "runtime", "127.0.0.1", 27015, 1, "simulation", "collision"),
            order.Play.CharacterId, Guid.NewGuid(), [1, 2, 3], DateTime.UtcNow, 5, false);
        host.Answers[nameof(IGroupPlays.JoinAsync)] = _ => Task.FromResult(JoinAnswer.Issued(ticket));

        var answer = await host.CreateGroupClient().JoinAsync(order, CancellationToken.None);

        Assert.Equal(order, Assert.Single(host.Received).Arguments[0]);
        Assert.Equal(ticket.TransportKey, answer.Result!.Value!.TransportKey);
        Assert.Equal(ticket, answer.Result.Value with { TransportKey = ticket.TransportKey });
    }

    [Fact]
    public async Task APackageArrivesIntact()
    {
        await using var host = await CallTestHost.StartAsync();
        var package = CharacterPackage.Create(CharacterPackageKind.Full, 1, "{\"name\":\"\u00c5sa \\\"<&+>\"}");
        host.Answers[nameof(IGroupMoves.SealAsync)] = _ => Task.FromResult(new SealAnswer(package));

        var answer = await host.CreateGroupClient().SealAsync(Order, CancellationToken.None);

        Assert.Equal(package, answer.Package);
        Assert.True(answer.Package!.IsIntact);
    }

    [Fact]
    public async Task ThatThereIsNoneIsAnAnswer()
    {
        await using var host = await CallTestHost.StartAsync();

        Assert.Null(await host.CreateGroupClient().DescribeAsync(Guid.NewGuid(), 1, CancellationToken.None));
    }

    // Read as "does not live here", any of these would let a move go wrong.
    [Theory]
    [InlineData(HttpStatusCode.OK, "")]
    [InlineData(HttpStatusCode.OK, "{}")]
    [InlineData(HttpStatusCode.OK, "null")]
    [InlineData(HttpStatusCode.OK, "<html></html>")]
    [InlineData(HttpStatusCode.OK, "{\"version\":999,\"value\":null}")]
    [InlineData(HttpStatusCode.OK, "{\"version\":2}")]
    [InlineData(HttpStatusCode.OK, "{\"value\":null}")]
    [InlineData(HttpStatusCode.NotFound, "")]
    [InlineData(HttpStatusCode.BadGateway, "<html></html>")]
    public async Task AnythingElseIsNoAnswer(HttpStatusCode status, string body)
    {
        await using var host = await CallTestHost.StartAsync();
        var group = host.CreateGroupClient(handler: new FixedAnswer(status, body));

        await Assert.ThrowsAsync<ShardGroupUnavailableException>(
            () => group.DescribeAsync(Guid.NewGuid(), 1, CancellationToken.None));
    }

    [Fact]
    public async Task ThatThereIsNoneIsNoAnswerWhereThereMustBeOne()
    {
        await using var host = await CallTestHost.StartAsync();
        var group = host.CreateGroupClient(handler: new FixedAnswer(HttpStatusCode.OK, "{\"version\":2,\"value\":null}"));

        Assert.Null(await group.DescribeAsync(Guid.NewGuid(), 1, CancellationToken.None));
        await Assert.ThrowsAsync<ShardGroupUnavailableException>(() => group.SealAsync(Order, CancellationToken.None));
    }

    [Fact]
    public async Task AnAnswerInAnUnknownEncodingIsNoAnswer()
    {
        await using var host = await CallTestHost.StartAsync();
        var answer = new FixedAnswer(HttpStatusCode.OK, "{\"version\":2,\"value\":null}", "no-such-encoding");

        await Assert.ThrowsAsync<ShardGroupUnavailableException>(
            () => host.CreateGroupClient(handler: answer).DescribeAsync(Guid.NewGuid(), 1, CancellationToken.None));
    }

    [Fact]
    public async Task AnErrorOnTheOtherSideIsNoAnswer()
    {
        await using var host = await CallTestHost.StartAsync();
        host.Answers[nameof(IGroupMoves.SealAsync)] = _ => throw new InvalidOperationException("broken");

        await Assert.ThrowsAsync<ShardGroupUnavailableException>(
            () => host.CreateGroupClient().SealAsync(Order, CancellationToken.None));
    }

    // Only an error in the call itself says that the other side is there. A proxy, or a service
    // that cannot work now, answers with another status.
    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, true)]
    [InlineData(HttpStatusCode.NotFound, false)]
    [InlineData(HttpStatusCode.BadGateway, false)]
    [InlineData(HttpStatusCode.ServiceUnavailable, false)]
    public async Task AFailureOfTheCallIsToldFromSilence(HttpStatusCode status, bool hasFailed)
    {
        await using var host = await CallTestHost.StartAsync();

        var failure = await Assert.ThrowsAsync<ShardGroupUnavailableException>(() => host
            .CreateGroupClient(handler: new FixedAnswer(status, "{}"))
            .DescribeAsync(Guid.NewGuid(), 1, CancellationToken.None));

        Assert.Equal(hasFailed, failure.HasFailed);
    }

    [Theory]
    [InlineData("group-2", CallTestHost.Secret)]
    [InlineData("GROUP-1", CallTestHost.Secret)]
    [InlineData(CallTestHost.GroupId, "another-secret-that-is-also-long-enough")]
    public async Task ACallWithOtherCredentialsNeverArrives(string groupId, string secret)
    {
        await using var host = await CallTestHost.StartAsync();

        await Assert.ThrowsAsync<ShardGroupUnavailableException>(
            () => host.CreateGroupClient(groupId, secret).SealAsync(Order, CancellationToken.None));
        Assert.Empty(host.Received);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("999")]
    [InlineData("one")]
    public async Task ACallOfAnotherContractVersionNeverArrives(string? version)
    {
        await using var host = await CallTestHost.StartAsync();
        using var client = new HttpClient { BaseAddress = host.Address };
        using var request = new HttpRequestMessage(HttpMethod.Post, GroupCalls.ReadOnlineShards.Path)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
        request.Headers.Add(ShardGroupAuthentication.GroupIdHeader, CallTestHost.GroupId);
        request.Headers.Add(ShardGroupAuthentication.SecretHeader, CallTestHost.Secret);
        if (version is not null)
        {
            request.Headers.Add(ServiceCalls.VersionHeader, version);
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(ServiceContract.MismatchCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Empty(host.Received);
    }

    // The other side took the call and says nothing, which no lost connection ends.
    [Fact]
    public async Task ACallThatHangsIsNoAnswerAfterItsTimeLimit()
    {
        using var client = new HttpClient(new NoAnswer()) { BaseAddress = new Uri("http://127.0.0.1:9") };
        var caller = new ServiceCaller(
            client, CallTestHost.GroupId, CallTestHost.Secret, DirectoryClient.Unavailable, NullLogger<ServiceCaller>.Instance);
        var call = DirectoryCalls.ReportPlayingLogins with { TimeLimit = TimeSpan.FromMilliseconds(100) };

        await Assert.ThrowsAsync<ServiceUnavailableException>(
            () => caller.CallAsync(call, [], CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
    }

    // The caller shows the last preview after its own two seconds, so it must know who gave up.
    [Fact]
    public async Task ACallerThatGivesUpIsToldThatItDid()
    {
        await using var host = await CallTestHost.StartAsync();
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<IReadOnlyList<CharacterPreview>>();
        host.Answers[nameof(IGroupCharacters.ReadPreviewsAsync)] = _ =>
        {
            arrived.SetResult();
            return release.Task;
        };
        using var caller = new CancellationTokenSource();

        var call = host.CreateGroupClient().ReadPreviewsAsync([Guid.NewGuid()], caller.Token);
        await arrived.Task;
        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        release.SetResult([]);
    }

    [Fact]
    public async Task TheDirectoryKnowsTheGroupFromItsCredentials()
    {
        await using var host = await CallTestHost.StartAsync();
        var directory = host.CreateDirectoryClient();

        await directory.ConfirmAsync(CallTestHost.GroupId, [Guid.NewGuid()], CancellationToken.None);

        Assert.Equal(CallTestHost.GroupId, Assert.Single(host.Received).Arguments[0]);
        await Assert.ThrowsAsync<ArgumentException>(
            () => directory.ConfirmAsync("group-2", [Guid.NewGuid()], CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(
            () => directory.ReadFactsAsync("group-2", [Guid.NewGuid()], CancellationToken.None));
    }

    // The text reaches a player, so it never says what the network said.
    [Theory]
    [InlineData(DirectoryAvailability.ClosedCode, DirectoryAvailability.ClosedCode, DirectoryAvailability.ClosedMessage)]
    [InlineData("internal_detail", DirectoryAvailability.UnavailableCode, DirectoryAvailability.UnavailableMessage)]
    public async Task ADirectoryThatDoesNotAnswerIsUnavailableToThePlayer(string given, string code, string message)
    {
        await using var host = await CallTestHost.StartAsync();
        host.Answers[nameof(IAccountDirectory.ReadFactsAsync)] =
            _ => throw new ServiceUnavailableException(given, "10.0.0.7:5432 refused");

        var exception = await Assert.ThrowsAsync<ServiceUnavailableException>(
            () => host.CreateDirectoryClient().ReadFactsAsync(CallTestHost.GroupId, [Guid.NewGuid()], CancellationToken.None));

        Assert.Equal((code, message), (exception.Code, exception.Message));
    }

    private static JoinOrder CreateJoin()
    {
        var play = new PlayKey(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "shard");
        return new JoinOrder(
            play, 2, new AccountFacts(play.AccountId, DateTime.UtcNow, null, null, 0, null, 4), Guid.NewGuid(), "hash", false,
            new JoinShardRequest(play.CharacterId, 1));
    }

    private sealed class NoAnswer : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("The wait never ends by itself.");
        }
    }

    private sealed class FixedAnswer(HttpStatusCode status, string body, string charset = "utf-8") : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = new StringContent(body, Encoding.UTF8, "application/json");
            content.Headers.ContentType!.CharSet = charset;
            return Task.FromResult(new HttpResponseMessage(status) { Content = content });
        }
    }
}
