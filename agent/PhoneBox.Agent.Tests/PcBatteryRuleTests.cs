using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>The computer's own battery as a <c>battery-low</c> rule condition (#1885): the pcbattery reading
/// counts beside the device batteries, without changing rules written for a named device.</summary>
public sealed class PcBatteryRuleTests : IDisposable
{
    private static readonly DeviceBattery Mouse = new("Gaming Mouse", 10, "mouse", false);
    private static readonly PcBatteryReading Low = new(15, "battery", 5400);

    private static (bool Holds, string Detail) Low_(string[] names, double? limit = 20, PcBatteryReading? pc = null,
        params DeviceBattery[] devices) =>
        RuleEngine.BatteryLow(devices, names, limit, pc ?? Low);

    [Fact]
    public void ComputerBatteryBelowTheLimitAndNotChargingHolds()
    {
        var (holds, detail) = Low_([]);
        Assert.True(holds);
        Assert.Equal("This computer 15%", detail);
    }

    [Theory]
    [InlineData(20, 20.0, true)]    // the limit itself counts, like a device battery
    [InlineData(21, 20.0, false)]
    [InlineData(5, null, true)]     // 20 % by default
    [InlineData(25, null, false)]
    public void ComputerBatteryHoldsAtOrUnderTheLimit(int percent, double? limit, bool holds) =>
        Assert.Equal(holds, Low_([], limit, new PcBatteryReading(percent, "battery", null)).Holds);

    [Theory]
    [InlineData("charging", false)] // being charged: looked after already
    [InlineData("battery", true)]
    [InlineData("plugged", true)]   // on mains but not charging (a charge cap): not "charging"
    [InlineData(null, true)]        // charge state unknown: like a device whose charging is unknown
    public void OnlyChargingHoldsTheComputerBatteryBack(string? status, bool holds) =>
        Assert.Equal(holds, Low_([], 20, new PcBatteryReading(15, status, null)).Holds);

    [Fact]
    public void NoComputerBatteryReadingNeverHolds() =>
        Assert.False(RuleEngine.BatteryLow([], [], 20, null).Holds);

    [Theory]
    [InlineData("computer")]
    [InlineData("This computer")]
    [InlineData("PC")]
    [InlineData("laptop")]
    public void NamingTheComputerSelectsItsBattery(string name) =>
        Assert.True(Low_([name]).Holds);

    [Theory]
    [InlineData("mouse")]
    [InlineData("com")]     // substring of "Combo Keyboard", must not match "This computer"
    [InlineData("lap")]     // substring of a device name, must not match "laptop"
    [InlineData("c")]
    public void ARuleForADeviceDoesNotStartFiringForTheComputer(string name) =>
        Assert.False(Low_([name]).Holds);

    // ---- device batteries keep their old behaviour

    [Fact]
    public void ADeviceBatteryStillHoldsAndIsNamedFirst()
    {
        // both low: the device is named, as before (on Linux the laptop's own battery may arrive this way)
        Assert.Equal("Gaming Mouse 10%", Low_([], 20, Low, Mouse).Detail);
        Assert.Equal("Gaming Mouse 10%", Low_(["mouse"], 20, Low, Mouse).Detail);
        Assert.Equal("This laptop 15%", Low_([], 20, Low, new DeviceBattery("This laptop", 15, "laptop", false)).Detail);
    }

    [Fact]
    public void AChargingDeviceDoesNotBlockTheComputerBattery()
    {
        var chargingMouse = Mouse with { Charging = true };
        Assert.Equal("This computer 15%", Low_([], 20, Low, chargingMouse).Detail);
    }

    [Fact]
    public void DeviceRulesKeepTheirChargingAndNameChecks()
    {
        // a null here is the computer reading: with none, only the device can hold the rule
        Assert.False(RuleEngine.BatteryLow([Mouse with { Charging = true }], ["mouse"], 20, null).Holds);
        Assert.False(RuleEngine.BatteryLow([Mouse], ["headset"], 20, null).Holds);
        Assert.False(RuleEngine.BatteryLow([Mouse], ["mouse"], 5, null).Holds);   // above the limit
        Assert.True(RuleEngine.BatteryLow([Mouse with { Charging = null }], ["mouse"], 20, null).Holds);
    }

