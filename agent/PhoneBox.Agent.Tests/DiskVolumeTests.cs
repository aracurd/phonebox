using PhoneBox.Agent;
using Xunit;

/// <summary>Which mounted volumes the System widgets list on Linux and macOS.</summary>
public sealed class DiskVolumeTests
{
    [Theory]
    [InlineData("/", true)]
    [InlineData("/home", true)]
    [InlineData("/media/miki/Games", true)]          // Ubuntu's udisks mounts
    [InlineData("/run/media/ana/Games", true)]       // Fedora, Arch, openSUSE, Bazzite
    [InlineData("/var/home", true)]                  // Fedora Silverblue / Kinoite, Bazzite
    [InlineData("/var/mnt/storage", true)]
    [InlineData("/var/mnt", true)]                   // a disk mounted at /mnt itself (Silverblue: /mnt -> /var/mnt)
    [InlineData("/var/mntx", false)]
    [InlineData("/mnt/data", true)]
    [InlineData("/data", true)]
    [InlineData("/Volumes/External", true)]          // macOS
    [InlineData("/snap/firefox/7423", false)]
    [InlineData("/boot", false)]
    [InlineData("/var/lib/docker", false)]
    [InlineData("/var", false)]
    [InlineData("/run/user/1000", false)]
    [InlineData("/mnt/c", false)]                    // WSL's Windows drive
    [InlineData("/mnt/c/Users", false)]
    [InlineData("/mnt/cache", true)]
    [InlineData("/mnt/c2", true)]
    [InlineData("/mnt/wslg/distro", false)]
    [InlineData("/var/homework", false)]
    [InlineData("", false)]
    public void RealVolumesAreListed(string mount, bool listed) => Assert.Equal(listed, SystemMonitor.ListedVolume(mount));

