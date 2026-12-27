using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// #2139: one read of the phone's state that never returns must not stop the state, nor every stream after it. The clocks
/// are the tests' own, so no assertion depends on how fast a thread is scheduled.
/// </summary>
public sealed class StatePartsTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task APartThatDoesNotReturnIsLeftOutOfLaterReadsUntilItDoes()
    {
        var part = "test-" + Guid.NewGuid().ToString("N");
        long clock = 1000;
        long Now() => Interlocked.Read(ref clock);
        using var release = new ManualResetEventSlim();
        var stuck = Task.Factory.StartNew(() => StateParts.Read(part, () => { release.Wait(); return "late"; }, 5000, Now), TaskCreationOptions.LongRunning);
        await WaitUntil(() => StateParts.Reading().Contains(part));

        // still inside the limit: a second read is not left out (it is not stuck yet, only slow)
        Interlocked.Add(ref clock, 4999);
        Assert.Equal("fresh", StateParts.Read(part, () => "fresh", 5000, Now));
        // past the limit: left out at once, without calling into what is stuck
        Interlocked.Add(ref clock, 1);
        var called = false;
        Assert.Null(StateParts.Read(part, () => { called = true; return "fresh"; }, 5000, Now));
        Assert.False(called);
        // another part is not affected
        Assert.Equal("other", StateParts.Read(part + "-other", () => "other", 5000, Now));

        release.Set();
        Assert.Equal("late", await stuck);
        Assert.Equal("fresh", StateParts.Read(part, () => "fresh", 5000, Now)); // back once it returned
    }

    [Fact]
    public async Task AStuckBuildHoldsNoStreamBack()
    {
        long clock = 1000;
        using var release = new ManualResetEventSlim();
        var builds = 0;
        var cache = new StateFrameCache(() =>
        {
            var n = Interlocked.Increment(ref builds);
            if (n == 2) release.Wait(); // the second build hangs, as a read inside State() did
            return new { n };
        }, Web, maxAgeMs: 100_000, clock: () => Interlocked.Read(ref clock), stuckMs: 5000);
        Assert.Contains("\"n\":1", cache.Get(1, signal: 1));

        // something changed (signal 2): a build starts and hangs
        var hung = Task.Factory.StartNew(() => cache.Get(1, signal: 2), TaskCreationOptions.LongRunning);
        await WaitUntil(() => Volatile.Read(ref builds) == 2);

        // a stream asking meanwhile gets the last frame instead of waiting on the hung build, and starts no build
        Interlocked.Add(ref clock, 4999);
        Assert.Contains("\"n\":1", cache.Get(1, signal: 3));
        Assert.Equal(2, Volatile.Read(ref builds));

        // once the hung build counts as stuck, the next caller builds again, and its frame is the one served
        Interlocked.Add(ref clock, 1);
        Assert.Contains("\"n\":3", cache.Get(1, signal: 3));
        Assert.Contains("\"n\":3", cache.Get(1, signal: 3));
        Assert.Equal(3, Volatile.Read(ref builds));

        // the hung build returns later: its older frame is not published over the newer one
        release.Set();
        Assert.Contains("\"n\":2", await hung);
        Assert.Contains("\"n\":3", cache.Get(1, signal: 3));
    }

    [Fact]
    public async Task AFrameForANewerEventWaitsForTheBuildOnlyUntilItIsStuck()
    {
        long clock = 1000;
        using var release = new ManualResetEventSlim();
        var builds = 0;
        var cache = new StateFrameCache(() =>
        {
            var n = Interlocked.Increment(ref builds);
            if (n == 2) release.Wait();
            return new { n };
        }, Web, maxAgeMs: 0, clock: () => Interlocked.Read(ref clock), stuckMs: 50);
        cache.Get(1);
        var hung = Task.Factory.StartNew(() => cache.Get(1), TaskCreationOptions.LongRunning);
        await WaitUntil(() => Volatile.Read(ref builds) == 2);
        var waits = 0;
        cache.Waiting = () => Interlocked.Increment(ref waits);

        // an event was emitted: the last frame carries an older counter, so it waits for the build in progress...
        var newer = Task.Factory.StartNew(() => cache.Get(2), TaskCreationOptions.LongRunning);
        await WaitUntil(() => Volatile.Read(ref waits) > 0);
        Assert.False(newer.IsCompleted);
        Assert.Equal(2, Volatile.Read(ref builds)); // waiting, not building
        // ...but only until that build counts as stuck: then it builds its own
        Interlocked.Add(ref clock, 50);
        Assert.Contains("\"n\":3", await newer.WaitAsync(TimeSpan.FromSeconds(10)));
        release.Set();
        await hung;
    }

    private static async Task WaitUntil(Func<bool> done)
    {
        for (var i = 0; i < 1000 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }
}
