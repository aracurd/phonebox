using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;
using static PhoneBox.Agent.BatteryMonitor;
using static PhoneBox.Agent.BatteryMonitor.LinuxReceiverReader;
using static PhoneBox.Agent.BatteryMonitor.LinuxReceiverReader.Model;

public sealed class LinuxReceiverTests(Xunit.Abstractions.ITestOutputHelper output)
{
    // Fedora USB captures, 373b:1085 and 3554:fa09.
    private const string Mouse = "08040000000219000e28000000000000f8";
    private const string Keyboard = "134a0100026201000000000000000000000000c3";
    // Fedora 45, 3537:100b, XInput over the wireless receiver.
    private const string Wireless = "12818182810f0000000064d7000e00050029005d00462f6b2100000000000000000000005a002f000300000000000000000000000000818182810f0000000000";
    // vdemonchy/cyclone2-linux, 3ea3249, internal/protocol/protocol_test.go,
    // TestParseBatteryRealChargingFrames (XInput cable unplugged and plugged).
    private const string Controller = "12808080800f00000000ec6300feff00000700d200582083ff000000000000000000000064003f250005003a00342500000000000000808080800f0000000000";
    private const string Plugged = "12808080800f0000000092e900fdff00000900c7005a2085ff00000000000000000000016400021b263f00002c1300000000000000007f8080800f0000000000";

    [Fact]
    public void CapturedLevelsAndCableState()
    {
        Assert.Equal(new DeviceBattery("GameSir Cyclone 2", 90, "controller", false), Decode(Cyclone, false, Convert.FromHexString(Wireless)));
        Assert.Equal(new DeviceBattery("VXE R1", 25, "mouse", false), Decode(Vxe, false, Convert.FromHexString(Mouse)));
        Assert.Equal(new DeviceBattery("AULA F75", 98, "keyboard", null), Decode(Aula, false, Convert.FromHexString(Keyboard)));
        Assert.Equal(new DeviceBattery("GameSir Cyclone 2", 100, "controller", false), Decode(Cyclone, false, Convert.FromHexString(Controller)));
        Assert.Equal(new DeviceBattery("GameSir Cyclone 2", 100, "controller", true), Decode(Cyclone, false, Convert.FromHexString(Plugged)));
    }

    [Fact]
    public void RejectMalformedReplies()
    {
        foreach (var (model, hex) in new[] { (Vxe, Mouse), (Aula, Keyboard), (Cyclone, Controller) })
        {
            var data = Convert.FromHexString(hex);
            Assert.Null(Decode(model, false, data[..^1]));
            Assert.Null(Decode(model, false, [.. data, 0]));
            Assert.Null(Decode(model, true, data));
            data[0] ^= 2;
            Assert.Null(Decode(model, false, data));
            data[0] ^= 2;
            if (model == Cyclone)
            {
                foreach (var index in new[] { 35, 36, 37 })
                {
                    data[index] = 255;
                    Assert.Null(Decode(model, false, data));
                    data[index] = Convert.FromHexString(hex)[index];
                }
            }
            else
            {
                data[^1]++;
                Assert.Null(Decode(model, false, data));
            }
        }
    }

    [Fact]
    public void OnlyStatusRequests()
    {
        Assert.Equal(Convert.FromHexString("080300000000000000000000000000004a"), Request(Vxe, true));
        Assert.Equal(Convert.FromHexString("0804000000000000000000000000000049"), Request(Vxe, false));
        Assert.Equal(Convert.FromHexString("130701000000000000000000000000000000001b"), Request(Aula, true));
        Assert.Equal(Convert.FromHexString("134a01000000000000000000000000000000005e"), Request(Aula, false));
        var request = new byte[64];
        request[0] = 15;
        request[1] = 3;
        Assert.Equal(request, Request(Cyclone, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => Request(Cyclone, true));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("null", false)]
    [InlineData("1", false)]
    [InlineData("\"true\"", false)]
    public void OnlyExplicitTrueEnablesQueries(string value, bool expected)
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<BatteriesConfig>(
            $$"""{"LinuxReceivers":{{value}}}""");
        Assert.Equal(expected, settings!.LinuxReceivers);
    }

