using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.Server.Common.Networking;

namespace Mmorpg.Server.Common.Tests;

// The services here are real sockets, because what decides whether a call may be sent again is how
// the HTTP client reports a connection that was refused, that never opened, or that broke.
public sealed class ServiceEndpointPoolTests
{
    private static readonly RepeatRule[] RepeatableRules = [RepeatRule.Read, RepeatRule.OperationId, RepeatRule.Idempotent];

    [Fact]
    public async Task CallsAreSharedAmongTheProcessesThatAnswer()
    {
        await using var first = new Service();
        await using var second = new Service();
        using var caller = new Caller(first.Address, second.Address);

        for (var call = 0; call < 10; call++)
        {
            Assert.Equal(HttpStatusCode.OK, (await caller.PostAsync("work", RepeatRule.Never)).StatusCode);
        }

        Assert.Equal(5, first.Calls.Count);
        Assert.Equal(5, second.Calls.Count);
        Assert.Equal(0, caller.Pool.CallsNotConnected + caller.Pool.CallsRepeated);
    }

    [Fact]
    public async Task ACallGoesToTheProcessWithTheFewestCallsUnderWay()
    {
        await using var slow = new Service { Behavior = Behavior.Hang };
        await using var quick = new Service();
        using var caller = new Caller(slow.Address, quick.Address);

        var hanging = caller.PostAsync("slow", RepeatRule.Never);
        await slow.WaitForCallsAsync(1);
        for (var call = 0; call < 5; call++)
        {
            await caller.PostAsync("quick", RepeatRule.Never);
        }

        Assert.Single(slow.Calls);
        Assert.Equal(5, quick.Calls.Count);
        slow.Release();
        Assert.Equal(HttpStatusCode.OK, (await hanging).StatusCode);
    }

    [Theory]
    [InlineData(RepeatRule.Never)]
    [InlineData(RepeatRule.Read)]
    [InlineData(RepeatRule.OperationId)]
    [InlineData(RepeatRule.Idempotent)]
    public async Task ACallThatCouldNotConnectGoesToAnotherProcessWhateverItsRule(RepeatRule rule)
    {
        var gone = new Service();
        await gone.DisposeAsync();
        await using var alive = new Service();
        using var caller = new Caller(probing: false, gone.Address, alive.Address);

        for (var call = 0; call < 4; call++)
        {
            Assert.Equal(HttpStatusCode.OK, (await caller.PostAsync("work", rule)).StatusCode);
        }

        Assert.Equal(4, alive.Calls.Count);
        Assert.Equal(1, caller.Pool.CallsNotConnected);
        Assert.Equal(0, caller.Pool.CallsRepeated);
        Assert.Equal(EndpointState.Unreachable, caller.StateOf(gone));
    }

