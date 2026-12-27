using System.Text.Json;
using Xunit;

namespace PhoneBox.Agent.Tests;

/// <summary>
/// A key that switches one saved setting (builtin:notify-sound, Phone mic) while the settings page is open must not cost
/// the page its edits (#2570): its save goes through and keeps the switch. Every other change in between is a conflict.
/// </summary>
public sealed class SaveAfterSwitchKeyTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pb-switch-save-").FullName;
    private readonly ConfigStore _store;

    public SaveAfterSwitchKeyTests()
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, """{"weather":{"city":"Riga"}}""");
        _store = new ConfigStore(path);
    }

    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>The page as it loaded: its settings and the version it will send.</summary>
    private (AgentConfig Page, long Version) Load()
    {
        var (config, version) = _store.GetLive();
        return (JsonSerializer.Deserialize<AgentConfig>(JsonSerializer.Serialize(config, ConfigStore.WriteOpts), ConfigStore.ReadOpts)!, version);
    }

    private string? Save(AgentConfig page, long version, Action? beforeWrite = null) =>
        SettingsSave.Commit(_store, JsonSerializer.Serialize(page, ConfigStore.WriteOpts), version, beforeWrite: beforeWrite).Error;

    [Fact]
    public void ThePagesEditsAndTheSwitchAreBothKept()
    {
        var (page, version) = Load();
        Assert.Null(_store.SetNotifySound(true));
        Assert.Null(_store.SetPhoneMic(true));
        page.Weather.City = "Tartu";
        Assert.Null(Save(page, version));
        var saved = _store.Get();
        Assert.Equal("Tartu", saved.Weather.City);
        Assert.True(saved.Display.NotifySound);
        Assert.True(saved.PhoneMic.Enabled);
    }

    [Fact]
    public void ASwitchThePageChangedItselfStaysAsThePageHasIt()
    {
        var (page, version) = Load();
        _store.SetNotifySound(true);
        _store.SetNotifySound(false); // on and off again on the phone
        page.Display.NotifySound = true;
        Assert.Null(Save(page, version));
        Assert.True(_store.Get().Display.NotifySound);
    }

    [Fact]
    public void AKeyPressedWhileTheSaveRunsIsKeptToo()
    {
        var (page, version) = Load();
        page.Weather.City = "Tartu";
        var pressed = false;
        Assert.Null(Save(page, version, () => { if (!pressed) { pressed = true; _store.SetNotifySound(true); } }));
        Assert.Equal("Tartu", _store.Get().Weather.City);
        Assert.True(_store.Get().Display.NotifySound);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnotherChangeInBetweenIsStillAConflict(bool switchFirst)
    {
        var (page, version) = Load();
        if (switchFirst) _store.SetNotifySound(true);
        var (other, otherVersion) = Load();
        other.Weather.City = "Vilnius";
        Assert.Null(Save(other, otherVersion));
        if (!switchFirst) _store.SetNotifySound(true);
        page.Weather.City = "Tartu";
        Assert.Equal(ConfigStore.Conflict, Save(page, version));
        Assert.Equal("Vilnius", _store.Get().Weather.City);
    }

    [Fact]
    public void AFileWrittenByHandInBetweenIsStillAConflict()
    {
        var (page, version) = Load();
        _store.SetNotifySound(true);
        _store.Touch();
        Assert.Equal(ConfigStore.Conflict, Save(page, version));
    }
}
