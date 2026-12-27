using PhoneBox.Agent;
using Xunit;

/// <summary>The load of each logical processor for CPU details (#1013), without LibreHardwareMonitor.</summary>
public sealed class CpuCoreLoadTests
{
    private const string Stat = """
        cpu  400 0 200 1400 100 0 0 0 0 0
        cpu0 100 0 50 350 0 0 0 0 0 0
        cpu2 300 0 150 1050 100 0 0 0 0 0
        intr 12345
        cpu9 1 1 1 1 1 1 1 1
        """;

    [Fact]
    public void ProcStatGivesEachProcessorAndNotTheSum()
    {
        var times = CpuCoreLoads.ParseProcStat(Stat.Split('\n'));
        Assert.Equal([0, 2], times.Keys.Order()); // cpu1 is offline; what comes after the first other line is not read
        Assert.Equal((350L, 500L), times[0]);
        Assert.Equal((1150L, 1600L), times[2]); // waiting for a disk is idle time
    }

    [Fact]
    public void ALoadIsTheChangeSinceTheReadingBefore()
    {
        var loads = new CpuCoreLoads();
        double? Clock(int core) => core == 0 ? 3200 : null;
        Assert.Null(loads.Next(new() { [0] = (100, 200), [1] = (100, 200) }, Clock));
        var cores = loads.Next(new() { [1] = (200, 300), [0] = (125, 300), [2] = (0, 50) }, Clock)!;
        Assert.Equal([new(1, null, 3200, 75), new CpuCoreReading(2, null, null, 0)], cores); // the third came online just now
        // a counter that stood still or wrapped has no load
        Assert.Equal([3], loads.Next(new() { [0] = (125, 300), [1] = (5, 10), [2] = (0, 100) }, Clock)!.Select(c => c.Number));
        loads.Forget();
        Assert.Null(loads.Next(new() { [0] = (500, 900) }, Clock));
    }

    [Theory]
    [InlineData("3199998\n", 3200.0)]
    [InlineData("0", null)]
    [InlineData("<unknown>", null)]
    [InlineData(null, null)]
    public void AClockIsReadFromKilohertz(string? text, double? mhz) => Assert.Equal(mhz, CpuCoreLoads.Mhz(text));

    [Fact]
    public async Task ThisComputerGivesEveryProcessor()
    {
        var loads = new CpuCoreLoads();
        var first = SystemMonitor.CoreTimes();
        Assert.True(first.Count >= Environment.ProcessorCount, $"{first.Count} of {Environment.ProcessorCount}");
        loads.Next(first, _ => null);
        await Task.Delay(300);
        var cores = loads.Next(SystemMonitor.CoreTimes(), _ => null)!;
        Assert.NotEmpty(cores);
        Assert.All(cores, c => Assert.InRange(c.Load!.Value, 0, 100));
    }

    [Fact]
    public void TheyAreReadOnlyForAShownWidget()
    {
        static AgentConfig Page(bool enabled, string type, string optionsJson = "{}")
        {
            var path = Path.Combine(Path.GetTempPath(), $"phonebox-cores-{Guid.NewGuid():N}.json");
            File.WriteAllText(path, $$"""{"pages":[{"id":"p","title":"P","enabled":{{(enabled ? "true" : "false")}},"widgets":[{"id":"w","type":"{{type}}","x":0,"y":0,"w":4,"h":4,"options":{{optionsJson}}}]},{"id":"q","title":"Q","enabled":true,"widgets":[]}]}""");
            try { return new ConfigStore(path).Get(); }
            finally { File.Delete(path); }
        }
        Assert.True(SystemMonitor.CpuCoresWanted(Page(true, "cpu"), isLinux: true));
        Assert.True(SystemMonitor.CpuCoresWanted(Page(true, "cpu"), isLinux: false));
        Assert.False(SystemMonitor.CpuCoresWanted(Page(false, "cpu"), isLinux: true));
        Assert.False(SystemMonitor.CpuCoresWanted(Page(true, "gpu"), isLinux: true));

        // On Linux, stat/gauge/chart widgets showing a CPU clock metric also request core readings
        foreach (var metric in new[] { "cpuclock", "cpuclockavg", "cpuclockcore" })
        {
            Assert.True(SystemMonitor.CpuCoresWanted(Page(true, "stat", $$"""{"metric":"{{metric}}"}"""), isLinux: true));
            Assert.True(SystemMonitor.CpuCoresWanted(Page(true, "gauge", $$"""{"metric":"{{metric}}"}"""), isLinux: true));
            Assert.True(SystemMonitor.CpuCoresWanted(Page(true, "chart", $$"""{"metrics":["ram","{{metric}}"]}"""), isLinux: true));
            Assert.False(SystemMonitor.CpuCoresWanted(Page(false, "stat", $$"""{"metric":"{{metric}}"}"""), isLinux: true));
            Assert.False(SystemMonitor.CpuCoresWanted(Page(true, "stat", $$"""{"metric":"{{metric}}"}"""), isLinux: false));
        }

        Assert.False(SystemMonitor.CpuCoresWanted(Page(true, "stat", """{"metric":"cpu"}"""), isLinux: true));
        Assert.False(SystemMonitor.CpuCoresWanted(Page(true, "gauge", """{"metric":"ram"}"""), isLinux: true));
        Assert.False(SystemMonitor.CpuCoresWanted(Page(true, "chart", """{"metrics":["cpu","ram"]}"""), isLinux: true));
    }

    [Fact]
    public void CoreClockFallsBackToCpuInfoCurFreqAndReadsProcCpuInfoOncePerSample()
    {
        var root = Path.Combine(Path.GetTempPath(), $"phonebox-cpufreq-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "cpu0", "cpufreq"));
            Directory.CreateDirectory(Path.Combine(root, "cpu1", "cpufreq"));
            File.WriteAllText(Path.Combine(root, "cpu0", "cpufreq", "scaling_cur_freq"), "2394725\n");
            File.WriteAllText(Path.Combine(root, "cpu1", "cpufreq", "cpuinfo_cur_freq"), "3600000\n");

            const string procCpuInfo = """
                processor	: 0
                cpu MHz		: 1000.000

                processor	: 2
                cpu MHz		: 4199.6

                processor	: 3
                cpu MHz		: 3200.2

                processor	: 4
                cpu MHz		: 0
                """;
            var procReads = 0;
            string ReadProc() { procReads++; return procCpuInfo; }

            Dictionary<int, double>? cache = null;
            Assert.Equal(2395.0, SystemMonitor.CoreClockFrom(0, root, ref cache, ReadProc));
            Assert.Equal(3600.0, SystemMonitor.CoreClockFrom(1, root, ref cache, ReadProc));
            Assert.Equal(0, procReads); // cpufreq satisfied both cores without reading /proc/cpuinfo

            Assert.Equal(4200.0, SystemMonitor.CoreClockFrom(2, root, ref cache, ReadProc));
            Assert.Equal(3200.0, SystemMonitor.CoreClockFrom(3, root, ref cache, ReadProc));
            Assert.Null(SystemMonitor.CoreClockFrom(4, root, ref cache, ReadProc));
            Assert.Equal(1, procReads); // /proc/cpuinfo read only once across all fallback cores
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