    [Theory]
    [InlineData(Behavior.CutOffBeforeTheAnswer)]
    [InlineData(Behavior.CutOffInTheAnswer)]
    public async Task ACallThatWasCutOffIsSentOnceMoreWhenItsRuleAllowsIt(Behavior cutOff)
    {
        foreach (var rule in RepeatableRules)
        {
            await using var dying = new Service { Behavior = cutOff };
            await using var alive = new Service();
            using var caller = new Caller(dying.Address, alive.Address);

            var response = await caller.PostAsync("operation-7", rule);

            Assert.Equal("done", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            Assert.Equal(["POST /api/work \"operation-7\""], dying.Calls);
            Assert.Equal(["POST /api/work \"operation-7\""], alive.Calls);
            Assert.Equal(1, caller.Pool.CallsRepeated);
            Assert.Equal(0, caller.Pool.CallsNotConnected);
        }
    }

    [Theory]
    [InlineData(Behavior.CutOffBeforeTheAnswer)]
    [InlineData(Behavior.CutOffInTheAnswer)]
    public async Task ACallThatMustNotBeRepeatedFailsWhenItIsCutOff(Behavior cutOff)
    {
        await using var dying = new Service { Behavior = cutOff };
        await using var alive = new Service();
        using var caller = new Caller(dying.Address, alive.Address);

        await Assert.ThrowsAsync<HttpRequestException>(() => caller.PostAsync("ticket", RepeatRule.Never));

        Assert.Single(dying.Calls);
        Assert.Empty(alive.Calls);
        Assert.Equal(0, caller.Pool.CallsRepeated);
    }

    [Fact]
    public async Task ACallWithoutARuleIsNeverRepeated()
    {
        await using var dying = new Service { Behavior = Behavior.CutOffBeforeTheAnswer };
        await using var alive = new Service();
        using var caller = new Caller(dying.Address, alive.Address);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/work");

        await Assert.ThrowsAsync<HttpRequestException>(
            () => caller.Http.SendAsync(request, TestContext.Current.CancellationToken));

        Assert.Empty(alive.Calls);
    }

    // The first process may still be at work when the second one answers, which the caller must
    // know. A call that found no connection was sent once.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheRequestSaysWhetherItWasSentTwice(bool wasSent)
    {
        await using var first = new Service { Behavior = Behavior.CutOffBeforeTheAnswer };
        await using var second = new Service();
        if (!wasSent)
        {
            await first.DisposeAsync();
        }

        using var caller = new Caller(probing: false, first.Address, second.Address);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/work") { Content = JsonContent.Create("work") };
        request.SetRepeatRule(RepeatRule.OperationId);

        await caller.Http.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Single(second.Calls);
        Assert.Equal((wasSent ? 0 : 1, wasSent ? 1 : 0), (caller.Pool.CallsNotConnected, caller.Pool.CallsRepeated));
        Assert.Equal(wasSent, request.WasRepeated());
    }

    // Nobody else can be asked, so a connection that opens slowly has the caller's whole timeout.
    [Fact]
    public void OnlyACallWithAnotherProcessToAskGivesUpOnASlowConnection()
    {
        using var alone = new Caller(new Uri("http://127.0.0.1:1"));
        using var several = new Caller(new Uri("http://127.0.0.1:1"), new Uri("http://127.0.0.1:2"));
        using var patient = alone.Pool.CreatePrimaryHandler();
        using var hurried = several.Pool.CreatePrimaryHandler();

        Assert.Equal(Timeout.InfiniteTimeSpan, patient.ConnectTimeout);
        Assert.Equal(ServiceEndpointPool.ConnectTimeout, hurried.ConnectTimeout);
    }

    [Fact]
    public async Task ACallIsRepeatedOnlyOnce()
    {
        await using var first = new Service { Behavior = Behavior.CutOffBeforeTheAnswer };
        await using var second = new Service { Behavior = Behavior.CutOffBeforeTheAnswer };
        await using var third = new Service();
        using var caller = new Caller(first.Address, second.Address, third.Address);

        await Assert.ThrowsAsync<HttpRequestException>(() => caller.PostAsync("work", RepeatRule.OperationId));

        Assert.Single(first.Calls);
        Assert.Single(second.Calls);
        Assert.Empty(third.Calls);
    }

    [Fact]
    public async Task ACutOffCallStillFindsAProcessPastOneThatCannotBeReached()
    {
        await using var dying = new Service { Behavior = Behavior.CutOffBeforeTheAnswer };
        var gone = new Service();
        await gone.DisposeAsync();
        await using var alive = new Service();
        using var caller = new Caller(probing: false, dying.Address, gone.Address, alive.Address);

        Assert.Equal(HttpStatusCode.OK, (await caller.PostAsync("work", RepeatRule.OperationId)).StatusCode);

        Assert.Single(alive.Calls);
        Assert.Equal(1, caller.Pool.CallsRepeated);
        Assert.Equal(1, caller.Pool.CallsNotConnected);
    }

    [Fact]
    public async Task AnAnswerIsNeverRepeatedWhateverItSays()
    {
        await using var failing = new Service { Behavior = Behavior.ServerError };
        await using var alive = new Service();
        using var caller = new Caller(failing.Address, alive.Address);

        var response = await caller.PostAsync("work", RepeatRule.OperationId);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Empty(alive.Calls);
    }

    [Fact]
    public async Task TheCallersOwnTimeoutIsNotRepeated()
    {
        await using var hanging = new Service { Behavior = Behavior.Hang };
        await using var alive = new Service();
        using var caller = new Caller(hanging.Address, alive.Address);
        caller.Http.Timeout = TimeSpan.FromMilliseconds(200);

        await Assert.ThrowsAsync<TaskCanceledException>(() => caller.PostAsync("work", RepeatRule.OperationId));

        Assert.Empty(alive.Calls);
    }

    // A machine that went away answers nothing and closes nothing. The call that may be repeated
    // leaves it as soon as a probe finds that out; the call that may not waits for its one answer.
    [Fact]
    public async Task ACallLeavesAProcessThatWentSilentOnlyWhenItMayBeRepeated()
    {
        await using var silent = new Service { Behavior = Behavior.Hang, Ready = Readiness.NoAnswer };
        await using var alive = new Service();
        using var caller = new Caller(probing: false, silent.Address, alive.Address);
        var ticket = caller.PostAsync("ticket", RepeatRule.Never);
        await silent.WaitForCallsAsync(1);
        // The other process gets the next call, so the silent one gets the one after it.
        caller.Pool.Choose([]);
        var operation = caller.PostToAsync(silent, "operation", RepeatRule.OperationId);
        await silent.WaitForCallsAsync(2);

        await caller.ProbeInVainAsync(silent, meanwhile: () => caller.ProbeAsync(alive));

        Assert.Equal(HttpStatusCode.OK, (await operation).StatusCode);
        Assert.Equal(["POST /api/work \"operation\""], alive.Calls);
        Assert.Equal(EndpointState.Silent, caller.StateOf(silent));
        Assert.False(ticket.IsCompleted);
        silent.Release();
        Assert.Equal(HttpStatusCode.OK, (await ticket).StatusCode);
    }

    // A busy process may be too slow for a probe, but it still answers a call now and then.
    [Fact]
    public async Task ACallStaysWithAProcessThatMissesAProbeAndAnswersOtherCalls()
    {
        await using var busy = new Service { Behavior = Behavior.Hang, Ready = Readiness.NoAnswer };
        await using var alive = new Service();
        using var caller = new Caller(probing: false, busy.Address, alive.Address);
        var operation = caller.PostToAsync(busy, "operation", RepeatRule.OperationId);
        await busy.WaitForCallsAsync(1);
        busy.Behavior = Behavior.Answer;

        var gaveAnAnswer = await caller.ProbeInVainAsync(
            busy,
            meanwhile: async () =>
            {
                await caller.ProbeAsync(alive);
                caller.Time.Advance(ServiceEndpointPool.ProbeTimeout - TimeSpan.FromSeconds(0.5));
                await caller.PostToAsync(busy, "another", RepeatRule.OperationId);
            });

        Assert.False(gaveAnAnswer);
        Assert.Equal(EndpointState.Unknown, caller.StateOf(busy));
        Assert.False(operation.IsCompleted);
        busy.Release();
        Assert.Equal(HttpStatusCode.OK, (await operation).StatusCode);
        Assert.Empty(alive.Calls);
        Assert.Equal(0, caller.Pool.CallsRepeated);
    }

    // Its last answer says nothing about a machine that went away right after it.
    [Fact]
    public async Task ACallLeavesAProcessThatWentSilentAfterAnAnswer()
    {
        await using var silent = new Service { Behavior = Behavior.Hang, Ready = Readiness.NoAnswer };
        await using var alive = new Service();
        using var caller = new Caller(probing: false, silent.Address, alive.Address);
        var operation = caller.PostToAsync(silent, "operation", RepeatRule.OperationId);
        await silent.WaitForCallsAsync(1);
        silent.Behavior = Behavior.Answer;

        await caller.ProbeInVainAsync(
            silent,
            meanwhile: async () =>
            {
                await caller.PostToAsync(silent, "another", RepeatRule.OperationId);
                await caller.ProbeAsync(alive);
            });

        Assert.Equal(EndpointState.Silent, caller.StateOf(silent));
        Assert.Equal(HttpStatusCode.OK, (await operation).StatusCode);
        Assert.Equal(["POST /api/work \"operation\""], alive.Calls);
    }

    // The other process was fine when it was last asked, and has said nothing since.
    [Fact]
    public async Task ACallStaysWhenAPauseHitsEveryProcess()
    {
        await using var first = new Service { Behavior = Behavior.Hang, Ready = Readiness.NoAnswer };
        await using var second = new Service();
        using var caller = new Caller(probing: false, first.Address, second.Address);
        await caller.ProbeAsync(second);
        caller.Time.Advance(ServiceEndpointPool.ProbeInterval);
        var operation = caller.PostToAsync(first, "operation", RepeatRule.OperationId);
        await first.WaitForCallsAsync(1);

        await caller.ProbeInVainAsync(first);

        Assert.Equal((EndpointState.Silent, EndpointState.Ready), (caller.StateOf(first), caller.StateOf(second)));
        first.Release();
        Assert.Equal(HttpStatusCode.OK, (await operation).StatusCode);
        Assert.Empty(second.Calls);
    }

    // One connection that broke does not make the other process a dead one.
    [Fact]
    public async Task ACallLeavesASilentProcessForOneThatJustBrokeAConnection()
    {
        await using var silent = new Service { Behavior = Behavior.Hang, Ready = Readiness.NoAnswer };
        await using var other = new Service { Behavior = Behavior.CutOffBeforeTheAnswer };
        using var caller = new Caller(probing: false, silent.Address, other.Address);
        var operation = caller.PostToAsync(silent, "operation", RepeatRule.OperationId);
        await silent.WaitForCallsAsync(1);

        await caller.ProbeInVainAsync(
            silent,
            meanwhile: async () =>
            {
                await caller.ProbeAsync(other);
                await Assert.ThrowsAsync<HttpRequestException>(() => caller.PostToAsync(other, "ticket", RepeatRule.Never));
                other.Behavior = Behavior.Answer;
                Assert.Equal(EndpointState.Unreachable, caller.StateOf(other));
            });

        Assert.Equal(HttpStatusCode.OK, (await operation).StatusCode);
    }

    // A machine that went away right after an answer is found with the next question, so that one
    // does not wait for the interval.
    [Fact]
    public async Task ABusyProcessIsAskedAgainAtOnce()
    {
        await using var busy = new Service { Ready = Readiness.NoAnswer };
        await using var other = new Service();
        using var caller = new Caller(new ManualTime(), busy.Address, other.Address);
        await caller.PostToAsync(busy, "work", RepeatRule.OperationId);
        await busy.WaitForProbesAsync(1);
        caller.Time.Advance(ServiceEndpointPool.ProbeTimeout - TimeSpan.FromSeconds(0.5));
        await caller.PostToAsync(busy, "work", RepeatRule.OperationId);

        caller.Time.Advance(TimeSpan.FromSeconds(0.5));

        await busy.WaitForProbesAsync(2);
        Assert.NotEqual(EndpointState.Silent, caller.StateOf(busy));
    }

    // It may not go on to a third process, so leaving the second one would only lose the answer.
    [Fact]
    public async Task ACallThatWasRepeatedStaysWithAProcessThatWentSilent()
    {
        await using var dying = new Service { Behavior = Behavior.CutOffBeforeTheAnswer };
        await using var silent = new Service { Behavior = Behavior.Hang, Ready = Readiness.NoAnswer };
        await using var alive = new Service();
        using var caller = new Caller(probing: false, dying.Address, silent.Address, alive.Address);
        for (var call = 0; call < 20; call++)
        {
            caller.EndpointOf(alive).BeginCall();
        }

        var operation = caller.PostToAsync(dying, "operation", RepeatRule.OperationId);
        await silent.WaitForCallsAsync(1);

        await caller.ProbeInVainAsync(silent, meanwhile: () => caller.ProbeAsync(alive));

        Assert.Equal(EndpointState.Silent, caller.StateOf(silent));
        Assert.False(operation.IsCompleted);
        silent.Release();
        Assert.Equal(HttpStatusCode.OK, (await operation).StatusCode);
        Assert.Empty(alive.Calls);
    }

    // Nothing better to go to: the call may as well wait for its answer.
    [Fact]
    public async Task ACallStaysWithASilentProcessWhenNoOtherOneAnswers()
    {
        await using var silent = new Service { Behavior = Behavior.Hang, Ready = Readiness.NoAnswer };
        var gone = new Service();
        await gone.DisposeAsync();
        using var caller = new Caller(probing: false, silent.Address, gone.Address);
        await caller.ProbeAsync(gone);
        var operation = caller.PostAsync("operation", RepeatRule.OperationId);
        await silent.WaitForCallsAsync(1);

        await caller.ProbeInVainAsync(silent);

        Assert.False(operation.IsCompleted);
        silent.Release();
        Assert.Equal(HttpStatusCode.OK, (await operation).StatusCode);
    }

    [Theory]
    [InlineData(Readiness.Stopping)]
    [InlineData(Readiness.NotReady)]
    public async Task AProcessThatIsNotReadyGetsNoCallWhileAnotherOneIs(Readiness readiness)
    {
        await using var leaving = new Service { Ready = readiness };
        await using var ready = new Service();
        using var caller = new Caller(probing: false, leaving.Address, ready.Address);
        await caller.ProbeAsync(leaving);
        await caller.ProbeAsync(ready);

        for (var call = 0; call < 6; call++)
        {
            await caller.PostAsync("work", RepeatRule.Never);
        }

        Assert.Empty(leaving.Calls);
        Assert.Equal(6, ready.Calls.Count);
    }

    // Redis down makes every process unready, and most calls need no Redis.
    [Fact]
    public async Task ProcessesThatAreAllUnreadyStillShareTheCalls()
    {
        await using var first = new Service { Ready = Readiness.NotReady };
        await using var second = new Service { Ready = Readiness.NotReady };
        using var caller = new Caller(probing: false, first.Address, second.Address);
        await caller.ProbeAsync(first);
        await caller.ProbeAsync(second);

        for (var call = 0; call < 6; call++)
        {
            await caller.PostAsync("work", RepeatRule.Never);
        }

        Assert.Equal(3, first.Calls.Count);
        Assert.Equal(3, second.Calls.Count);
    }

    // The preference is unready before stopping before gone.
    [Fact]
    public async Task ACallPrefersTheProcessThatAnswersBest()
    {
        await using var stopping = new Service { Ready = Readiness.Stopping };
        await using var unready = new Service { Ready = Readiness.NotReady };
        var gone = new Service();
        await gone.DisposeAsync();
        using var caller = new Caller(probing: false, gone.Address, stopping.Address, unready.Address);
        await caller.ProbeAsync(stopping);
        await caller.ProbeAsync(unready);
        await caller.ProbeAsync(gone);

        Assert.Equal(unready.Address, caller.Pool.Choose([])!.Address);
        Assert.Equal(stopping.Address, caller.Pool.Choose([caller.EndpointOf(unready)])!.Address);
        Assert.Equal(gone.Address, caller.Pool.Choose([caller.EndpointOf(unready), caller.EndpointOf(stopping)])!.Address);
        Assert.Null(caller.Pool.Choose(caller.Pool.Endpoints));
    }

    [Fact]
    public async Task AProcessThatComesBackGetsCallsAgain()
    {
        var before = new Service();
        await before.DisposeAsync();
        await using var other = new Service();
        using var caller = new Caller(before.Address, other.Address);
        await caller.PostAsync("work", RepeatRule.Never);
        await caller.PostAsync("work", RepeatRule.Never);
        Assert.True(caller.StateOf(before) >= EndpointState.Unreachable);

        await using var back = new Service(before.Address.Port);
        var waited = Stopwatch.StartNew();
        while (caller.StateOf(before) != EndpointState.Ready && waited.Elapsed < TimeSpan.FromSeconds(20))
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        await caller.PostAsync("work", RepeatRule.Never);
        await caller.PostAsync("work", RepeatRule.Never);
        Assert.Single(back.Calls);
    }

    [Fact]
    public async Task OneAddressIsNeitherProbedNorRepeated()
    {
        await using var only = new Service { Behavior = Behavior.CutOffBeforeTheAnswer };
        using var caller = new Caller(only.Address);

        await Assert.ThrowsAsync<HttpRequestException>(() => caller.PostAsync("work", RepeatRule.OperationId));
        await Task.Delay(ServiceEndpointPool.ProbeInterval + TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);

        Assert.Single(only.Calls);
        Assert.Equal(0, only.Probes);
    }

    // Nothing listens for a while on an address that swallows the connection, as a machine that
    // went away does, so the connect callback stands in for the network.
    [Fact]
    public async Task AConnectionThatNeverOpensCountsAsNotSent()
    {
        await using var alive = new Service();
        var nowhere = new Uri("http://nowhere.test:8080");
        using var caller = new Caller(
            async (context, cancellationToken) =>
            {
                if (context.DnsEndPoint.Host == nowhere.Host)
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }

                return await ConnectAsync(context, cancellationToken);
            },
            nowhere,
            alive.Address);

        Assert.Equal(HttpStatusCode.OK, (await caller.PostAsync("ticket", RepeatRule.Never)).StatusCode);

        Assert.Single(alive.Calls);
        Assert.True(caller.Pool.CallsNotConnected >= 1, "The call did not go on.");
    }

