using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

// The disk temperature metric (#1630): LibreHardwareMonitor's storage devices matched to a volume by drive number and
// model on Windows, the disk's nvme or drivetemp hwmon on Linux; only for the drives a widget shows.
public sealed class DiskTempsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"phonebox-disk-temps-{Guid.NewGuid():N}");
    public DiskTempsTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    private AgentConfig Config(string widgets, bool enabled = true)
    {
        var path = Path.Combine(_dir, $"config-{Guid.NewGuid():N}.json");
        // a page of its own next to an enabled one: with every page off, the settings turn the first one on again
        File.WriteAllText(path, $$"""{"pages":[{"id":"home","enabled":true,"widgets":[]},{"id":"p","enabled":{{(enabled ? "true" : "false")}},"widgets":{{widgets}}}]}""");
        return new ConfigStore(path).Get();
    }

    [Fact]
    public void OnlyTheDrivesAWidgetShowsAreWanted_WhileAPanelReads()
    {
        var cfg = Config("""
            [{"id":"a","type":"stat","x":0,"y":0,"w":2,"h":2,"options":{"metric":"disktemp"}},
             {"id":"b","type":"gauge","x":2,"y":0,"w":2,"h":2,"options":{"metric":"disktemp","drive":"D:"}},
             {"id":"c","type":"chart","x":0,"y":2,"w":4,"h":2,"options":{"metrics":["cpu","disktemp"],"drive":"/mnt/data"}},
             {"id":"d","type":"stat","x":4,"y":0,"w":2,"h":2,"options":{"metric":"disk","drive":"E:"}},
             {"id":"e","type":"html","x":4,"y":2,"w":2,"h":2,"options":{}}]
            """);
        Assert.Equal(["", "/mnt/data", "D:"], DiskTemps.Wanted(panelReading: true, cfg).Order(StringComparer.Ordinal).ToArray());
        Assert.Empty(DiskTemps.Wanted(panelReading: false, cfg)); // no panel reads the state
        var off = Config("""[{"id":"a","type":"stat","x":0,"y":0,"w":2,"h":2,"options":{"metric":"disktemp"}}]""", enabled: false);
        Assert.Empty(DiskTemps.Wanted(panelReading: true, off)); // on a page that is off
        // a Custom HTML widget could read it, but asking a drive for it can keep the drive from spinning down
        var html = Config("""[{"id":"e","type":"html","x":0,"y":0,"w":2,"h":2,"options":{}}]""");
        Assert.Empty(DiskTemps.Wanted(panelReading: true, html));
    }

    [Fact]
    public void TheDrivesArePickedAsThePanelPicksThem()
    {
        IReadOnlyList<DiskInfo> disks = [new("C:", 1, 100, false, "C:"), new("D:", 1, 100, true, "D:"), new("data", 1, 100, false, "/mnt/b/data"), new("gone", 0, 0, false, "X:")];
        Assert.Equal(["D:"], DiskTemps.Picked(disks, new HashSet<string> { "" }).Select(d => d.Name)); // the one marked the system's
        Assert.Equal(["data"], DiskTemps.Picked(disks, new HashSet<string> { "/mnt/b/data" }).Select(d => d.Name)); // by id
        Assert.Equal(["data"], DiskTemps.Picked(disks, new HashSet<string> { "data" }).Select(d => d.Name)); // an older config: the name
        Assert.Empty(DiskTemps.Picked(disks, new HashSet<string> { "X:" })); // not listed (no size): none, not another
        Assert.Equal(["D:"], DiskTemps.Picked(disks, new HashSet<string> { "", "D:" }).Select(d => d.Name)); // once
        IReadOnlyList<DiskInfo> unmarked = [new("D:", 1, 100, false, "D:"), new("c:", 1, 100, false, "C:")];
        Assert.Equal(["c:"], DiskTemps.Picked(unmarked, new HashSet<string> { "" }).Select(d => d.Name)); // no mark: C:
        var merged = DiskTemps.Merge(disks, new Dictionary<string, double> { ["D:"] = 41.26 });
        Assert.Equal(41.3, merged[1].TempC);
        Assert.Null(merged[0].TempC);
    }

    private static JsonElement Lhm(string hardware) => JsonDocument.Parse($$"""
        {"id":0,"Text":"Sensor","Children":[{"id":1,"Text":"PC","Children":[
          {"id":2,"Text":"AMD Ryzen 7","HardwareId":"/amdcpu/0","Children":[{"id":3,"Text":"Temperatures","Children":[
            {"id":4,"Text":"Temperature","Value":"60,0 °C","Type":"Temperature","SensorId":"/amdcpu/0/temperature/0"}]}]},
          {{hardware}}]}]}
        """).RootElement;

    private const string Nvme = """
        {"id":10,"Text":"WD_BLACK SN7100 2TB ","HardwareId":"/nvme/1","ImageURL":"images_icon/hdd.png","Children":[
          {"id":11,"Text":"Temperatures","Children":[
            {"id":12,"Text":"Warning Temperature","Value":"84,0 °C","Type":"Temperature","SensorId":"/nvme/1/temperature/10"},
            {"id":13,"Text":"Temperature","Value":"38,5 °C","Type":"Temperature","SensorId":"/nvme/1/temperature/0"},
            {"id":14,"Text":"Temperature #1","Value":"45,0 °C","Type":"Temperature","SensorId":"/nvme/1/temperature/1"}]},
          {"id":15,"Text":"Load","Children":[{"id":16,"Text":"Used Space","Value":"40,0 %","Type":"Load","SensorId":"/nvme/1/load/0"}]}]}
        """;

    [Fact]
    public void LibreHardwareMonitorsDrivesAreItsStorageDevices_WithTheirOwnTemperature()
    {
        var drives = DiskTemps.ParseLhm(Lhm(Nvme + """
            ,{"id":20,"Text":"Samsung SSD 990 EVO Plus 4TB","HardwareId":"/ata/0","Children":[{"id":21,"Text":"Temperatures","Children":[
              {"id":22,"Text":"Critical Temperature","Value":"90,0 °C","Type":"Temperature"},
              {"id":23,"Text":"Temperature","Value":"33,0 °C","Type":"Temperature"}]}]},
            {"id":30,"Text":"Old","HardwareId":"/hdd/2","Children":[{"id":31,"Text":"Temperatures","Children":[
              {"id":32,"Text":"Composite Temperature","Value":"99,0 °F","Type":"Temperature"}]}]},
            {"id":40,"Text":"A RAID","HardwareId":"/scsi/0::1","Children":[]}
            """));
        Assert.Equal([new LhmDrive(1, "WD_BLACK SN7100 2TB", 38.5), new LhmDrive(0, "Samsung SSD 990 EVO Plus 4TB", 33.0), new LhmDrive(2, "Old", 37.2)], drives);
    }

    [Fact]
    public void ADriveMatchesOnlyByItsNumberAndItsModelTogether_AndNeverOneOfTwoAlike()
    {
        LhmDrive[] lhm = [new(1, "WD_BLACK SN7100 2TB", 38.5), new(0, "Samsung SSD 990 EVO Plus 4TB", 33)];
        Assert.Equal(38.5, DiskTemps.Match(1, ["WD_BLACK SN7100 2TB"], lhm));
        Assert.Equal(33, DiskTemps.Match(0, ["Samsung SSD 990 EVO Plus 4TB"], lhm));
        Assert.Null(DiskTemps.Match(0, ["WD_BLACK SN7100 2TB"], lhm)); // the model is there, but under another number
        Assert.Null(DiskTemps.Match(1, ["Crucial P5"], lhm)); // the number is there, but another model
        Assert.Equal(33, DiskTemps.Match(0, ["Samsung SSD 990", "Samsung Samsung SSD 990"], lhm)); // Windows cut it short
        LhmDrive[] twins = [new(0, "Samsung SSD 870 EVO 1TB", 30), new(1, "Samsung SSD 870 EVO 1TB", 44)];
        Assert.Null(DiskTemps.Match(1, ["Samsung SSD 870 EVO 1TB"], twins)); // which is which can't be told
    }

    [Theory]
    [InlineData("WD_BLACK SN7100 2TB", "wd_black  sn7100 2TB ", true)]
    [InlineData("Samsung SSD 860", "Samsung SSD 860 EVO 500GB", true)]
    [InlineData("Samsung SSD", "Samsung SSD 860 EVO 500GB", false)] // too short to tell
    [InlineData("Samsung SSD 86", "Samsung SSD 860 EVO 500GB", false)] // not a whole word
    [InlineData("", "", false)]
    public void ModelsAreComparedWithoutCaseOrSpacing(string a, string b, bool same) => Assert.Equal(same, DiskTemps.SameModel(a, b));

    /// <summary>A sysfs tree: files with their text, links with their targets, folders by their entries.</summary>
    private sealed class Sys
    {
        public readonly Dictionary<string, string> Files = [];
        public readonly Dictionary<string, string> Links = [];
        public readonly HashSet<string> Dirs = [];
        public int Reads;

        public string? Read(string p) { if (p.EndsWith("temp1_input", StringComparison.Ordinal)) Reads++; return Files.GetValueOrDefault(p); }
        public string? Real(string p) => Links.TryGetValue(p, out var t) ? t : Dirs.Contains(p) ? p : null;
        public IEnumerable<string> List(string p) => Dirs.Concat(Files.Keys).Concat(Links.Keys)
            .Where(e => e.StartsWith(p + "/", StringComparison.Ordinal) && !e[(p.Length + 1)..].Contains('/')).Select(e => e[(p.Length + 1)..]).Distinct()
            .Where(n => Dirs.Contains(p + "/" + n) || Links.ContainsKey(p + "/" + n));
        public void Dir(params string[] paths) { foreach (var p in paths) Dirs.Add(p); }
    }

    private const string Mounts = """
        22 1 259:2 / / rw,relatime shared:1 - ext4 /dev/nvme0n1p2 rw
        30 22 8:17 / /mnt/data rw,relatime shared:9 - ext4 /dev/sdb1 rw
        31 22 253:0 / /home rw,relatime shared:10 - ext4 /dev/mapper/home rw
        32 22 9:0 / /raid rw,relatime shared:11 - ext4 /dev/md0 rw
        33 22 0:45 / /btr rw,relatime shared:12 - btrfs /dev/sda2 rw
        34 22 259:5 / /fast rw,relatime shared:13 - ext4 /dev/nvme1n1 rw
        """;

    private static Sys Tree()
    {
        var s = new Sys();
        s.Files["/proc/self/mountinfo"] = Mounts;
        const string nvme = "/sys/devices/pci0000:00/0000:01:00.0/nvme/nvme0";
        // the NVMe system disk: a partition of nvme0n1, whose device is the controller with its own hwmon
        s.Links["/sys/dev/block/259:2"] = nvme + "/nvme0n1/nvme0n1p2";
        s.Dir(nvme + "/nvme0n1", nvme + "/nvme0n1/nvme0n1p2", nvme, nvme + "/hwmon3");
        s.Files[nvme + "/nvme0n1/nvme0n1p2/partition"] = "2";
        s.Links[nvme + "/nvme0n1/device"] = nvme;
        s.Files[nvme + "/hwmon3/name"] = "nvme\n";
        s.Files[nvme + "/hwmon3/temp1_input"] = "41850\n";
        // a SATA disk through drivetemp: its hwmon is under the SCSI device's hwmon class folder
        const string sd = "/sys/devices/pci0000:00/ata2/host1/target1:0:0/1:0:0:0";
        s.Links["/sys/dev/block/8:17"] = sd + "/block/sdb/sdb1";
        s.Dir(sd + "/block/sdb", sd + "/block/sdb/sdb1", sd, sd + "/hwmon", sd + "/hwmon/hwmon5", sd + "/scsi_disk");
        s.Files[sd + "/block/sdb/sdb1/partition"] = "1";
        s.Links[sd + "/block/sdb/device"] = sd;
        s.Files[sd + "/hwmon/hwmon5/name"] = "drivetemp";
        s.Files[sd + "/hwmon/hwmon5/temp1_input"] = "35000";
        // LUKS over that disk's second partition: one member, followed down to the disk
        s.Links["/sys/dev/block/253:0"] = "/sys/devices/virtual/block/dm-0";
        s.Dir("/sys/devices/virtual/block/dm-0", "/sys/devices/virtual/block/dm-0/slaves", sd + "/block/sdb/sdb2");
        s.Links["/sys/devices/virtual/block/dm-0/slaves/sdb2"] = sd + "/block/sdb/sdb2";
        s.Files[sd + "/block/sdb/sdb2/partition"] = "2";
        // md over two disks: which one's temperature would it be?
        s.Links["/sys/dev/block/9:0"] = "/sys/devices/virtual/block/md0";
        s.Dir("/sys/devices/virtual/block/md0", "/sys/devices/virtual/block/md0/slaves", "/sys/x/sdc", "/sys/x/sdd");
        s.Links["/sys/devices/virtual/block/md0/slaves/sdc"] = "/sys/x/sdc";
        s.Links["/sys/devices/virtual/block/md0/slaves/sdd"] = "/sys/x/sdd";
        s.Dir("/sys/x/sdc-dev", "/sys/x/sdc-dev/hwmon", "/sys/x/sdc-dev/hwmon/hwmon9");
        s.Links["/sys/x/sdc/device"] = "/sys/x/sdc-dev";
        s.Files["/sys/x/sdc-dev/hwmon/hwmon9/name"] = "drivetemp";
        s.Files["/sys/x/sdc-dev/hwmon/hwmon9/temp1_input"] = "30000";
        // native NVMe multipath: the namespace's device is the subsystem, whose controller has the hwmon
        const string subsys = "/sys/devices/virtual/nvme-subsystem/nvme-subsys1";
        s.Links["/sys/dev/block/259:5"] = subsys + "/nvme1n1";
        s.Dir(subsys + "/nvme1n1", subsys, subsys + "/nvme1", subsys + "/nvme1/hwmon7");
        s.Links[subsys + "/nvme1n1/device"] = subsys;
        s.Files[subsys + "/nvme1/hwmon7/name"] = "nvme";
        s.Files[subsys + "/nvme1/hwmon7/temp1_input"] = "52000";
        return s;
    }

    private static IReadOnlyList<DiskInfo> Disks(params string[] mounts) => mounts.Select(m => new DiskInfo(m, 1, 100, m == "/", m)).ToList();

    [Fact]
    public void OnLinuxAVolumeHasItsDisksNvmeOrDrivetempSensor()
    {
        var s = Tree();
        long now = 0;
        var reader = new LinuxDiskTemps(s.Read, s.Real, s.List, () => now);
        var temps = reader.Read(Disks("/", "/mnt/data", "/home", "/raid", "/btr", "/nowhere", "/fast"), null);
        Assert.Equal(41.85, temps["/"]);
        Assert.Equal(52.0, temps["/fast"]); // the subsystem's controller
        Assert.Equal(35.0, temps["/mnt/data"]);
        Assert.Equal(35.0, temps["/home"]); // through dm-0 to sdb
        Assert.False(temps.ContainsKey("/raid")); // over two disks
        Assert.False(temps.ContainsKey("/btr")); // a virtual device
        Assert.False(temps.ContainsKey("/nowhere"));
    }

    [Fact]
    public void OnLinuxADrivetempDiskIsAskedOnceAMinute_AnNvmeEvery15Seconds_AndOnlyTheShownOnes()
    {
        var s = Tree();
        long now = 0;
        var reader = new LinuxDiskTemps(s.Read, s.Real, s.List, () => now);
        reader.Read(Disks("/"), null);
        Assert.Equal(1, s.Reads); // only the shown disk is asked, not /mnt/data's
        reader.Read(Disks("/", "/mnt/data"), null);
        Assert.Equal(2, s.Reads);
        now = LinuxDiskTemps.NvmeEveryMs - 1;
        reader.Read(Disks("/", "/mnt/data"), null);
        Assert.Equal(2, s.Reads); // nothing due yet
        now = LinuxDiskTemps.NvmeEveryMs;
        s.Files["/sys/devices/pci0000:00/0000:01:00.0/nvme/nvme0/hwmon3/temp1_input"] = "50000";
        var temps = reader.Read(Disks("/", "/mnt/data"), null);
        Assert.Equal(3, s.Reads); // the nvme again, not the drivetemp disk
        Assert.Equal(50.0, temps["/"]);
        Assert.Equal(35.0, temps["/mnt/data"]); // its last reading meanwhile
        now = LinuxDiskTemps.DrivetempEveryMs;
        reader.Read(Disks("/", "/mnt/data"), null);
        Assert.Equal(5, s.Reads);
    }

    [Fact]
    public void OnLinuxADriveIsAskedOncePerSensor_EvenForTwoOfItsVolumes_AndItsDeadlineOutlivesAPause()
    {
        var s = Tree();
        long now = 0;
        var reader = new LinuxDiskTemps(s.Read, s.Real, s.List, () => now);
        var temps = reader.Read(Disks("/mnt/data", "/home"), null); // two partitions of sdb
        Assert.Equal(1, s.Reads);
        Assert.Equal(35.0, temps["/mnt/data"]);
        Assert.Equal(35.0, temps["/home"]);
        now = 20_000;
        reader.Read([], null); // nothing shown for a while: a panel went away
        now = 40_000;
        Assert.Equal(35.0, reader.Read(Disks("/home"), null)["/home"]);
        Assert.Equal(1, s.Reads); // back within the minute: not asked again
    }

    [Fact]
    public void OnLinuxAVolumeThatMovesToAnotherDriveHasThatDrivesTemperatureAtOnce()
    {
        var s = Tree();
        long now = 0;
        var reader = new LinuxDiskTemps(s.Read, s.Real, s.List, () => now);
        Assert.Equal(35.0, reader.Read(Disks("/mnt/data"), null)["/mnt/data"]);
        s.Files["/proc/self/mountinfo"] = Mounts.Replace("30 22 8:17 / /mnt/data", "30 22 259:2 / /mnt/data"); // now on the NVMe disk
        now = 1000;
        Assert.Equal(41.85, reader.Read(Disks("/mnt/data"), null)["/mnt/data"]);
    }

    [Fact]
    public void OnLinuxOnlyAnNvmeOrDrivetempHwmonCounts_AndANonsenseReadingIsNone()
    {
        var s = Tree();
        const string hw = "/sys/devices/pci0000:00/0000:01:00.0/nvme/nvme0/hwmon3";
        s.Files[hw + "/name"] = "acpitz";
        Assert.Empty(new LinuxDiskTemps(s.Read, s.Real, s.List, () => 0).Read(Disks("/"), null));
        s.Files[hw + "/name"] = "nvme";
        s.Files[hw + "/temp1_input"] = "-273150";
        Assert.Empty(new LinuxDiskTemps(s.Read, s.Real, s.List, () => 0).Read(Disks("/"), null));
    }
}