    [Fact]
    public void DisabledByDefaultAndMissingRootIsHarmless()
    {
        Assert.False(new BatteriesConfig().LinuxReceivers);
        var reader = new LinuxReceiverReader();
        Assert.Empty(reader.Scan(() => false, null!));
        Assert.Empty(reader.Scan(() => true, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())));
    }

    [Fact]
    public void BackoffIsPerReceiverAndResetsOnSuccess()
    {
        var reader = new LinuxReceiverReader();
        long now = 0;
        foreach (int minutes in new[] { 1, 2, 4, 5, 5 })
        {
            reader.Record("a", Vxe, now, false);
            Assert.True(reader.Due("b", Vxe, now));
            Assert.True(reader.Due("a", Aula, now));
            now += minutes * 60_000;
            Assert.False(reader.Due("a", Vxe, now - 1));
            Assert.True(reader.Due("a", Vxe, now));
        }
        reader.Record("a", Vxe, now, true);
        reader.Record("a", Vxe, now, false);
        Assert.True(reader.Due("a", Vxe, now + 60_000));
    }

    [Fact]
    public void AStalledWriteBacksOffEvenWhenTheScanRanOutOfTime()
    {
        var reader = new LinuxReceiverReader();
        // out of time without a stall: the receiver was not fairly asked, so it is asked again at once
        reader.Finish("a", Vxe, 3_000, 3_000, answered: false, stalled: false);
        Assert.True(reader.Due("a", Vxe, 3_000));
        // its write stalled past the budget: backed off for a minute, as a receiver that does not answer
        reader.Finish("a", Vxe, 8_000, 3_000, answered: false, stalled: true);
        Assert.False(reader.Due("a", Vxe, 8_000 + 59_999));
        Assert.True(reader.Due("a", Vxe, 8_000 + 60_000));
        // with time left, a receiver that does not answer is backed off, as before
        reader.Finish("b", Aula, 1_000, 3_000, answered: false, stalled: false);
        Assert.False(reader.Due("b", Aula, 1_000));
    }

    [Fact]
    public void TheCableFlagMeansChargingUntilFull()
    {
        // The capture above with the cable flag (byte 7) set and the checksum recomputed: no capture with the cable in
        // is public, and vxe-control reads the flag the same way (charging = wired && level < 100).
        Assert.Equal(new DeviceBattery("VXE R1", 25, "mouse", true),
            Decode(Vxe, false, Convert.FromHexString("08040000000219010e28000000000000f7")));
        Assert.Equal(new DeviceBattery("VXE R1", 100, "mouse", false),
            Decode(Vxe, false, Convert.FromHexString("08040000000264010e28000000000000ac")));
    }

    [Fact]
    public void TurningTheSwitchOffDropsTheReadingsAndAnEarlierScanStaysOut()
    {
        var path = Path.Combine(Path.GetTempPath(), $"linux-receivers-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """{ "batteries": { "linuxReceivers": true } }""");
        try
        {
            var monitor = new BatteryMonitor(NullLogger<BatteryMonitor>.Instance, new ConfigStore(path));
            Assert.True(monitor.LinuxReceiversEnabled());
            var reading = new DeviceBattery("VXE R1", 25, "mouse", false);
            var session = monitor.LinuxSession();
            monitor.PublishLinuxScan([reading], session);
            Assert.Equal([reading], monitor.LinuxReceiverReadings);
            // settings saved with the switch off (off by default)
            monitor.OnSettingsReplaced(new AgentConfig());
            Assert.Empty(monitor.LinuxReceiverReadings);
            // a scan begun before the switch went off publishes nothing, even with the switch on again
            monitor.PublishLinuxScan([reading], session);
            Assert.Empty(monitor.LinuxReceiverReadings);
            // a scan of the new session does
            monitor.PublishLinuxScan([reading], monitor.LinuxSession());
            Assert.Equal([reading], monitor.LinuxReceiverReadings);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AReceiverGivenTheSameHidrawNameLaterStartsWithoutTheBackOff()
    {
        if (OperatingSystem.IsWindows()) return; // sysfs-style directory links: Windows needs rights to make them
        var root = Path.Combine(Path.GetTempPath(), $"linux-receivers-{Guid.NewGuid():N}");
        var classDir = Path.Combine(root, "class");
        var first = Path.Combine(root, "devices", "0003:373B:1085.0005", "hidraw", "hidraw0");
        var second = Path.Combine(root, "devices", "0003:373B:1085.0006", "hidraw", "hidraw0");
        try
        {
            Directory.CreateDirectory(first);
            Directory.CreateDirectory(second);
            Directory.CreateDirectory(classDir);
            var node = Path.Combine(classDir, "hidraw0");
            Directory.CreateSymbolicLink(node, first);
            var reader = new LinuxReceiverReader();
            var id = LinuxReceiverReader.Instance(node);
            Assert.NotEqual(node, id);
            reader.Record(id, Vxe, 0, answered: false);
            reader.Scan(() => true, classDir); // the same receiver is still there: its back-off stays
            Assert.False(reader.Due(id, Vxe, 0));
            // unplugged, and another one plugged in gets the same name (remove the link only, not its target)
            File.Delete(node);
            Directory.CreateSymbolicLink(node, second);
            reader.Scan(() => true, classDir);
            Assert.True(reader.Due(LinuxReceiverReader.Instance(node), Vxe, 0)); // the new receiver does not wait
            Assert.True(reader.Due(id, Vxe, 0)); // the earlier one's record is gone
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task SavingTheSwitchOffThroughTheStoreDropsTheReadings()
    {
        var path = Path.Combine(Path.GetTempPath(), $"linux-receivers-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """{"batteries":{"linuxReceivers":true}}""");
        try
        {
            var store = new ConfigStore(path);
            var monitor = new BatteryMonitor(NullLogger<BatteryMonitor>.Instance, store);
            await monitor.StartAsync(CancellationToken.None);
            var reading = new DeviceBattery("VXE R1", 25, "mouse", false);
            var session = monitor.LinuxSession();
            monitor.PublishLinuxScan([reading], session);
            Assert.Equal([reading], monitor.LinuxReceiverReadings);
            // ExecuteAsync runs as its own task and may not have subscribed yet: save again until the readings go
            var until = Environment.TickCount64 + 5000;
            while (monitor.LinuxReceiverReadings.Count > 0 && Environment.TickCount64 < until)
            {
                Assert.Null(store.Save("""{"batteries":{"linuxReceivers":false}}"""));
                await Task.Delay(20);
            }
            Assert.Empty(monitor.LinuxReceiverReadings);
            Assert.Null(store.Save("""{"batteries":{"linuxReceivers":true}}"""));
            monitor.PublishLinuxScan([reading], session); // begun before the switch went off
            Assert.Empty(monitor.LinuxReceiverReadings);
            monitor.PublishLinuxScan([reading], monitor.LinuxSession());
            Assert.Equal([reading], monitor.LinuxReceiverReadings);
            await monitor.StopAsync(CancellationToken.None);
            // no longer listening: turning the switch off now leaves the readings
            Assert.Null(store.Save("""{"batteries":{"linuxReceivers":false}}"""));
            Assert.Equal([reading], monitor.LinuxReceiverReadings);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ConnectedReceivers()
    {
        if (Environment.GetEnvironmentVariable("PHONEBOX_TEST_RECEIVERS") != "1") return;
        var devices = new LinuxReceiverReader().Scan(() => true);
        foreach (var device in devices) output.WriteLine(device.ToString());
        Assert.NotEmpty(devices);
    }
}
