using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Xunit;

namespace PhoneBox.Agent.Tests;

/// <summary>
/// The loose ends of reading the Linux volume when pactl subscribe reports a change (#1774): a write does not overwrite a
/// newer reading, the watcher counts once pactl has subscribed, and a done action is not answered as a failed one.
/// </summary>
public class LinuxVolumeWatchTests
{
    [Fact]
    public void AReadingThatLandsWhileAWriteRunsIsNotOverwrittenWithTheLevelWritten()
    {
        long now = 1_000_000;
        var volume = 50;
        AudioControl? audio = null;
        audio = new AudioControl(() => new AudioSnapshot(Volatile.Read(ref volume), false), set: level =>
        {
            now += 1_000;                   // the earlier reading is now too old to be reused (900 ms)
            Volatile.Write(ref volume, 60); // another app sets 60 while the write runs...
            audio!.Current();               // ...and a read of it lands before the write returns
            return level;
        }, now: () => now);
        audio.Current();
        Assert.True(audio.SetVolume(20));
        Assert.Null(audio.KnownReading()); // not 20: which came last is unknown, so it is read again
        Assert.Equal(60, audio.Current()!.Volume);
    }

    [Fact]
    public void AWriteWithNoReadingMeanwhileIsRememberedAtOnce()
    {
        long now = 1_000_000;
        var audio = new AudioControl(() => new AudioSnapshot(50, false), set: level => level, now: () => now);
        audio.Current();
        Assert.True(audio.SetVolume(20));
        Assert.Equal(20, audio.KnownReading()!.Volume);
    }

    private sealed class Watch : IDisposable
    {
        public bool Disposed;
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public void AClientIsStartedBesidePactlSubscribeUntilItsFirstLine()
    {
        Action? heard = null;
        var probes = 0;
        var watch = new Watch();
        using var started = AudioControl.WithProbe(h => { heard = h; return watch; }, () => Interlocked.Increment(ref probes), tries: 100, everyMs: 10);
        Assert.NotNull(started);
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref probes) >= 2, TimeSpan.FromSeconds(10)));
        heard!(); // pactl reported the client: it listens
        Thread.Sleep(50); // a probe already under way may finish
        var after = Volatile.Read(ref probes);
        Thread.Sleep(200);
        Assert.Equal(after, Volatile.Read(ref probes)); // no more clients
        started!.Dispose();
        Assert.True(watch.Disposed);
    }

    [Fact]
    public void TheClientsStopAfterTheTriesOrWhenTheWatchStops_AndAWatchThatCannotStartStartsNone()
    {
        var probes = 0;
        using (var started = AudioControl.WithProbe(_ => new Watch(), () => Interlocked.Increment(ref probes), tries: 3, everyMs: 10))
        {
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref probes) == 3, TimeSpan.FromSeconds(10)));
            Thread.Sleep(100);
            Assert.Equal(3, Volatile.Read(ref probes)); // a server that reports no clients: not forever
        }

        probes = 0;
        var stopped = AudioControl.WithProbe(_ => new Watch(), () => Interlocked.Increment(ref probes), tries: 1000, everyMs: 10)!;
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref probes) >= 1, TimeSpan.FromSeconds(10)));
        stopped.Dispose();
        Thread.Sleep(50);
        var after = Volatile.Read(ref probes);
        Thread.Sleep(200);
        Assert.Equal(after, Volatile.Read(ref probes));

        probes = 0;
        Assert.Null(AudioControl.WithProbe(_ => null, () => Interlocked.Increment(ref probes), tries: 3, everyMs: 10));
        Thread.Sleep(100);
        Assert.Equal(0, Volatile.Read(ref probes));
    }

    [Fact]
    public void ADoneActionWhoseReadingFailedIsNotAnsweredAsAFailedOne()
    {
        var reads = 0;
        AudioSnapshot? Read() { reads++; return null; }
        Assert.IsType<NoContent>(VolumeReply.For(ok: true, Read, a => a)); // toggled, but the mute query failed
        Assert.IsType<JsonHttpResult<AudioSnapshot>>(VolumeReply.For(ok: true, () => new AudioSnapshot(30, true), a => a));
        Assert.IsType<BadRequest>(VolumeReply.For(ok: false, Read, a => a));
        Assert.Equal(1, reads); // a failed action reads nothing
    }
}
