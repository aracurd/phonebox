using System.Text.Json;
using Xunit;

namespace PhoneBox.Agent.Tests;

/// <summary>Any LibreHardwareMonitor sensor as a metric (#1345): reading the tree, its units, and which sensors the phone gets.</summary>
public class LhmSensorsTests
{
    // the shape LibreHardwareMonitor's HttpServer writes, with a chip under the mainboard
    private const string Tree = """
        {"id":0,"Text":"Sensor","Value":"Value","Children":[{"id":1,"Text":"DESKTOP","Value":"","Children":[
          {"id":2,"Text":"ASUS ROG","HardwareId":"/motherboard","Value":"","Children":[
            {"id":3,"Text":"Nuvoton NCT6798D","HardwareId":"/lpc/nct6798d/0","Value":"","Children":[
              {"id":4,"Text":"Voltages","Value":"","Children":[
                {"id":5,"Text":"Vcore","Value":"1,248 V","SensorId":"/lpc/nct6798d/0/voltage/0","Type":"Voltage","Children":[]}]},
              {"id":6,"Text":"Fans","Value":"","Children":[
                {"id":7,"Text":"Fan #1","Value":"1450 RPM","SensorId":"/lpc/nct6798d/0/fan/0","Type":"Fan","Children":[]},
                {"id":8,"Text":"Fan #2","Value":"-","SensorId":"/lpc/nct6798d/0/fan/1","Type":"Fan","Children":[]}]}]}]},
          {"id":9,"Text":"SSD","HardwareId":"/nvme/0","Value":"","Children":[
            {"id":10,"Text":"Throughput","Value":"","Children":[
              {"id":11,"Text":"Read Rate","Value":"1,5 MB/s","SensorId":"/nvme/0/throughput/1","Type":"Throughput","Children":[]}]},
            null, 5]}]}]}
        """;

    private static List<LhmSensorReading> Read(string json, params string[]? wanted)
    {
        using var doc = JsonDocument.Parse(json);
        return LhmSensors.Read(doc.RootElement, wanted is { Length: > 0 } ? wanted.ToHashSet() : null);
    }

    [Fact]
    public void EverySensorComesWithItsHardwareAndUnit() => Assert.Equal(
        [new("/lpc/nct6798d/0/voltage/0", "Vcore", "Nuvoton NCT6798D", 1.248, "V"),
         new("/lpc/nct6798d/0/fan/0", "Fan #1", "Nuvoton NCT6798D", 1450, "RPM"),
         new("/nvme/0/throughput/1", "Read Rate", "SSD", 1.5 * 1024 * 1024, "B/s")], Read(Tree));

    [Fact]
    public void OnlyTheWantedOnesAreRead()
    {
        Assert.Equal("Fan #1", Assert.Single(Read(Tree, "/lpc/nct6798d/0/fan/0", "/gone/0")).Name);
        using var doc = JsonDocument.Parse(Tree);
        Assert.Empty(LhmSensors.Read(doc.RootElement, new HashSet<string>()));
    }

    [Fact]
    public void AVersionWithoutIdsIsReadByNames()
    {
        const string old = """
            {"Text":"Sensor","Children":[{"Text":"PC","Children":[{"Text":"Board","Children":[{"Text":"Fans","Children":[
              {"Text":"Fan #1","Value":"900 RPM","Children":[]}]}]}]}]}
            """;
        var fan = Assert.Single(Read(old));
        Assert.Equal(new LhmSensorReading("Board/Fans/Fan #1", "Fan #1", "Board", 900, "RPM"), fan);
        Assert.Equal(fan, Assert.Single(Read(old, fan.Id)));
    }

    [Theory]
    [InlineData("45,0 °C", 45, "°C")]
    [InlineData("113.0 °F", 45, "°C")]
    [InlineData("-12.096 V", -12.096, "V")]
    [InlineData("0,350 A", 0.35, "A")]
    [InlineData("120.0 L/h", 120, "L/h")]
    [InlineData("42.0 %", 42, "%")]
    [InlineData("2,0 KB/s", 2048, "B/s")]
    [InlineData("1.000", 1, "")]
    public void AValueKeepsItsUnit(string text, double value, string unit)
    {
        var read = LhmSensors.Parse(text);
        Assert.Equal((value, unit), (Math.Round(read!.Value.Value, 6), read.Value.Unit));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("Value")]
    [InlineData("1.02:03:04")]
    [InlineData("NaN °C")]
    public void WhatIsNoNumberIsNoSensor(string? text) => Assert.Null(LhmSensors.Parse(text));

    [Fact]
    public void ThePhoneGetsOnlyWhatWidgetsOnEnabledPagesShow()
    {
        WidgetConfig W(string type, object metric, string sensor)
        {
            var w = new WidgetConfig { Type = type };
            w.Set(type == "chart" ? "metrics" : "metric", metric);
            w.Set("sensor", sensor);
            return w;
        }
        var cfg = new AgentConfig { Pages = [
            new PageConfig { Widgets = [W("stat", "sensor", "/a"), W("gauge", "sensor", "/a"), W("chart", new[] { "cpu", "sensor" }, "/b"),
                W("stat", "cpu", "/left-over"), W("stat", "sensor", ""), W("stat", "sensor", new string('x', LhmSensors.MaxIdLength + 1))] },
            new PageConfig { Enabled = false, Widgets = [W("stat", "sensor", "/off")] }] };
        Assert.Equal(["/a", "/b"], LhmSensors.Shown(cfg).Order());
    }

    [Fact]
    public void TheWholeListStaysOnTheComputer()
    {
        Assert.False(Lan.AllowedOverLan("/api/sensors"));
        var snap = new PcSnapshot(1, null, "", 1, 2, null, 0, 0, [], 1);
        Assert.DoesNotContain("sensors", JsonSerializer.Serialize(snap, JsonSerializerOptions.Web));
    }
}