    // The computer or the network can keep every new connection waiting for a moment. With one
    // address the call would wait for it, so with several it asks them all again.
    [Theory]
    [InlineData(RepeatRule.Never)]
    [InlineData(RepeatRule.OperationId)]
    public async Task ACallOutlivesAMomentInWhichNoProcessOpensAConnection(RepeatRule rule)
    {
        await using var first = new Service();
        await using var second = new Service();
        var attempts = 0;
        using var caller = new Caller(
            async (context, cancellationToken) =>
            {
                if (Interlocked.Increment(ref attempts) <= 2)
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }

                return await ConnectAsync(context, cancellationToken);
            },
            first.Address,
            second.Address);

        Assert.Equal(HttpStatusCode.OK, (await caller.PostAsync("ticket", rule)).StatusCode);

        Assert.Single([.. first.Calls, .. second.Calls]);
        Assert.True(caller.Pool.CallsNotConnected >= 2, "The call did not ask every process again.");
        Assert.Equal(0, caller.Pool.CallsRepeated);
        // Slow is not gone: the next call still has both to choose from.
        Assert.All(caller.Pool.Endpoints, endpoint => Assert.Equal(EndpointState.Unknown, endpoint.State));
    }

    // The calls after the one that was cut off need not find out for themselves.
    [Fact]
    public async Task AProcessThatBreaksAConnectionGetsNoCallUntilItAnswersAProbe()
    {
        await using var restarting = new Service { Behavior = Behavior.CutOffBeforeTheAnswer };
        await using var alive = new Service();
        using var caller = new Caller(probing: false, restarting.Address, alive.Address);

        for (var call = 0; call < 4; call++)
        {
            await caller.PostAsync("work", RepeatRule.OperationId);
        }

        Assert.Single(restarting.Calls);
        Assert.Equal(4, alive.Calls.Count);
        Assert.Equal(EndpointState.Unreachable, caller.StateOf(restarting));

        await caller.ProbeAsync(restarting);

        Assert.Equal(EndpointState.Ready, caller.StateOf(restarting));
    }

    [Fact]
    public async Task ACallThatFindsNoConnectionWaitsNoLongerThanItsCaller()
    {
        using var caller = new Caller(
            async (_, cancellationToken) =>
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return Stream.Null;
            },
            new Uri("http://first.test:8080"),
            new Uri("http://second.test:8080"));
        caller.Http.Timeout = TimeSpan.FromSeconds(2);

        await Assert.ThrowsAsync<TaskCanceledException>(() => caller.PostAsync("work", RepeatRule.OperationId));

        Assert.True(caller.Pool.CallsNotConnected >= 2, "The call gave up before its caller did.");
    }

    // Every process is down, which the caller learns at once.
    [Fact]
    public async Task ACallThatEveryProcessRefusesFailsAtOnce()
    {
        var attempts = 0;
        using var caller = new Caller(
            (_, _) =>
            {
                Interlocked.Increment(ref attempts);
                throw new SocketException((int)SocketError.ConnectionRefused);
            },
            new Uri("http://first.test:8080"),
            new Uri("http://second.test:8080"));

        var failure = await Assert.ThrowsAsync<HttpRequestException>(() => caller.PostAsync("work", RepeatRule.OperationId));

        Assert.Equal(HttpRequestError.ConnectionError, failure.HttpRequestError);
        Assert.Equal(2, attempts);
    }

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        await socket.ConnectAsync(context.DnsEndPoint, cancellationToken);
        return new NetworkStream(socket, ownsSocket: true);
    }

    public enum Behavior
    {
        Answer,
        ServerError,
        Hang,
        CutOffBeforeTheAnswer,
        CutOffInTheAnswer
    }

    public enum Readiness
    {
        Ready,
        NotReady,
        Stopping,
        NoAnswer
    }

    private sealed class Caller : IDisposable
    {
        public Caller(params Uri[] addresses)
            : this(probing: true, null, null, addresses)
        {
        }

        // The pool asks for readiness when the test moves the time on.
        public Caller(ManualTime time, params Uri[] addresses)
            : this(probing: true, time, null, addresses)
        {
        }

        // Without probing, the test asks for readiness itself, one process at a time.
        public Caller(bool probing, params Uri[] addresses)
            : this(probing, probing ? null : new ManualTime(), null, addresses)
        {
        }

        public Caller(Func<SocketsHttpConnectionContext, CancellationToken, ValueTask<Stream>> connect, params Uri[] addresses)
            : this(probing: false, new ManualTime(), connect, addresses)
        {
        }

        private Caller(
            bool probing,
            ManualTime? time,
            Func<SocketsHttpConnectionContext, CancellationToken, ValueTask<Stream>>? connect,
            Uri[] addresses)
        {
            Time = time!;
            Pool = new ServiceEndpointPool(
                "GameService",
                addresses,
                NullLogger<ServiceEndpointPool>.Instance,
                time)
            {
                ProbesByItself = probing
            };
            var primary = Pool.CreatePrimaryHandler();
            if (connect is not null)
            {
                primary.ConnectCallback = connect;
                primary.ConnectTimeout = TimeSpan.FromMilliseconds(300);
            }

            Http = new HttpClient(new ServiceEndpointHandler(Pool) { InnerHandler = primary })
            {
                BaseAddress = addresses[0],
                Timeout = TimeSpan.FromSeconds(20)
            };
        }

        // Only where the test moves it.
        public ManualTime Time { get; }

        public ServiceEndpointPool Pool { get; }

        public HttpClient Http { get; }

        public PooledEndpoint EndpointOf(Service service) =>
            Pool.Endpoints.Single(endpoint => endpoint.Address == service.Address);

        public EndpointState StateOf(Service service) => EndpointOf(service).State;

        public Task<bool> ProbeAsync(Service service) => Pool.ProbeAsync(EndpointOf(service), CancellationToken.None);

        // Asks a process that says nothing until the question times out.
        public async Task<bool> ProbeInVainAsync(Service service, Func<Task>? meanwhile = null)
        {
            var asked = Time.GetUtcNow();
            var probe = ProbeAsync(service);
            await (meanwhile?.Invoke() ?? Task.CompletedTask);
            Time.Advance(asked + ServiceEndpointPool.ProbeTimeout - Time.GetUtcNow());
            return await probe;
        }

        public async Task<HttpResponseMessage> PostAsync(string body, RepeatRule rule)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/work") { Content = JsonContent.Create(body) };
            request.SetRepeatRule(rule);
            return await Http.SendAsync(request, TestContext.Current.CancellationToken);
        }

        // Counts calls on every other process, so the named one has the fewest.
        public Task<HttpResponseMessage> PostToAsync(Service service, string body, RepeatRule rule)
        {
            var others = Pool.Endpoints.Where(endpoint => endpoint.Address != service.Address).ToArray();
            for (var call = 0; call < 10; call++)
            {
                Array.ForEach(others, endpoint => endpoint.BeginCall());
            }

            return PostAsync(body, rule);
        }

        public void Dispose()
        {
            Http.Dispose();
            Pool.Dispose();
        }
    }

    // Time that stands still until the test moves it on, so no slow machine decides a test.
    private sealed class ManualTime : TimeProvider
    {
        private readonly Lock sync = new();
        private readonly List<ManualTimer> timers = [];
        private TimeSpan now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            lock (sync)
            {
                return now.Ticks;
            }
        }

        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(GetTimestamp());

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, () => callback(state));
            timer.Change(dueTime, period);
            return timer;
        }

        public void Advance(TimeSpan by)
        {
            ManualTimer[] due;
            lock (sync)
            {
                now += by;
                due = [.. timers.Where(timer => timer.DueAt <= now)];
                timers.RemoveAll(timer => timer.DueAt <= now);
            }

            Array.ForEach(due, timer => timer.Fire());
        }

        // Fires once: nothing here asks for a period.
        private sealed class ManualTimer(ManualTime time, Action fire) : ITimer
        {
            public TimeSpan DueAt { get; private set; }

            public Action Fire => fire;

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (time.sync)
                {
                    time.timers.Remove(this);
                    if (dueTime != Timeout.InfiniteTimeSpan)
                    {
                        DueAt = time.now + dueTime;
                        time.timers.Add(this);
                    }
                }

                return true;
            }

            public void Dispose()
            {
                lock (time.sync)
                {
                    time.timers.Remove(this);
                }
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    // A process of the service: an HTTP/1.1 server that can break where a killed process breaks.
    private sealed class Service : IAsyncDisposable
    {
        private readonly TcpListener listener;
        private readonly CancellationTokenSource stopping = new();
        private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ConcurrentBag<Socket> sockets = [];
        private readonly ConcurrentQueue<string> calls = new();
        private int probes;

        public Service(int port = 0)
        {
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            Address = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}");
            _ = AcceptAsync();
        }

        public Uri Address { get; }

        public Behavior Behavior { get; set; }

        public Readiness Ready { get; init; }

        public IReadOnlyCollection<string> Calls => calls;

        public int Probes => Volatile.Read(ref probes);

        public void Release() => released.TrySetResult();

        public async Task WaitForCallsAsync(int count)
        {
            var waited = Stopwatch.StartNew();
            while (calls.Count < count)
            {
                Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), $"The service got {calls.Count} of {count} calls.");
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
        }

        public async Task WaitForProbesAsync(int count)
        {
            var waited = Stopwatch.StartNew();
            while (Probes < count)
            {
                Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), $"The service got {Probes} of {count} questions.");
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
        }

        public ValueTask DisposeAsync()
        {
            stopping.Cancel();
            listener.Stop();
            foreach (var socket in sockets)
            {
                socket.Dispose();
            }

            return ValueTask.CompletedTask;
        }

        private async Task AcceptAsync()
        {
            try
            {
                while (true)
                {
                    var socket = await listener.AcceptSocketAsync(stopping.Token);
                    sockets.Add(socket);
                    _ = ServeAsync(socket);
                }
            }
            catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
            {
            }
        }

        private async Task ServeAsync(Socket socket)
        {
            try
            {
                await using var stream = new NetworkStream(socket, ownsSocket: true);
                while (await ReadRequestAsync(stream) is { } request)
                {
                    if (request.StartsWith($"GET {ServiceEndpointPool.ReadinessPath}", StringComparison.Ordinal))
                    {
                        Interlocked.Increment(ref probes);
                        await AnswerReadinessAsync(stream);
                        continue;
                    }

                    calls.Enqueue(request);
                    switch (Behavior)
                    {
                        case Behavior.CutOffBeforeTheAnswer:
                            Reset(socket);
                            return;
                        case Behavior.CutOffInTheAnswer:
                            await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 4\r\n\r\ndo"u8.ToArray(), stopping.Token);
                            Reset(socket);
                            return;
                        case Behavior.Hang:
                            await released.Task.WaitAsync(stopping.Token);
                            break;
                    }

                    await AnswerAsync(stream, Behavior == Behavior.ServerError ? "500 Internal Server Error" : "200 OK", "done");
                }
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
            {
            }
        }

        private async Task AnswerReadinessAsync(NetworkStream stream)
        {
            switch (Ready)
            {
                case Readiness.NoAnswer:
                    await Task.Delay(Timeout.Infinite, stopping.Token);
                    break;
                case Readiness.NotReady:
                    await AnswerAsync(stream, "503 Service Unavailable", """{"status":"not_ready"}""");
                    break;
                case Readiness.Stopping:
                    await AnswerAsync(stream, "503 Service Unavailable", """{"status":"stopping"}""");
                    break;
                default:
                    await AnswerAsync(stream, "200 OK", """{"status":"ready"}""");
                    break;
            }
        }

        // The end of a killed process: its operating system resets the connection.
        private static void Reset(Socket socket)
        {
            socket.LingerState = new LingerOption(true, 0);
            socket.Close();
        }

        private async Task AnswerAsync(NetworkStream stream, string status, string body)
        {
            await stream.WriteAsync(
                Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: {body.Length}\r\n\r\n{body}"),
                stopping.Token);
        }

        // The method, path, and body of the next request, or null when the caller closed.
        private async Task<string?> ReadRequestAsync(NetworkStream stream)
        {
            var bytes = new List<byte>();
            var buffer = new byte[1];
            while (!EndsWithBlankLine(bytes))
            {
                if (await stream.ReadAsync(buffer, stopping.Token) == 0)
                {
                    return null;
                }

                bytes.Add(buffer[0]);
            }

            var lines = Encoding.ASCII.GetString([.. bytes]).Split("\r\n");
            var chunked = lines.Any(line => line.Equals("Transfer-Encoding: chunked", StringComparison.OrdinalIgnoreCase));
            var length = lines
                .Where(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                .Select(line => int.Parse(line.Split(':')[1], System.Globalization.CultureInfo.InvariantCulture))
                .SingleOrDefault();
            var target = lines[0].Replace(" HTTP/1.1", string.Empty, StringComparison.Ordinal);
            if (!chunked)
            {
                return length == 0 ? target : $"{target} {await ReadTextAsync(stream, length)}";
            }

            var body = new StringBuilder();
            while (true)
            {
                var size = Convert.ToInt32(await ReadLineAsync(stream), 16);
                body.Append(await ReadTextAsync(stream, size));
                await ReadLineAsync(stream);
                if (size == 0)
                {
                    return $"{target} {body}";
                }
            }
        }

        private async Task<string> ReadTextAsync(NetworkStream stream, int length)
        {
            var text = new byte[length];
            await stream.ReadExactlyAsync(text, stopping.Token);
            return Encoding.UTF8.GetString(text);
        }

        private async Task<string> ReadLineAsync(NetworkStream stream)
        {
            var line = new StringBuilder();
            while (!line.ToString().EndsWith("\r\n", StringComparison.Ordinal))
            {
                line.Append(await ReadTextAsync(stream, 1));
            }

            return line.ToString().Trim();
        }

        private static bool EndsWithBlankLine(List<byte> bytes) =>
            bytes.Count >= 4 && bytes[^4] == '\r' && bytes[^3] == '\n' && bytes[^2] == '\r' && bytes[^1] == '\n';
    }
}
