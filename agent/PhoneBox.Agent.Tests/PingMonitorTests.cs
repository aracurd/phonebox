using PhoneBox.Agent;
using Xunit;

public sealed class PingMonitorTests
{
    private static void WithConfig(string json, Action<ConfigStore> check)
    {
        var path = Path.Combine(Path.GetTempPath(), "phonebox-ping-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, json);
        try { check(new ConfigStore(path)); }
        finally { File.Delete(path); File.Delete(path + ".bak"); }
    }

    [Fact]
    public void ExistingConfigsKeepPingingTheDefaultHost() => WithConfig("{}", store =>
        Assert.Equal(PingMonitor.DefaultHost, store.Get().Ping.Host));

    [Theory]
    [InlineData("""{"ping":{"host":""}}""", "")]
    [InlineData("""{"ping":{"host":null}}""", "")]
    [InlineData("""{"ping":{"host":"  192.168.1.1 "}}""", "192.168.1.1")]
    [InlineData("""{"ping":{"host":"bad host"}}""", PingMonitor.DefaultHost)]
    public void HostIsTrimmedEmptyMeansOffAndJunkFallsBack(string json, string expected) => WithConfig(json, store =>
        Assert.Equal(expected, store.Get().Ping.Host));

    [Theory]
    [InlineData("current.example", true)]
    [InlineData("next.example", false)]
    [InlineData("", false)]
    public void ChangingTheTargetImmediatelyHidesPreviousMeasurements(string newHost, bool visible) =>
        WithConfig("""{"ping":{"host":"current.example"},"pages":[""" + StatPing + "]}", store =>
        {
            var monitor = new PingMonitor(store);
            monitor.Sample(12, "current.example");
            Assert.Equal("current.example", monitor.Snapshot()?.Host);

            Assert.Null(store.Save("{\"ping\":{\"host\":\"" + newHost + "\"},\"pages\":[" + StatPing + "]}"));
            monitor.Sample(15, "current.example"); // an already-started old probe completes after the save
            var actual = monitor.Snapshot()?.Host;
            var expected = visible ? "current.example" : null;
            Assert.True(actual == expected, $"EXPECTED: {expected ?? "no snapshot"} | ACTUAL: {actual ?? "no snapshot"}");
        });

    [Fact]
    public async Task AnEmptyHostSendsNothingAndClearsTheSnapshot()
    {
        var path = Path.Combine(Path.GetTempPath(), "phonebox-ping-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, """{"ping":{"host":""}}""");
        try
        {
            var monitor = new PingMonitor(new ConfigStore(path));
            monitor.Sample(12, "stale"); // as if a host had been set before
            using var cts = new CancellationTokenSource();
            await monitor.StartAsync(cts.Token);
            // .NET 10 runs ExecuteAsync on a thread-pool thread, so the first pass (which clears the old host's
            // snapshot) has no fixed start time; a busy CI machine took longer than a fixed 300 ms
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (monitor.Snapshot() is not null && DateTime.UtcNow < deadline) await Task.Delay(20);
            Assert.Null(monitor.Snapshot());
            await monitor.StopAsync(CancellationToken.None);
        }
        finally { File.Delete(path); }
    }

    private const string StatPing = """{"id":"p","title":"P","widgets":[{"id":"w","type":"stat","x":0,"y":0,"w":3,"h":2,"options":{"metric":"ping"}}]}""";

    [Theory]
    [InlineData("""{"pages":[{"id":"p","title":"P","widgets":[{"id":"w","type":"stat","x":0,"y":0,"w":3,"h":2,"options":{"metric":"ping"}}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"p","title":"P","widgets":[{"id":"w","type":"stat","x":0,"y":0,"w":3,"h":2,"options":{"metric":"net"}}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"p","title":"P","widgets":[{"id":"w","type":"gauge","x":0,"y":0,"w":3,"h":2,"options":{"metric":"ping"}}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"p","title":"P","widgets":[{"id":"w","type":"chart","x":0,"y":0,"w":6,"h":3,"options":{"metrics":["cpu","ping"]}}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"p","title":"P","widgets":[{"id":"w","type":"chart","x":0,"y":0,"w":6,"h":3,"options":{"metrics":["down","up"]}}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"p","title":"P","widgets":[{"id":"w","type":"html","x":0,"y":0,"w":6,"h":3,"options":{}}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"p","title":"P","widgets":[{"id":"s","type":"stack","x":0,"y":0,"w":6,"h":3,"options":{"widgets":[{"id":"c","type":"stat","enabled":true,"options":{"metric":"ping"}}]}}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"c","title":"C","widgets":[{"id":"k","type":"clock","x":0,"y":0,"w":4,"h":3}]}],"rules":[{"id":"r","when":"ping-high","then":"shortcut","enabled":true}]}""", true)]
    [InlineData("""{"pages":[{"id":"c","title":"C","widgets":[{"id":"k","type":"clock","x":0,"y":0,"w":4,"h":3}]}]}""", false)] // the default layout (no pages, or none) has a network tile: it reads the ping
    [InlineData("""{"pages":[{"id":"p","title":"P","widgets":[{"id":"w","type":"stat","x":0,"y":0,"w":3,"h":2,"options":{"metric":"cpu"}}]}]}""", false)]
    [InlineData("""{"pages":[{"id":"p","title":"P","widgets":[{"id":"w","type":"chart","x":0,"y":0,"w":6,"h":3,"options":{"metrics":["cpu","ram"]}}]}]}""", false)]
    [InlineData("""{"pages":[{"id":"c","title":"C","widgets":[{"id":"k","type":"clock","x":0,"y":0,"w":4,"h":3}]},{"id":"p","title":"P","enabled":false,"widgets":[{"id":"w","type":"stat","x":0,"y":0,"w":3,"h":2,"options":{"metric":"ping"}}]}]}""", false)]
    [InlineData("""{"pages":[{"id":"p","title":"P","widgets":[{"id":"s","type":"stack","x":0,"y":0,"w":6,"h":3,"options":{"widgets":[{"id":"c","type":"stat","enabled":false,"options":{"metric":"ping"}}]}}]}]}""", false)]
    [InlineData("""{"pages":[{"id":"c","title":"C","widgets":[{"id":"k","type":"clock","x":0,"y":0,"w":4,"h":3}]}],"rules":[{"id":"r","when":"ping-high","then":"shortcut","enabled":false}]}""", false)]
    public void OnlyWhatShowsThePingOrUsesItIsAReader(string json, bool reads) => WithConfig(json, store =>
        Assert.Equal(reads, store.Get().ShowsPing()));

    [Fact]
    public void ReaderRemovedAndBackBeforeTheLoopLooksStillDropsTheOldSamples() =>
        WithConfig("{\"ping\":{\"host\":\"h.example\"},\"pages\":[" + StatPing + "]}", store =>
        {
            var monitor = new PingMonitor(store);
            monitor.Sample(12, "h.example");
            Assert.Equal(12, monitor.Snapshot()?.AvgMs);
            Assert.Null(store.Save("{\"ping\":{\"host\":\"h.example\"},\"pages\":[{\"id\":\"c\",\"title\":\"C\",\"widgets\":[{\"id\":\"k\",\"type\":\"clock\",\"x\":0,\"y\":0,\"w\":4,\"h\":3}]}]}"));
            Assert.Null(monitor.Snapshot()); // the panel asks: nothing reads it, and the samples go
            Assert.Null(store.Save("{\"ping\":{\"host\":\"h.example\"},\"pages\":[" + StatPing + "]}"));
            monitor.Sample(20, "h.example");
            Assert.Equal(20, monitor.Snapshot()?.AvgMs); // not 16: the sample from before the gap is gone
        });

    [Fact]
    public void APluginThatReadsThePingIsAReaderWhileItIsOn()
    {
        var cfg = new AgentConfig();
        cfg.Plugins["p"] = new PluginApproval { Enabled = true, Reads = new PluginReads { State = ["pc"] } };
        Assert.False(cfg.ShowsPing());
        cfg.Plugins["p"].Reads.State.Add("ping");
        Assert.True(cfg.ShowsPing());
        cfg.Plugins["p"].Enabled = false;
        Assert.False(cfg.ShowsPing());
    }

    [Fact]
    public async Task NothingIsPingedUntilSomethingShowsItAndTheSamplesGoWhenItIsGone()
    {
        var path = Path.Combine(Path.GetTempPath(), "phonebox-ping-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, """{"ping":{"host":"192.0.2.1"},"pages":[{"id":"c","title":"C","widgets":[{"id":"k","type":"clock","x":0,"y":0,"w":4,"h":3}]}]}""");
        try
        {
            var store = new ConfigStore(path);
            var sent = 0;
            var monitor = new PingMonitor(store) { PingOverride = _ => { Interlocked.Increment(ref sent); return Task.FromResult<double?>(12); } };
            using var cts = new CancellationTokenSource();
            await monitor.StartAsync(cts.Token);
            await Task.Delay(1500);
            Assert.Equal(0, Volatile.Read(ref sent));
            Assert.Null(monitor.Snapshot());

            // a widget that shows it: the first value within a few seconds
            Assert.Null(store.Save("{\"ping\":{\"host\":\"192.0.2.1\"},\"pages\":[" + StatPing + "]}"));
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (monitor.Snapshot() is null && DateTime.UtcNow < deadline) await Task.Delay(50);
            Assert.Equal(12, monitor.Snapshot()?.Ms);

            // gone again: no value, and nothing more is sent
            Assert.Null(store.Save("""{"ping":{"host":"192.0.2.1"},"pages":[{"id":"c","title":"C","widgets":[{"id":"k","type":"clock","x":0,"y":0,"w":4,"h":3}]}]}"""));
            Assert.Null(monitor.Snapshot());
            await Task.Delay(1500);
            var after = Volatile.Read(ref sent);
            await Task.Delay(6000);
            Assert.Equal(after, Volatile.Read(ref sent));
            Assert.Null(monitor.Snapshot());
            await monitor.StopAsync(CancellationToken.None);
        }
        finally { File.Delete(path); File.Delete(path + ".bak"); }
    }
}
