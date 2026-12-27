using PhoneBox.Agent;
using Xunit;
using Xunit.Abstractions;

public sealed class PcBatteryTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1, 9, 64, uint.MaxValue, "charging", null)]
    [InlineData(1, 1, 100, uint.MaxValue, "plugged", null)]
    [InlineData(0, 2, 17, 5400u, "battery", 5400u)]
    [InlineData(0, 4, 0, 0u, "battery", 0u)]
    [InlineData(255, 255, 64, uint.MaxValue, null, null)]
    public void ReadsWindowsChargeStatusAndOptionalLifetime(byte ac, byte flags, byte percent, uint life,
        string? status, uint? remaining) =>
        Assert.Equal(new PcBatteryReading(percent, status, remaining), SystemMonitor.ParseWindowsPcBattery(ac, flags, percent, life));

    [Theory]
    [InlineData(128, 100)]
    [InlineData(255, 255)]
    [InlineData(0, 101)]
    public void MissingBatteryOrInvalidPercentageIsNotZeroCharge(byte flags, byte percent) =>
        Assert.Null(SystemMonitor.ParseWindowsPcBattery(1, flags, percent, uint.MaxValue));

    [Theory]
    [InlineData("stat", "pcbattery", true, true)]
    [InlineData("gauge", "pcbattery", true, true)]
    [InlineData("chart", "pcbattery", true, true)]
    [InlineData("chart", "cpu", true, false)]
    [InlineData("stat", "pcbattery", false, false)]
    [InlineData("note", "pcbattery", true, false)]
    public void OnlyTheSupportedWidgetsOnEnabledPagesRequestTheBattery(string type, string metric, bool enabled, bool wanted)
    {
        var widget = new WidgetConfig { Type = type };
        if (type == "chart") widget.Set("metrics", new[] { "cpu", metric });
        else widget.Set("metric", metric);
        var cfg = new AgentConfig { Pages = [new PageConfig { Enabled = enabled, Widgets = [widget] }] };
        Assert.Equal(wanted, SystemMonitor.PcBatteryWanted(cfg));
    }

    [Theory]
    [InlineData(64, 100, true, "AC Power", -1, 64, "charging", null)]
    [InlineData(100, 100, false, "AC Power", -1, 100, "plugged", null)]
    [InlineData(17, 100, false, "Battery Power", 90, 17, "battery", 5400u)]
    [InlineData(50, 100, false, "Battery Power", -1, 50, "battery", null)]
    [InlineData(6116, 6699, false, "Battery Power", 0, 91, "battery", null)]
    [InlineData(40, 100, false, "Other", 10, 40, null, null)]
    public void ParsesMacPowerSourceReadings(int current, int max, bool isCharging, string? state, int timeToEmpty,
        int percent, string? status, uint? remaining) =>
        Assert.Equal(new PcBatteryReading(percent, status, remaining),
            MacPowerSource.ParseMac(current, max, isCharging, state, timeToEmpty));

    [Theory]
    [InlineData(50, 0)]
    [InlineData(null, 100)]
    [InlineData(50, null)]
    public void MacPowerSourceRequiresPositiveMaxAndCurrentCapacity(int? current, int? max) =>
        Assert.Null(MacPowerSource.ParseMac(current, max, false, "Battery Power", 30));

    [Fact]
    public void LinuxSingleBatteryDischargingComputesPercentAndSecondsFromEnergy()
    {
        var bat0 = new Dictionary<string, string>
        {
            ["type"] = "Battery",
            ["scope"] = "System",
            ["present"] = "1",
            ["status"] = "Discharging",
            ["energy_now"] = "30000000",
            ["energy_full"] = "60000000",
            ["power_now"] = "15000000",
        };
        Assert.Equal(new PcBatteryReading(50, "battery", 7200u), LinuxPowerSupply.Parse([bat0]));
    }

    [Fact]
    public void LinuxTwoBatteriesSumByEnergy()
    {
        var bat0 = new Dictionary<string, string>
        {
            ["type"] = "Battery",
            ["status"] = "Discharging",
            ["energy_now"] = "10000000",
            ["energy_full"] = "20000000",
            ["power_now"] = "5000000",
        };
        var bat1 = new Dictionary<string, string>
        {
            ["type"] = "Battery",
            ["status"] = "Full",
            ["energy_now"] = "50000000",
            ["energy_full"] = "80000000",
            ["power_now"] = "15000000",
        };
        Assert.Equal(new PcBatteryReading(60, "battery", 10800u), LinuxPowerSupply.Parse([bat0, bat1]));
    }

    [Fact]
    public void LinuxFallsBackToChargeAndCurrent()
    {
        var bat0 = new Dictionary<string, string>
        {
            ["type"] = "Battery",
            ["status"] = "Discharging",
            ["charge_now"] = "2500000",
            ["charge_full"] = "5000000",
            ["current_now"] = "1250000",
        };
        Assert.Equal(new PcBatteryReading(50, "battery", 7200u), LinuxPowerSupply.Parse([bat0]));
    }

    [Fact]
    public void LinuxNegativeDischargeRateStillGivesTheTimeLeft()
    {
        var bat0 = new Dictionary<string, string>
        {
            ["type"] = "Battery",
            ["status"] = "Discharging",
            ["charge_now"] = "2500000",
            ["charge_full"] = "5000000",
            ["current_now"] = "-1250000",
        };
        Assert.Equal(new PcBatteryReading(50, "battery", 7200u), LinuxPowerSupply.Parse([bat0]));
    }

    [Fact]
    public void LinuxBatteriesInDifferentUnitsAreAveragedFromTheirOwnPercentages()
    {
        var bat0 = new Dictionary<string, string> { ["type"] = "Battery", ["status"] = "Discharging", ["energy_now"] = "10", ["energy_full"] = "20" };
        var bat1 = new Dictionary<string, string> { ["type"] = "Battery", ["status"] = "Discharging", ["charge_now"] = "4", ["charge_full"] = "5" };
        Assert.Equal(65, LinuxPowerSupply.Parse([bat0, bat1])!.Percent);
    }

    [Fact]
    public void LinuxAnIdleSecondBatteryStillGivesTheTimeLeft()
    {
        var bat0 = new Dictionary<string, string>
            { ["type"] = "Battery", ["status"] = "Discharging", ["energy_now"] = "30000000", ["energy_full"] = "60000000", ["power_now"] = "10000000" };
        var bat1 = new Dictionary<string, string>
            { ["type"] = "Battery", ["status"] = "Full", ["energy_now"] = "30000000", ["energy_full"] = "30000000", ["power_now"] = "0" };
        Assert.Equal(new PcBatteryReading(67, "battery", 21600u), LinuxPowerSupply.Parse([bat0, bat1]));
    }

    [Fact]
    public void LinuxFallsBackToCapacityOnly()
    {
        var bat0 = new Dictionary<string, string>
        {
            ["type"] = "Battery",
            ["status"] = "Discharging",
            ["capacity"] = "73",
        };
        Assert.Equal(new PcBatteryReading(73, "battery", null), LinuxPowerSupply.Parse([bat0]));
    }

    [Fact]
    public void LinuxIgnoresDeviceScopeBatteriesAlone()
    {
        var mouse = new Dictionary<string, string>
        {
            ["type"] = "Battery",
            ["scope"] = "Device",
            ["status"] = "Discharging",
            ["capacity"] = "20",
        };
        Assert.Null(LinuxPowerSupply.Parse([mouse]));
    }

    [Fact]
    public void LinuxMouseBatteryPlusSystemBatteryCountsOnlySystemBattery()
    {
        var mouse = new Dictionary<string, string>
        {
            ["type"] = "Battery",
            ["scope"] = "Device",
            ["status"] = "Charging",
            ["capacity"] = "10",
        };
        var bat0 = new Dictionary<string, string>
        {
            ["type"] = "Battery",
            ["status"] = "Discharging",
            ["energy_now"] = "40000000",
            ["energy_full"] = "50000000",
            ["power_now"] = "10000000",
        };
        Assert.Equal(new PcBatteryReading(80, "battery", 14400u), LinuxPowerSupply.Parse([mouse, bat0]));
    }

    [Fact]
    public void LinuxMainsOnlineWithNotChargingIsPlugged()
    {
        var ac = new Dictionary<string, string>
        {
            ["type"] = "Mains",
            ["online"] = "1",
        };
        var bat0 = new Dictionary<string, string>
        {
            ["type"] = "Battery",
            ["status"] = "Not charging",
            ["capacity"] = "99",
        };
        Assert.Equal(new PcBatteryReading(99, "plugged", null), LinuxPowerSupply.Parse([ac, bat0]));
    }

    [Fact]
    public void LinuxChargingDropsRemainingSeconds()
    {
        var bat0 = new Dictionary<string, string>
        {
            ["type"] = "Battery",
            ["status"] = "Charging",
            ["energy_now"] = "30000000",
            ["energy_full"] = "60000000",
            ["power_now"] = "15000000",
        };
        Assert.Equal(new PcBatteryReading(50, "charging", null), LinuxPowerSupply.Parse([bat0]));
    }

    [Fact]
    public void LinuxReadParsesTempSysfsTree()
    {
        var root = Directory.CreateTempSubdirectory("phonebox-power-supply-");
        try
        {
            var ac = Path.Combine(root.FullName, "AC");
            Directory.CreateDirectory(ac);
            File.WriteAllText(Path.Combine(ac, "type"), "Mains\n");
            File.WriteAllText(Path.Combine(ac, "online"), "0\n");

            var mouse = Path.Combine(root.FullName, "hidpp_battery_0");
            Directory.CreateDirectory(mouse);
            File.WriteAllText(Path.Combine(mouse, "type"), "Battery\n");
            File.WriteAllText(Path.Combine(mouse, "scope"), "Device\n");
            File.WriteAllText(Path.Combine(mouse, "capacity"), "15\n");

            var bat0 = Path.Combine(root.FullName, "BAT0");
            Directory.CreateDirectory(bat0);
            File.WriteAllText(Path.Combine(bat0, "type"), "Battery\n");
            File.WriteAllText(Path.Combine(bat0, "present"), "1\n");
            File.WriteAllText(Path.Combine(bat0, "status"), "Discharging\n");
            File.WriteAllText(Path.Combine(bat0, "energy_now"), "24000000\n");
            File.WriteAllText(Path.Combine(bat0, "energy_full"), "48000000\n");
            File.WriteAllText(Path.Combine(bat0, "power_now"), "12000000\n");

            Assert.Equal(new PcBatteryReading(50, "battery", 7200u), LinuxPowerSupply.Read(root.FullName));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void MacPowerSourceSmokeTest()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var reading = MacPowerSource.Read();
        output.WriteLine($"MacPowerSource.Read() => {reading}");
        if (reading is not null) Assert.InRange(reading.Percent, 0, 100);
    }
}
