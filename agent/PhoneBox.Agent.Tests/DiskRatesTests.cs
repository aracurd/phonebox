using PhoneBox.Agent;
using Xunit;

// Disk read and write speed as metrics (#1630): Linux's /proc/diskstats for each volume's device, Windows' LogicalDisk
// counters; read only while a panel shows them.
public sealed class DiskRatesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"phonebox-disk-rates-{Guid.NewGuid():N}");
    public DiskRatesTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    private const string Mounts = """
        22 1 259:2 / / rw,relatime shared:1 - ext4 /dev/nvme0n1p2 rw
        30 22 8:17 / /mnt/my\040data rw,relatime shared:9 - ext4 /dev/sdb1 rw
        31 22 0:45 / /home rw,relatime shared:10 - btrfs /dev/sda2 rw
        """;

    private static string Stats(long rootRead, long rootWritten, long dataRead) => $"""
         259       0 nvme0n1 100 0 {rootRead + 10} 0 50 0 {rootWritten + 10} 0 0 0 0
         259       2 nvme0n1p2 90 0 {rootRead} 0 40 0 {rootWritten} 0 0 0 0
           8      17 sdb1 7 0 {dataRead} 0 0 0 0 0 0 0 0
        """;

    [Fact]
    public void TheCountersAndTheMountsAreRead()
    {
        var stats = LinuxDiskRates.ParseDiskStats(Stats(1000, 2000, 30));
        Assert.Equal((1000L, 2000L), stats[(259, 2)]);
        Assert.Equal((30L, 0L), stats[(8, 17)]);
        var mounts = LinuxDiskRates.ParseMountInfo(Mounts);
        Assert.Equal((259, 2), mounts["/"]);
        Assert.Equal((8, 17), mounts["/mnt/my data"]); // \040 is a space
        Assert.Equal((0, 45), mounts["/home"]);
    }

    [Fact]
    public void ASpeedIsTheSectorsBetweenTwoReadingsTimes512_AndAResetCounterGivesNone()
    {
        Assert.Equal((512_000.0, 1_024_000.0), LinuxDiskRates.Rate((0, 0), (2000, 4000), 2));
        Assert.Null(LinuxDiskRates.Rate((5000, 0), (10, 0), 1)); // the device came back: counting from 0 again
    }

    [Fact]
    public void EachVolumeGetsItsOwnDevicesSpeed_AVirtualDeviceNone()
    {
        var files = new Dictionary<string, string> { ["/proc/self/mountinfo"] = Mounts, ["/proc/diskstats"] = Stats(1000, 2000, 30) };
        var now = 1_000_000L;
        var rates = new LinuxDiskRates(p => files.GetValueOrDefault(p), () => now);
        DiskInfo[] disks = [new("/", 10, 100, true, "/"), new("my data", 5, 50, false, "/mnt/my data"), new("home", 1, 10, false, "/home")];
        Assert.Null(rates.Sample(disks)); // the first reading only starts counting
        files["/proc/diskstats"] = Stats(1000 + 4000, 2000 + 2000, 30 + 2000);
        now += 2000;
        var r = rates.Sample(disks)!;
        Assert.Equal((1_024_000.0, 512_000.0), r["/"]);
        Assert.Equal((512_000.0, 0.0), r["/mnt/my data"]);
        Assert.False(r.ContainsKey("/home")); // btrfs's 0:45 has no line in /proc/diskstats
    }

    [Fact]
    public void TheSpeedsGoWithTheirVolumes()
    {
        DiskInfo[] disks = [new("C:", 10, 100, true, "C:"), new("D:", 5, 50, false, "D:")];
        var merged = SystemMonitor.Merge(disks, new Dictionary<string, (double, double)> { ["C:"] = (1500.4, 20.6) });
        Assert.Equal((1500.0, 21.0), (merged[0].ReadBps, merged[0].WriteBps));
        Assert.Null(merged[1].ReadBps);
        Assert.Same(disks, SystemMonitor.Merge(disks, null));
    }

    private AgentConfig Config(string widgets, bool enabled = true)
    {
        var path = Path.Combine(_dir, $"config-{Guid.NewGuid():N}.json");
        // a page of its own next to an enabled one: with every page off, the settings turn the first one on again
        File.WriteAllText(path, $$"""{"pages":[{"id":"home","enabled":true,"widgets":[]},{"id":"p","enabled":{{(enabled ? "true" : "false")}},"widgets":{{widgets}}}]}""");
        return new ConfigStore(path).Get();
    }

    [Fact]
    public void TheyAreReadOnlyWhileAPanelShowsThem()
    {
        var tile = Config("""[{"id":"t","type":"stat","x":0,"y":0,"w":2,"h":2,"options":{"metric":"diskread"}}]""");
        var chart = Config("""[{"id":"c","type":"chart","x":0,"y":0,"w":4,"h":2,"options":{"metrics":["cpu","diskwrite"]}}]""");
        var used = Config("""[{"id":"t","type":"stat","x":0,"y":0,"w":2,"h":2,"options":{"metric":"disk"}}]""");
        var off = Config("""[{"id":"t","type":"stat","x":0,"y":0,"w":2,"h":2,"options":{"metric":"diskread"}}]""", enabled: false);
        Assert.True(DiskRates.Wanted(panelReading: true, tile));
        Assert.True(DiskRates.Wanted(panelReading: true, chart));
        Assert.False(DiskRates.Wanted(panelReading: false, tile)); // no panel reads the state
        Assert.False(DiskRates.Wanted(panelReading: true, used)); // used space only
        Assert.False(DiskRates.Wanted(panelReading: true, off)); // on a page that is off
    }
}
