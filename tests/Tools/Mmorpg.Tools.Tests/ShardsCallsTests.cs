using System.Diagnostics;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

// The open loop of the game-service mode: when calls start, and how they count.
public sealed class ShardsCallsTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task ACallIsTimedFromWhenItWasDue()
    {
        var calls = new ShardsCalls(1);
        calls.BeginSteady(0);
        var due = ShardsSchedule.Add(Stopwatch.GetTimestamp(), TimeSpan.FromMilliseconds(-500));

        Assert.True(await calls.Start(ShardsCallKind.SessionCheck, due, _ => Task.FromResult<string?>(null), CancellationToken.None));

        var check = calls.Capture()[ShardsCallKind.SessionCheck];
        Assert.Equal(1, check.Calls);
        Assert.Equal(1, check.SteadyCalls);
        Assert.Equal(0, check.Failures);
        Assert.True(check.Latency!.MinimumMs >= 500);
        Assert.True(calls.CaptureLateness().Lateness!.MinimumMs >= 500);
    }

    [Fact]
    public async Task OnlyCallsDueInTheSteadyIntervalAreTimedAndEveryFailureCounts()
    {
        var calls = new ShardsCalls(1);
        var start = Stopwatch.GetTimestamp();
        calls.BeginSteady(start);
        calls.EndSteady(start + 10);
        foreach (var due in new[] { start - 1, start, start + 9, start + 10 })
        {
            Assert.False(await calls.Start(ShardsCallKind.ItemMove, due, _ => Task.FromResult<string?>("refused"), CancellationToken.None));
        }

        var moves = calls.Capture()[ShardsCallKind.ItemMove];
        Assert.Equal(4, moves.Calls);
        Assert.Equal(4, moves.Failures);
        Assert.Equal(4, moves.FailureCodes["refused"]);
        Assert.Equal(2, moves.SteadyCalls);
        Assert.Equal(2, moves.Latency!.Samples);
        // Refusing a call at once must not look faster than answering it.
        Assert.Equal(ShardsCalls.FailedCallMilliseconds, moves.Latency.MinimumMs);
        Assert.Equal(2, calls.CaptureLateness().Lateness!.Samples);
    }

    [Fact]
    public async Task ACallWithoutAnAnswerIsAFailureOnceTheRunEnds()
    {
        var calls = new ShardsCalls(1);
        calls.BeginSteady(0);
        using var stop = new CancellationTokenSource();
        var sent = new TaskCompletionSource();
        var call = calls.Start(
            ShardsCallKind.Checkpoint,
            Stopwatch.GetTimestamp(),
            async token =>
            {
                sent.SetResult();
                await Task.Delay(Timeout.Infinite, token);
                return null;
            },
            stop.Token);
        await sent.Task.WaitAsync(Limit, TestContext.Current.CancellationToken);
        Assert.Equal(1, calls.Open);

        await stop.CancelAsync();
        Assert.False(await call.WaitAsync(Limit, TestContext.Current.CancellationToken));
        calls.Close(neverStarted: 0);

        var checkpoint = calls.Capture()[ShardsCallKind.Checkpoint];
        Assert.Equal(1, checkpoint.Calls);
        Assert.Equal(1, checkpoint.Failures);
        Assert.Equal(1, checkpoint.Unanswered);
        Assert.Equal(1, checkpoint.FailureCodes[ShardsCalls.UnansweredCode]);
        Assert.Equal(1, checkpoint.SteadyCalls);
        Assert.Equal(ShardsCalls.FailedCallMilliseconds, checkpoint.Latency!.MinimumMs);
        Assert.Equal(0, calls.CaptureLateness().NeverSent);
    }

    [Fact]
    public async Task AFailureNamesNoMessage()
    {
        var calls = new ShardsCalls(1);

        Assert.False(await calls.RunAsync(ShardsCallKind.Kit, _ => throw new InvalidOperationException("a secret"), CancellationToken.None));

        Assert.Equal(["generator_InvalidOperationException"], calls.Capture()[ShardsCallKind.Kit].FailureCodes.Keys);
    }

    // The load stays the same while nothing answers, which is what makes the loop open.
    [Fact]
    public async Task TheScheduleKeepsSendingWhileNothingAnswers()
    {
        var calls = new ShardsCalls(1);
        using var stop = new CancellationTokenSource();
        using var schedule = new ShardsSchedule(CancellationToken.None);
        var start = Stopwatch.GetTimestamp();
        var interval = TimeSpan.FromMilliseconds(10);
        using var ready = HoldUntilSet(schedule, start - 1);
        schedule.EndAt(ShardsSchedule.Add(start, interval * 20));
        schedule.Every(start, () => interval, due => calls.Start(
            ShardsCallKind.SessionCheck,
            due,
            async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return null;
            },
            stop.Token));
        ready.Set();

        await schedule.Completion.WaitAsync(Limit, TestContext.Current.CancellationToken);

        Assert.Equal(20, calls.Open);
        await stop.CancelAsync();
    }

    [Fact]
    public async Task ALateScheduleStartsEverythingThatWasDueInOrder()
    {
        var started = new List<long>();
        var now = Stopwatch.GetTimestamp();
        using var schedule = new ShardsSchedule(CancellationToken.None);
        using var ready = HoldUntilSet(schedule, now);
        schedule.EndAt(now + 100);
        schedule.At(now + 100, started.Add);
        schedule.At(now + 99, started.Add);
        schedule.Every(now + 50, () => TimeSpan.FromHours(1), started.Add);
        ready.Set();

        await schedule.Completion.WaitAsync(Limit, TestContext.Current.CancellationToken);

        Assert.Equal([now + 50, now + 99], started);
        Assert.Equal(0, schedule.Stop());
    }

    [Fact]
    public async Task WhatTheScheduleNeverStartedIsNamed()
    {
        using var schedule = new ShardsSchedule(CancellationToken.None);
        var now = Stopwatch.GetTimestamp();
        using var ready = HoldUntilSet(schedule, now);
        schedule.EndAt(now + 3);
        schedule.At(now + 1, _ => throw new InvalidOperationException("stopped"));
        schedule.At(now + 2, _ => { });
        schedule.At(now + 3, _ => { });
        ready.Set();
        await Assert.ThrowsAsync<InvalidOperationException>(() => schedule.Completion.WaitAsync(Limit, TestContext.Current.CancellationToken));

        var calls = new ShardsCalls(1);
        calls.Close(schedule.Stop());

        Assert.Equal(1, calls.CaptureLateness().NeverSent);
    }

    // Keeps the schedule's thread in its first entry, so a test adds the others in peace.
    private static ManualResetEventSlim HoldUntilSet(ShardsSchedule schedule, long due)
    {
        var ready = new ManualResetEventSlim();
        schedule.At(due, _ => ready.Wait(Limit));
        return ready;
    }
}
