using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace PhoneBox.Agent.Tests;

/// <summary>builtin:notify-sound (#1835): a key or a rule switches Display › Sound when a notification arrives.</summary>
public sealed class NotifySoundKeyTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pb-notify-sound-").FullName;
    private readonly ConfigStore _store;
    private readonly PushStore _push;

    public NotifySoundKeyTests()
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, """
            {"weather":{"city":"Riga"},"shortcuts":[
              {"id":"snd","label":"Sound","cmd":"builtin:notify-sound","stateKey":"left-over","offCmd":"left-over.exe"},
              {"id":"on","label":"On","cmd":"builtin:notify-sound","args":" ON "},
              {"id":"off","label":"Off","cmd":"builtin:notify-sound","args":"off"},
              {"id":"bad","label":"Bad","cmd":"builtin:notify-sound","args":"loud"}]}
            """);
        _store = new ConfigStore(path);
        _push = new PushStore(NullLogger<PushStore>.Instance, Path.Combine(_dir, "data.json"));
        Shortcuts.NotifySoundOn = () => _store.Get().Display.NotifySound;
        Shortcuts.SaveNotifySound = _store.SetNotifySound;
    }

    public void Dispose()
    {
        Shortcuts.NotifySoundOn = null;
        Shortcuts.SaveNotifySound = null;
        _push.Dispose();
        Directory.Delete(_dir, true);
    }

    private bool On => new ConfigStore(Path.Combine(_dir, "config.json")).Get().Display.NotifySound; // as saved
    private string? Run(string id) => Shortcuts.Run(_store.Get(), id, NullLogger.Instance, _push);
    private bool? Lit(string id) => Shortcuts.State(_store.Get().Shortcuts.Single(s => s.Id == id), _push, null);

    [Fact]
    public void ATapSwitchesTheSavedSettingAndLightsTheKey()
    {
        Assert.False(On);
        Assert.False(Lit("snd"));
        Assert.Null(Run("snd"));
        Assert.True(On);
        Assert.True(Lit("snd"));
        Assert.Null(Run("snd"));
        Assert.False(On);
        Assert.Equal("Riga", _store.Get().Weather.City); // the rest of the file stays
    }

    [Fact]
    public void OnAndOffOnlySetIt()
    {
        Assert.Null(Run("off"));
        Assert.False(On);
        Assert.Null(Run("on"));
        var version = _store.Version;
        Assert.Null(Run("on"));
        Assert.True(On);
        Assert.Equal(version, _store.Version); // nothing to change: the file is not written again
        Assert.Null(Run("off"));
        Assert.False(On);
        Assert.Contains("takes on, off", Run("bad"));
        Assert.False(On);
    }

    [Fact]
    public void AFileThatCannotBeReadIsNotWritten()
    {
        var path = Path.Combine(_dir, "config.json");
        const string broken = "{ not json";
        File.WriteAllText(path, broken);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));
        Assert.NotNull(_store.SetNotifySound(true));
        Assert.Equal(broken, File.ReadAllText(path));
    }

    [Fact]
    public void ARuleRunsTheKeyOnceAndUndoesNothing()
    {
        Shortcut Key(string id) => _store.Get().Shortcuts.Single(s => s.Id == id);
        Assert.False(Shortcuts.SwitchesBack(Key("snd")));
        Assert.False(Shortcuts.SwitchesBack(Key("on")));
        Assert.False(Shortcuts.SwitchesBack(Key("off")));
        Assert.False(Shortcuts.SwitchesBack(Key("bad")));
        Assert.True(Shortcuts.SwitchesBack(new Shortcut { Cmd = "builtin:mute" }));
        Assert.True(Shortcuts.SwitchesBack(new Shortcut { Cmd = "lamp.exe", Toggle = true }));
        Assert.False(Shortcuts.SwitchesBack(new Shortcut { Cmd = "lamp.exe" }));
    }
}
