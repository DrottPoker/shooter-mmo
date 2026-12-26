namespace Mmorpg.SocialService.Tests;

public sealed class AccountLocksTests
{
    private readonly AccountLocks locks = new();

    [Fact]
    public async Task AccountsThatHaveNothingToDoWithEachOtherNeverWait()
    {
        var hold = new TaskCompletionSource();
        var others = Enumerable.Range(0, 2_000).Select(_ => (Guid.NewGuid(), Guid.NewGuid())).ToArray();
        var held = locks.RunAsync(Guid.NewGuid(), Guid.NewGuid(), () => hold.Task, TestContext.Current.CancellationToken);
        await Task.WhenAll(others.Select(pair =>
            locks.RunAsync(pair.Item1, pair.Item2, () => Task.CompletedTask, TestContext.Current.CancellationToken)))
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.False(held.IsCompleted);
        hold.SetResult();
        await held;
        Assert.Equal(0, locks.Count);
    }

    [Fact]
    public async Task OneAtATimeWorksWithAnAccountInWhateverOrderItIsNamed()
    {
        var accounts = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
        var busy = new int[accounts.Length];
        await Parallel.ForEachAsync(Enumerable.Range(0, 4_000), new ParallelOptions
        {
            MaxDegreeOfParallelism = 16,
            CancellationToken = TestContext.Current.CancellationToken
        }, async (i, ct) =>
        {
            var (one, two) = (i % 4, i / 4 % 4);
            await locks.RunAsync(accounts[one], accounts[two], async () =>
            {
                foreach (var account in new[] { one, two }.Distinct())
                {
                    Assert.Equal(1, Interlocked.Increment(ref busy[account]));
                }

                await Task.Yield();
                foreach (var account in new[] { one, two }.Distinct())
                {
                    Interlocked.Decrement(ref busy[account]);
                }
            }, ct);
        });
        Assert.Equal(0, locks.Count);
    }

    [Fact]
    public async Task WorkThatFailsAndACallerThatGivesUpLeaveNothingLocked()
    {
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            locks.RunAsync(a, b, () => throw new InvalidOperationException(), TestContext.Current.CancellationToken));

        var hold = new TaskCompletionSource();
        var held = locks.RunAsync(b, b, () => hold.Task, TestContext.Current.CancellationToken);
        using var patience = new CancellationTokenSource();
        var waiting = locks.RunAsync(a, b, () => Task.CompletedTask, patience.Token);
        Assert.False(waiting.IsCompleted);
        await patience.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        hold.SetResult();
        await held;
        await locks.RunAsync(a, b, () => Task.CompletedTask, TestContext.Current.CancellationToken);
        Assert.Equal(0, locks.Count);
    }
}
