using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

[CollectionDefinition("Approval request expiry", DisableParallelization = true)]
public sealed class ApprovalExpiryCollection { }

[Collection("Approval request expiry")]
public sealed class ApprovalExpiryTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public long Now = 100_000;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(Now);
    }
    private readonly Clock _clock = new();
    private readonly long _phone = Interlocked.Read(ref ApprovalStore.PhoneLastSeen);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pb-approval-expiry-" + Guid.NewGuid().ToString("N"));
    private readonly PushStore _events;
    private readonly ApprovalStore _store;

    public ApprovalExpiryTests()
    {
        Directory.CreateDirectory(_dir);
        _events = new PushStore(NullLogger<PushStore>.Instance, Path.Combine(_dir, "events.json"));
        _store = new ApprovalStore(_events, NullLogger<ApprovalStore>.Instance, _clock);
        Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, long.MaxValue);
    }
    private Approval Request(long expires) => new("test", "test", "s", "p", "/work/p", "tool", "detail", null, _clock.Now, expires);

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public async Task AnAlreadyExpiredRequestIsNotOfferedToThePhone(int delta)
    {
        var pending = _store.AskAsync(Request(_clock.Now + delta), default);
        Assert.Empty(_store.Snapshot());
        Assert.False(_store.Decide("test", "allow"));
        Assert.Null(await pending);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ADecisionMustArriveStrictlyBeforeTheRequestExpires(int delta)
    {
        using var abort = new CancellationTokenSource();
        var pending = _store.AskAsync(Request(130_000), abort.Token);
        Assert.Single(_store.Snapshot());
        _clock.Now = 130_000 + delta;
        var accepted = _store.Decide("test", "allow");
        Assert.Equal(delta < 0, accepted);
        if (!accepted) abort.Cancel();
        Assert.Equal(delta < 0 ? "allow" : null, await pending);
        Assert.Empty(_store.Snapshot());
    }

    [Fact]
    public async Task ASupersededOfferDoesNotEmitApprovalDoneForItsReplacement()
    {
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();
        var ask1 = _store.AskAsync(Request(160_000), first.Token);
        var ask2 = _store.AskAsync(Request(170_000), second.Token);
        var seqAfterReoffer = _events.Seq;

        first.Cancel();
        Assert.Null(await ask1);
        Assert.DoesNotContain(_events.Since(seqAfterReoffer), e => e.Kind == "approval-done");

        Assert.True(_store.Decide("test", "allow"));
        Assert.Equal("allow", await ask2);
        Assert.Single(_events.Since(seqAfterReoffer), e => e.Kind == "approval-done");
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, _phone);
        _events.Dispose();
        Directory.Delete(_dir, recursive: true);
    }
}