    // ---- the battery is sampled while a battery-low rule is on, not only for the metric widget

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABatteryLowRuleAloneMakesTheComputerBatteryWanted(bool enabled)
    {
        var rule = new RuleConfig { When = "battery-low", Enabled = enabled };
        Assert.Equal(enabled, SystemMonitor.PcBatteryWanted(new AgentConfig { Rules = [rule] }));
    }

    [Fact]
    public void ABatteryLowRuleInsideAGroupMakesTheComputerBatteryWanted()
    {
        var rule = new RuleConfig { When = "all", Conditions = [new RuleCondition { When = "battery-low" }] };
        Assert.True(SystemMonitor.PcBatteryWanted(new AgentConfig { Rules = [rule] }));
        Assert.False(SystemMonitor.PcBatteryWanted(new AgentConfig
            { Rules = [new RuleConfig { When = "ping-high" }] }));
    }

    // ---- through the rule engine, from the SystemMonitor snapshot the rules read

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"phonebox-pc-battery-rule-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private static PcSnapshot Snapshot(PcBatteryReading? battery) => new(
        Cpu: 10, CpuTemp: null, CpuName: "test", RamUsedGb: 1, RamTotalGb: 16, Gpu: null,
        NetDownBps: 0, NetUpBps: 0, Disks: [], UptimeSec: 60, Battery: battery);

    private RuleEngine Engine(string rulesJson, PcBatteryReading? battery, out PushStore push, out string id)
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, $"config-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, $$"""{ "rules": {{rulesJson}} }""");
        var cfg = new ConfigStore(path);
        push = new PushStore(NullLogger<PushStore>.Instance, Path.Combine(_dir, $"push-{Guid.NewGuid():N}.json"));
        var system = new SystemMonitor(NullLogger<SystemMonitor>.Instance);
        system.PublishSample(Snapshot(battery));
        var engine = new RuleEngine(cfg, push,
            new SessionMonitor(NullLogger<SessionMonitor>.Instance), new MediaMonitor(NullLogger<MediaMonitor>.Instance),
            system, new PrivacyMonitor(NullLogger<PrivacyMonitor>.Instance),
            new CalendarMonitor(cfg, NullLogger<CalendarMonitor>.Instance), new ObsMonitor(cfg, NullLogger<ObsMonitor>.Instance),
            new QuotaMonitor(NullLogger<QuotaMonitor>.Instance), new GitHubMonitor(NullLogger<GitHubMonitor>.Instance),
            new BatteryMonitor(NullLogger<BatteryMonitor>.Instance), new PingMonitor(), new AudioControl(),
            NullLogger<RuleEngine>.Instance);
        id = "r";
        return engine;
    }

    private static bool Active(RuleEngine engine, string id)
    {
        engine.Evaluate();
        return engine.Active().Contains(id);
    }

    [Theory]
    [InlineData(15, "battery", true)]
    [InlineData(20, "battery", true)]
    [InlineData(21, "battery", false)]
    [InlineData(15, "charging", false)]
    [InlineData(15, "plugged", true)]
    [InlineData(15, null, true)]
    public void ARuleOnTheComputerBatteryFollowsTheSnapshot(int percent, string? status, bool expected)
    {
        var engine = Engine("""[ { "id": "r", "when": "battery-low", "value": 20, "then": "night" } ]""",
            new PcBatteryReading(percent, status, null), out var push, out var id);
        using var _ = push;
        Assert.Equal(expected, Active(engine, id));
    }

    [Fact]
    public void ARuleDoesNotFireWithoutAComputerBatteryReading()
    {
        var engine = Engine("""[ { "id": "r", "when": "battery-low", "value": 20, "then": "night" } ]""",
            null, out var push, out var id);
        using var _ = push;
        Assert.False(Active(engine, id));
    }

    [Fact]
    public void ARuleNamingAMouseDoesNotFireForTheComputerBattery()
    {
        var engine = Engine("""[ { "id": "r", "when": "battery-low", "match": "mouse", "value": 20, "then": "night" } ]""",
            Low, out var push, out var id);
        using var _ = push;
        Assert.False(Active(engine, id));
    }

    [Fact]
    public void ARuleNamingTheComputerFiresForItsBattery()
    {
        var engine = Engine("""[ { "id": "r", "when": "battery-low", "match": "computer", "value": 20, "then": "night" } ]""",
            Low, out var push, out var id);
        using var _ = push;
        Assert.True(Active(engine, id));
    }
}
