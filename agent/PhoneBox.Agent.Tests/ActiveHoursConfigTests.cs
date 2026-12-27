using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

public sealed class ActiveHoursConfigTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("phonebox-hours-");
    private string PathToConfig => Path.Combine(_directory.FullName, "config.json");

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"codexBar":{"rotate":false}}""")]
    [InlineData("""{"codexBar":{"activeHours":null}}""")]
    public void OldAndNullSettingsDefaultToWeekdaysWithTheFeatureOff(string json)
    {
        File.WriteAllText(PathToConfig, json);
        AssertDefaults(new ConfigStore(PathToConfig).Get().CodexBar.ActiveHours);
    }

    [Theory]
    [InlineData("""["fri","mon","fri"]""", """["mon","fri"]""", "09:00", "18:00")]
    [InlineData("""["sun","sat","fri","thu","wed","tue","mon"]""", """["mon","tue","wed","thu","fri","sat","sun"]""", "00:00", "23:59")]
    [InlineData("""["fri"]""", """["fri"]""", "22:00", "02:00")]
    public void ValidScheduleRoundTripsAndReachesThePhone(string days, string expectedDays, string start, string end)
    {
        var store = new ConfigStore(PathToConfig);
        string Json(bool enabled) => JsonSerializer.Serialize(new
        {
            codexBar = new { rotate = false, pageSize = 3, activeHours = new { enabled, days = JsonSerializer.Deserialize<string[]>(days), start, end } },
        });
        Assert.Null(store.Save(Json(true)));

        var reloaded = new ConfigStore(PathToConfig).Get();
        Assert.False(reloaded.CodexBar.Rotate);
        Assert.Equal(3, reloaded.CodexBar.PageSize);
        var schedule = Assert.IsType<ActiveHoursConfig>(reloaded.CodexBar.ActiveHours);
        Assert.True(schedule.Enabled);
        Assert.Equal(JsonSerializer.Deserialize<string[]>(expectedDays), schedule.Days);
        Assert.Equal(start, schedule.Start);
        Assert.Equal(end, schedule.End);

        var publicConfig = JsonSerializer.SerializeToElement(reloaded.ToPublic(), ConfigStore.WriteOpts).GetProperty("codexBar");
        var publicBar = JsonSerializer.SerializeToElement(reloaded.CodexBar.ForPhone(), ConfigStore.WriteOpts);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(schedule, ConfigStore.WriteOpts), publicBar.GetProperty("activeHours")));
        Assert.True(JsonElement.DeepEquals(publicBar, publicConfig));
        Assert.False(publicConfig.TryGetProperty("extraCodexHomes", out _));

        Assert.Null(store.Save(Json(false)));
        var disabled = Assert.IsType<ActiveHoursConfig>(new ConfigStore(PathToConfig).Get().CodexBar.ActiveHours);
        Assert.False(disabled.Enabled);
        Assert.Equal(schedule.Days, disabled.Days);
        Assert.Equal((schedule.Start, schedule.End), (disabled.Start, disabled.End));
    }

    [Theory]
    [InlineData("""{"enabled":true,"days":[]}""")]
    [InlineData("""{"enabled":true,"days":["never"]}""")]
    [InlineData("""{"enabled":true,"days":["mon",4]}""")]
    [InlineData("""{"enabled":true,"days":null}""")]
    [InlineData("""{"enabled":true,"start":"18:00"}""")]
    [InlineData("""{"enabled":true,"end":"24:00"}""")]
    [InlineData("""{"enabled":true,"end":"12:60"}""")]
    [InlineData("""{"enabled":true,"start":"9:00"}""")]
    [InlineData("""{"enabled":true,"start":"09:00Z"}""")]
    [InlineData("""{"enabled":true,"start":"09:00\n"}""")]
    [InlineData("""{"enabled":true,"start":900}""")]
    [InlineData("""{"enabled":"true","start":"07:00"}""")]
    [InlineData("""true""")]
    public void BadSchedulesAreRejectedOnSaveAndOnlyResetTheScheduleOnDisk(string schedule)
    {
        const string valid = """{"codexBar":{"rotate":false,"activeHours":{"enabled":true,"start":"07:00"}}}""";
        File.WriteAllText(PathToConfig, valid);
        var store = new ConfigStore(PathToConfig);
        var bad = $$$"""{"codexBar":{"rotate":false,"activeHours":{{{schedule}}}}}""";
        Assert.NotNull(store.Save(bad));
        Assert.Equal(valid, File.ReadAllText(PathToConfig));

        File.WriteAllText(PathToConfig, bad);
        var recovered = new ConfigStore(PathToConfig).Get();
        Assert.False(recovered.CodexBar.Rotate);
        AssertDefaults(recovered.CodexBar.ActiveHours);
    }

    private static void AssertDefaults(ActiveHoursConfig? value)
    {
        var schedule = Assert.IsType<ActiveHoursConfig>(value);
        Assert.False(schedule.Enabled);
        Assert.Equal(["mon", "tue", "wed", "thu", "fri"], schedule.Days);
        Assert.Equal(("09:00", "18:00"), (schedule.Start, schedule.End));
    }

    public void Dispose() => _directory.Delete(recursive: true);
}
