using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

/// <summary>Battery care with two shortcuts: keys that act on this computer never count as a power switch (#2289).</summary>
[Collection("Shortcut lock hooks")] // LockComputer is static
public sealed class ChargeGuardShortcutTests
{
    [Fact]
    public async Task ALockKeyPickedAsPowerOffNeverLocksTheComputer()
    {
        var before = Shortcuts.LockComputer;
        var locks = 0;
        Shortcuts.LockComputer = () => locks++;
        try
        {
            await using var f = new ChargeRecoveryFixture(gateOff: false);
            f.ConfigureShortcuts("""[{"id":"lock","label":"Lock","cmd":"builtin:lock"}]""", on: "lock", off: "lock");
            foreach (var action in new[] { "off", "on" })
                Assert.Contains("'Lock' acts on this computer", await f.Guard.Switch(f.Settings, action));
            Assert.Equal(0, locks);
        }
        finally { Shortcuts.LockComputer = before; }
    }

    [Theory]
    [InlineData("builtin:lock", null, true)]
    [InlineData(" Builtin:Monitor-Off ", null, true)]
    [InlineData("builtin:screens", null, true)]
    [InlineData("plug.exe", "builtin:mute", true, true)]
    [InlineData("plug.exe", "builtin:mute", false, false)] // not an on / off key: the leftover off command never runs
    [InlineData("uhubctl", null, false)]
    [InlineData("builtin:macro", null, false)] // its steps may switch a plug
    [InlineData("https://plug.local/off", "https://plug.local/on", false, true)]
    public void OnlyKeysForTheComputerItselfAreRefused(string cmd, string? offCmd, bool refused, bool toggle = false) =>
        Assert.Equal(refused, ChargeGuard.ActsOnComputer(new Shortcut { Cmd = cmd, OffCmd = offCmd, Toggle = toggle }));

    [Theory]
    [InlineData("builtin:macro")]
    [InlineData("builtin:cycle")]
    public async Task AMacroOrCycleThatReachesALockKeyNeverLocksTheComputer(string cmd)
    {
        var before = Shortcuts.LockComputer;
        var locks = 0;
        Shortcuts.LockComputer = () => locks++;
        try
        {
            await using var f = new ChargeRecoveryFixture(gateOff: false);
            var indirect = cmd == "builtin:macro"
                ? "{\"id\":\"off-by\",\"label\":\"Off by macro\",\"cmd\":\"builtin:macro\",\"steps\":[\"shortcut:lock\"]}"
                : "{\"id\":\"off-by\",\"label\":\"Off by cycle\",\"cmd\":\"builtin:cycle\",\"cycle\":[\"lock\",\"usb\"]}";
            f.ConfigureShortcuts("[{\"id\":\"lock\",\"label\":\"Lock\",\"cmd\":\"builtin:lock\"},{\"id\":\"usb\",\"label\":\"USB off\",\"cmd\":\"uhubctl\"}," + indirect + "]", on: "usb", off: "off-by");
            Assert.Contains("'Lock' acts on this computer", await f.Guard.Switch(f.Settings, "off"));
            Assert.Equal(0, locks);
        }
        finally { Shortcuts.LockComputer = before; }
    }