    [Theory]
    [InlineData(@"C:\", @"C:\", true)]
    [InlineData(@"D:\", @"D:\", true)]                // Windows installed on D:
    [InlineData(@"C:\", @"D:\", false)]
    [InlineData(@"d:\", @"D:\", true)]
    [InlineData("/", "/", true)]
    [InlineData("/home", "/", false)]
    [InlineData(@"C:\", "", false)]                   // the system directory could not be read
    public void TheSystemVolumeIsMarked(string root, string systemRoot, bool system) =>
        Assert.Equal(system, SystemMonitor.IsSystemVolume(root, systemRoot));

    [Theory]
    [InlineData("/mnt/a/data", false, "/mnt/a/data")]
    [InlineData("/mnt/b/data/", false, "/mnt/b/data")] // two mounts, one short label ("data"), two ids
    [InlineData("/Volumes/External", false, "/Volumes/External")]
    [InlineData(@"/Volumes/data\", false, @"/Volumes/data\")] // trailing backslash is a valid character on Unix
    [InlineData("/", false, "/")]
    [InlineData(@"C:\", true, "C:")]
    [InlineData(@"D:\", true, "D:")]
    public void TheIdIsTheFullPathWithoutATrailingSeparator(string path, bool isWindows, string id) =>
        Assert.Equal(id, SystemMonitor.DiskId(path, isWindows));

    [Fact]
    public void OnlyTheSystemVolumeCarriesTheMark()
    {
        var web = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        Assert.Equal("""{"name":"D:","usedGb":1,"totalGb":2,"isSystem":true}""", System.Text.Json.JsonSerializer.Serialize(new DiskInfo("D:", 1, 2, true), web));
        Assert.Equal("""{"name":"E:","usedGb":1,"totalGb":2}""", System.Text.Json.JsonSerializer.Serialize(new DiskInfo("E:", 1, 2), web));
    }

    [Fact]
    public void ADiskCarriesItsFullPathAsIdAlongsideTheShortLabel()
    {
        var web = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        Assert.Equal("""{"name":"data","usedGb":1,"totalGb":2,"id":"/mnt/a/data"}""",
            System.Text.Json.JsonSerializer.Serialize(new DiskInfo("data", 1, 2, false, "/mnt/a/data"), web));
        Assert.Equal("""{"name":"data","usedGb":1,"totalGb":2,"id":"/mnt/b/data"}""",
            System.Text.Json.JsonSerializer.Serialize(new DiskInfo("data", 1, 2, false, "/mnt/b/data"), web));
    }

    // A computer with two 1 TB disks, one of them also bind-mounted, and a btrfs filesystem with two subvolumes
    private const string MountInfo = """
        22 1 259:2 / / rw,relatime shared:1 - ext4 /dev/nvme0n1p2 rw
        30 22 8:17 / /mnt/backup rw,relatime shared:5 - ext4 /dev/sdb1 rw
        31 22 8:33 / /mnt/games rw,relatime shared:6 - ext4 /dev/sdc1 rw
        32 22 8:17 /photos /data/photos rw,relatime shared:5 - ext4 /dev/sdb1 rw
        33 22 0:45 /@home /home rw,relatime shared:7 - btrfs /dev/sdd1 rw,subvol=/@home
        34 22 0:45 /@media /mnt/media rw,relatime shared:8 - btrfs /dev/sdd1 rw,subvol=/@media
        35 22 8:49 / /media/ana/My\040Disk rw,relatime shared:9 - exfat /dev/sde1 rw
        """;

    private const long Tb = 1L << 40, Gb = 1L << 30;

    private static List<string> Listed(Func<string, string?> identity, params (string, long, long)[] volumes) =>
        SystemMonitor.DistinctVolumes(volumes, identity).Select(v => v.Name).ToList();

    [Fact]
    public void TwoDisksOfTheSameSizeAndFreeSpaceAreBothListed()
    {
        var devices = VolumeIdentity.MountDevices(MountInfo);
        Assert.Equal(["/mnt/backup", "/mnt/games"],
            Listed(m => devices.GetValueOrDefault(m), ("/mnt/backup", Tb, 300 * Gb), ("/mnt/games", Tb, 300 * Gb + 5)));
    }

    [Fact]
    public void ABindMountAndBtrfsSubvolumesAreListedOnce()
    {
        var devices = VolumeIdentity.MountDevices(MountInfo);
        // the bind mount shows the whole disk's numbers; the subvolumes share the btrfs filesystem's space
        Assert.Equal(["/mnt/backup", "/home"], Listed(m => devices.GetValueOrDefault(m),
            ("/mnt/backup", Tb, 300 * Gb), ("/data/photos", Tb, 300 * Gb), ("/home", 2 * Tb, Tb), ("/mnt/media", 2 * Tb, Tb)));
    }

    [Fact]
    public void AVolumeMountedTwiceIsListedOnce()
    {
        var devices = VolumeIdentity.MountDevices(MountInfo + "\n40 22 8:33 / /media/ana/games rw - ext4 /dev/sdc1 rw\n");
        Assert.Equal(["/mnt/games"], Listed(m => devices.GetValueOrDefault(m), ("/mnt/games", Tb, 10 * Gb), ("/media/ana/games", Tb, 10 * Gb)));
    }

    [Fact]
    public void MountPointsAreUnescapedAndTheLastMountOverAPointWins()
    {
        var devices = VolumeIdentity.MountDevices(MountInfo + "\n41 30 8:65 / /mnt/backup rw - ext4 /dev/sdf1 rw\n");
        Assert.Equal("8:49", devices["/media/ana/My Disk"]);
        Assert.Equal("8:65", devices["/mnt/backup"]);
        // a mount moved over a newer one: its record comes first, and it is still the visible one (#2255)
        var moved = VolumeIdentity.MountDevices("""
            22 1 259:2 / / rw - ext4 /dev/nvme0n1p2 rw
            20 22 8:17 / /mnt/b rw - ext4 /dev/sdb1 rw
            50 22 8:33 / /mnt/b rw - ext4 /dev/sdc1 rw
            51 22 8:33 / /mnt/c rw - ext4 /dev/sdc1 rw
            """.Replace("20 22 8:17", "20 50 8:17"));
        Assert.Equal("8:17", moved["/mnt/b"]);
        Assert.Equal("8:33", moved["/mnt/c"]);
        // a namespace root that is its own parent keeps its identity, so the same filesystem elsewhere is one row (#2255)
        var selfRoot = VolumeIdentity.MountDevices("22 22 8:17 / / rw - ext4 /dev/sda1 rw\n40 22 8:17 / /mnt/root rw - ext4 /dev/sda1 rw");
        Assert.Equal("8:17", selfRoot["/"]);
        Assert.Equal(["/"], Listed(m => selfRoot.GetValueOrDefault(m), ("/", Tb, 300 * Gb), ("/mnt/root", Tb, 300 * Gb + 5)));
        // two mounts at one point that name no single top (a broken record): left to the size
        Assert.False(VolumeIdentity.MountDevices("30 22 8:17 / /mnt/x rw - ext4 a rw\n31 22 8:33 / /mnt/x rw - ext4 b rw").ContainsKey("/mnt/x"));
        Assert.Equal(@"a\b c", VolumeIdentity.Unescape(@"a\134b\040c"));
        Assert.Equal(@"end\04", VolumeIdentity.Unescape(@"end\04")); // cut short: kept as it is
    }

    [Fact]
    public void WithoutAnIdentityTheSizeDecidesAsBefore()
    {
        // mountinfo unreadable (or statfs failing on macOS): same total and free GB is one volume, as before #2193
        Assert.Equal(["/mnt/a", "/mnt/c"], Listed(_ => null, ("/mnt/a", Tb, 300 * Gb), ("/mnt/b", Tb, 300 * Gb + 5), ("/mnt/c", Tb, 200 * Gb)));
        // a volume missing from the list falls back alone; the others still use their identity
        var devices = VolumeIdentity.MountDevices(MountInfo);
        Assert.Equal(["/mnt/backup", "/mnt/games", "/mnt/new"], Listed(m => devices.GetValueOrDefault(m),
            ("/mnt/backup", Tb, 300 * Gb), ("/mnt/games", Tb, 300 * Gb), ("/mnt/new", Tb, 300 * Gb)));
    }

    [Theory]
    [InlineData("/System/Volumes/Data")]   // macOS: / and its APFS system volumes give one row, the root's
    [InlineData("/System/Volumes/Preboot")]
    [InlineData("/System/Volumes/VM")]
    [InlineData("/System/Volumes/Update")]
    public void MacSystemVolumesAreNotListedBesideTheRoot(string mount) => Assert.False(SystemMonitor.ListedVolume(mount));

    [Fact]
    public void TheRootAndItsSystemVolumesGiveOneRowOnMacOs()
    {
        // each APFS volume has its own fsid, and they all report the container's space: only / is listed
        var fsid = new Dictionary<string, string> { ["/"] = "16777234:26", ["/System/Volumes/Data"] = "16777234:27", ["/Volumes/USB"] = "16777240:41" };
        var volumes = new[] { ("/", 500 * Gb, 200 * Gb), ("/System/Volumes/Data", 500 * Gb, 200 * Gb), ("/Volumes/USB", 500 * Gb, 200 * Gb) }
            .Where(v => SystemMonitor.ListedVolume(v.Item1)).ToArray();
        Assert.Equal(["/", "/Volumes/USB"], Listed(m => fsid.GetValueOrDefault(m), volumes));
    }

    [Fact]
    public void TheIdentityReaderNeverThrows()
    {
        var read = VolumeIdentity.Reader();
        var root = read("/");
        // the real call: mountinfo on Linux, statfs on macOS (the struct layout, on the runner's architecture)
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()) Assert.False(string.IsNullOrEmpty(root));
        else Assert.Null(root);
        Assert.Null(read(OperatingSystem.IsWindows() ? @"Z:\no\such\mount" : "/no/such/mount"));
    }
}