    [Theory]
    [InlineData("lock", "power off")]
    [InlineData("macro", "power off")]
    [InlineData("cycle", "power on")]
    public void SaveRefusesBatteryCareWhosePowerShortcutActsOnTheComputer(string chosen, string action)
    {
        const string keys = """
            [{"id":"lock","label":"Lock","cmd":"builtin:lock"},
             {"id":"macro","label":"Macro","cmd":"builtin:macro","steps":["shortcut:lock"]},
             {"id":"cycle","label":"Cycle","cmd":"builtin:cycle","cycle":["lock","usb"]},
             {"id":"usb","label":"USB off","cmd":"uhubctl"}]
            """;
        var on = action == "power on" ? chosen : "usb";
        var off = action == "power off" ? chosen : "usb";
        var dir = Path.Combine(Path.GetTempPath(), "phonebox-charge-acting-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new ConfigStore(Path.Combine(dir, "config.json"));
            var error = store.Save("{\"shortcuts\":" + keys + ",\"charge\":{\"enabled\":true,\"method\":\"shortcuts\",\"onShortcut\":\"" + on + "\",\"offShortcut\":\"" + off + "\"}}");
            Assert.Equal($"Battery care's {action} shortcut 'Lock' acts on this computer and can't switch the phone's power; choose another shortcut", error);
            Assert.False(store.Get().Charge.Enabled);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void AnUnrelatedChangeSavesWithALegacyLockingBatteryCare()
    {
        const string keys = """[{"id":"lock","label":"Lock","cmd":"builtin:lock"}]""";
        var dir = Path.Combine(Path.GetTempPath(), "phonebox-charge-acting-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, "{\"port\":8780,\"shortcuts\":" + keys + ",\"charge\":{\"enabled\":true,\"method\":\"shortcuts\",\"onShortcut\":\"lock\",\"offShortcut\":\"lock\"}}");
            // a fresh store saves before reading anything, as the installer's port change does
            Assert.Null(new ConfigStore(path).Save("{\"port\":8781,\"shortcuts\":" + keys + ",\"charge\":{\"enabled\":true,\"method\":\"shortcuts\",\"onShortcut\":\"lock\",\"offShortcut\":\"lock\"}}"));
            Assert.Equal(8781, new ConfigStore(path).Get().Port);
            // and a store that read the settings first saves an unrelated edit too
            var read = new ConfigStore(path);
            Assert.Equal(8781, read.Get().Port);
            Assert.Null(read.Save("{\"port\":8782,\"shortcuts\":" + keys + ",\"charge\":{\"enabled\":true,\"method\":\"shortcuts\",\"onShortcut\":\"lock\",\"offShortcut\":\"lock\"}}"));
            Assert.Equal(8782, read.Get().Port);
            Assert.Equal("lock", read.Get().Charge.OffShortcut); // the saved battery care choice stays as it was
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Theory]
    [InlineData(true, "macro", "power off")]
    [InlineData(false, "lock", "power on")]
    public void AChosenOrReEnabledLockKeyIsStillRefusedBesideALegacyOne(bool wasEnabled, string chosen, string action)
    {
        const string keys = """
            [{"id":"lock","label":"Lock","cmd":"builtin:lock"},
             {"id":"macro","label":"Macro","cmd":"builtin:macro","steps":["shortcut:lock"]}]
            """;
        var dir = Path.Combine(Path.GetTempPath(), "phonebox-charge-acting-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, "{\"shortcuts\":" + keys + ",\"charge\":{\"enabled\":" + (wasEnabled ? "true" : "false") + ",\"method\":\"shortcuts\",\"onShortcut\":\"lock\",\"offShortcut\":\"lock\"}}");
            var store = new ConfigStore(path);
            var error = store.Save("{\"shortcuts\":" + keys + ",\"charge\":{\"enabled\":true,\"method\":\"shortcuts\",\"onShortcut\":\"lock\",\"offShortcut\":\"" + chosen + "\"}}");
            Assert.Equal($"Battery care's {action} shortcut 'Lock' acts on this computer and can't switch the phone's power; choose another shortcut", error);
            Assert.Equal(wasEnabled, store.Get().Charge.Enabled); // the refused save left the stored settings unchanged
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void AShorterRouteToAnActingKeyIsStillFound()
    {
        // the long branch reaches x at depth four and its lock at depth five: the shorter root -> x -> lock must still be checked
        var cfg = new AgentConfig
        {
            Shortcuts =
            [
                new Shortcut { Id = "lock", Label = "Lock", Cmd = "builtin:lock" },
                new Shortcut { Id = "x", Label = "X", Cmd = "builtin:macro", Steps = ["shortcut:lock"] },
                new Shortcut { Id = "c", Label = "C", Cmd = "builtin:macro", Steps = ["shortcut:x"] },
                new Shortcut { Id = "b", Label = "B", Cmd = "builtin:macro", Steps = ["shortcut:c"] },
                new Shortcut { Id = "a", Label = "A", Cmd = "builtin:macro", Steps = ["shortcut:b"] },
                new Shortcut { Id = "root", Label = "Root", Cmd = "builtin:macro", Steps = ["if:push:never-set", "shortcut:a", "endif", "shortcut:x"] },
            ],
        };
        Assert.Equal("Lock", ChargeGuard.ActsOnComputer(cfg, "root")?.Label);
    }

    [Theory]
    [InlineData("shortcut :lock")]
    [InlineData("shortcut: lock")]
    [InlineData(" SHORTCUT : lock ")]
    [InlineData("Shortcut:lock")]
    public void MacroStepsAreReadLikeTheExecutor(string step)
    {
        var cfg = new AgentConfig
        {
            Shortcuts =
            [
                new Shortcut { Id = "lock", Label = "Lock", Cmd = "builtin:lock" },
                new Shortcut { Id = "m", Label = "M", Cmd = "builtin:macro", Steps = [step] },
            ],
        };
        Assert.Equal("Lock", ChargeGuard.ActsOnComputer(cfg, "m")?.Label);
    }

    [Fact]
    public void OnlyTheReferencesTheCommandRunsAreFollowed()
    {
        AgentConfig Config(string cmd, List<string>? steps = null, List<string>? cycle = null) => new()
        {
            Shortcuts =
            [
                new Shortcut { Id = "lock", Label = "Lock", Cmd = "builtin:lock" },
                new Shortcut { Id = "usb", Label = "USB", Cmd = "uhubctl" },
                new Shortcut { Id = "k", Label = "K", Cmd = cmd, Steps = steps, Cycle = cycle },
            ],
        };
        Assert.Null(ChargeGuard.ActsOnComputer(Config("uhubctl", steps: ["shortcut:lock"]), "k")); // a program never runs steps
        Assert.Null(ChargeGuard.ActsOnComputer(Config("uhubctl", cycle: ["lock"]), "k")); // nor a cycle list
        Assert.Null(ChargeGuard.ActsOnComputer(Config("builtin:macro", steps: ["wait:1"], cycle: ["lock"]), "k")); // a macro runs only its steps
        Assert.Null(ChargeGuard.ActsOnComputer(Config("builtin:cycle", steps: ["shortcut:lock"], cycle: ["usb"]), "k")); // a cycle runs only its keys
        Assert.Equal("Lock", ChargeGuard.ActsOnComputer(Config("builtin:macro", steps: ["shortcut:lock"], cycle: ["usb"]), "k")?.Label);
        Assert.Equal("Lock", ChargeGuard.ActsOnComputer(Config("builtin:cycle", steps: ["wait:1"], cycle: ["lock"]), "k")?.Label);
    }

    [Fact]
    public void AStepWithAByteOrderMarkIsNotAShortcutReference()
    {
        // .NET Trim keeps U+FEFF, so the executor reads the kind as "\uFEFFshortcut" (an unknown step) and never runs the lock
        var cfg = new AgentConfig
        {
            Shortcuts =
            [
                new Shortcut { Id = "lock", Label = "Lock", Cmd = "builtin:lock" },
                new Shortcut { Id = "m", Label = "M", Cmd = "builtin:macro", Steps = ["\uFEFFshortcut:lock"] },
            ],
        };
        Assert.Null(ChargeGuard.ActsOnComputer(cfg, "m"));
    }

    [Fact]
    public void ASupersededSnapshotGetsTheConflictNotTheChargeError()
    {
        const string keys = """[{"id":"lock","label":"Lock","cmd":"builtin:lock"}]""";
        var dir = Path.Combine(Path.GetTempPath(), "phonebox-charge-acting-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, "{\"shortcuts\":" + keys + ",\"charge\":{\"enabled\":true,\"method\":\"shortcuts\",\"onShortcut\":\"lock\",\"offShortcut\":\"lock\"}}");
            var store = new ConfigStore(path);
            var (_, staleVersion) = store.GetLive(); // a policy caller reads the legacy snapshot
            // another window repairs battery care meanwhile
            Assert.Null(store.Save("{\"shortcuts\":" + keys + ",\"charge\":{\"enabled\":false,\"method\":\"shortcuts\",\"onShortcut\":\"lock\",\"offShortcut\":\"lock\"}}"));
            // the stale policy save (still Lock, on the version it read) is a conflict, not a charging repair message
            Assert.Equal(ConfigStore.Conflict, store.Save("{\"shortcuts\":" + keys + ",\"charge\":{\"enabled\":true,\"method\":\"shortcuts\",\"onShortcut\":\"lock\",\"offShortcut\":\"lock\"}}", staleVersion));
            Assert.False(store.Get().Charge.Enabled);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void PersistGeneratedWritesTokensWithALegacyLockingBatteryCare()
    {
        var dir = Path.Combine(Path.GetTempPath(), "phonebox-charge-acting-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, """{"shortcuts":[{"id":"lock","label":"Lock","cmd":"builtin:lock"}],"charge":{"enabled":true,"method":"shortcuts","onShortcut":"lock","offShortcut":"lock"}}""");
            var store = new ConfigStore(path);
            var token = store.Get().Lan.Token;
            Assert.False(string.IsNullOrWhiteSpace(token));
            store.PersistGenerated();
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            Assert.Equal(token, doc.RootElement.GetProperty("lan").GetProperty("token").GetString());
            Assert.Null(store.Save(File.ReadAllText(path))); // the legacy choice itself is already saved, so it stays allowed
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void SaveStillLetsTheUserTurnBatteryCareOffWhenALockKeyWasSaved()
    {
        const string keys = """[{"id":"lock","label":"Lock","cmd":"builtin:lock"}]""";
        var dir = Path.Combine(Path.GetTempPath(), "phonebox-charge-acting-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, "{\"shortcuts\":" + keys + ",\"charge\":{\"enabled\":true,\"method\":\"shortcuts\",\"onShortcut\":\"lock\",\"offShortcut\":\"lock\"}}");
            var store = new ConfigStore(path);
            Assert.Null(store.Save("{\"shortcuts\":" + keys + ",\"charge\":{\"enabled\":false,\"method\":\"shortcuts\",\"onShortcut\":\"lock\",\"offShortcut\":\"lock\"}}"));
            Assert.False(store.Get().Charge.Enabled);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
