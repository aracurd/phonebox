using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

/// <summary>Linux session lock (systemd-logind LockedHint) and compositor DPMS monitoring tests (#1824).</summary>
public sealed class LinuxSessionLockTests
{
    [Theory]
    [InlineData("(<true>,)\n", true)]
    [InlineData("(<false>,)\n", false)]
    [InlineData("(true,)", true)]
    [InlineData("(false,)", false)]
    [InlineData("Error: GDBus.Error:org.freedesktop.DBus.Error.AccessDenied", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ParsesGdbusBooleanReplies(string? raw, bool? expected) =>
        Assert.Equal(expected, LinuxSessionLock.ParseGdbusBool(raw));

    [Theory]
    [InlineData("yes\n", true)]
    [InlineData("no\n", false)]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("1", true)]
    [InlineData("0", false)]
    [InlineData("unknown", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ParsesLoginctlBooleanReplies(string? raw, bool? expected) =>
        Assert.Equal(expected, LinuxSessionLock.ParseLoginctlBool(raw));

    [Theory]
    [InlineData("2", "2")]
    [InlineData(" c1 ", "c1")]
    [InlineData("session_1-a", "session_1-a")]
    [InlineData("--help", null)]
    [InlineData("../auto", null)]
    [InlineData("2; rm -rf /", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ValidatesSessionIdsBeforePassingToLoginctl(string? raw, string? expected) =>
        Assert.Equal(expected, LinuxSessionLock.SafeSessionId(raw));

    [Fact]
    public void GdbusSuccessSkipsLoginctlFallback()
    {
        List<string> calls = [];
        string? Run(string tool, string[] args)
        {
            calls.Add(tool);
            return tool == "gdbus" ? "(<true>,)\n" : "no\n";
        }

        Assert.True(LinuxSessionLock.ReadLogindLocked(Run, _ => "2"));
        Assert.Equal(["gdbus"], calls);
    }

    [Fact]
    public void MissingGdbusFallsBackToLoginctlWithSessionId()
    {
        string[]? capturedArgs = null;
        string? Run(string tool, string[] args)
        {
            if (tool == "gdbus") return null;
            capturedArgs = args;
            return "yes\n";
        }

        Assert.True(LinuxSessionLock.ReadLogindLocked(Run, name => name == "XDG_SESSION_ID" ? "42" : null));
        Assert.Equal(["show-session", "42", "-p", "LockedHint", "--value"], capturedArgs);
    }

    [Fact]
    public void InvalidOrMissingSessionIdFallsBackToAuto()
    {
        string[]? capturedArgs = null;
        string? Run(string tool, string[] args)
        {
            if (tool == "gdbus") return null;
            capturedArgs = args;
            return "no\n";
        }

        Assert.False(LinuxSessionLock.ReadLogindLocked(Run, name => name == "XDG_SESSION_ID" ? "--bad" : null));
        Assert.Equal(["show-session", "auto", "-p", "LockedHint", "--value"], capturedArgs);
    }

    [Fact]
    public void HyprlandMonitorsAllOffReturnsTrueAndAnyOnReturnsFalse()
    {
        const string allOff = """
            [
              {"name":"DP-1","disabled":false,"dpmsStatus":false},
              {"name":"HDMI-A-1","disabled":false,"dpmsStatus":false}
            ]
            """;
        const string oneOn = """
            [
              {"name":"DP-1","disabled":false,"dpmsStatus":true},
              {"name":"HDMI-A-1","disabled":false,"dpmsStatus":false}
            ]
            """;
        const string disabledOnIgnored = """
            [
              {"name":"DP-1","disabled":false,"dpmsStatus":false},
              {"name":"HDMI-A-1","disabled":true,"dpmsStatus":true}
            ]
            """;

        Assert.True(LinuxSessionLock.ParseHyprlandMonitorsOff(allOff));
        Assert.False(LinuxSessionLock.ParseHyprlandMonitorsOff(oneOn));
        Assert.True(LinuxSessionLock.ParseHyprlandMonitorsOff(disabledOnIgnored));
        Assert.Null(LinuxSessionLock.ParseHyprlandMonitorsOff("[]"));
        Assert.Null(LinuxSessionLock.ParseHyprlandMonitorsOff("{not json"));
    }

    [Fact]
    public void SwayOutputsAllActiveOffReturnsTrueAndInactiveIgnored()
    {
        const string allOff = """
            [
              {"name":"DP-1","active":true,"dpms":false},
              {"name":"HDMI-A-1","active":false,"dpms":true}
            ]
            """;
        const string activeOn = """
            [
              {"name":"DP-1","active":true,"dpms":true}
            ]
            """;

        Assert.True(LinuxSessionLock.ParseSwayOutputsOff(allOff));
        Assert.False(LinuxSessionLock.ParseSwayOutputsOff(activeOn));
        Assert.Null(LinuxSessionLock.ParseSwayOutputsOff("[]"));
    }

    [Fact]
    public void CompositorToolsAreOnlyRunWhenTheirSessionEnvironmentIsPresent()
    {
        List<string> calls = [];
        string? Run(string tool, string[] _) { calls.Add(tool); return null; }

        Assert.Null(LinuxSessionLock.ReadMonitorsOff(Run, _ => null));
        Assert.Empty(calls);

        LinuxSessionLock.ReadMonitorsOff(Run, k => k == "HYPRLAND_INSTANCE_SIGNATURE" ? "sig123" : null);
        Assert.Equal(["hyprctl"], calls);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(true, null, true)]
    [InlineData(false, null, false)]
    [InlineData(null, true, true)]
    [InlineData(null, false, false)]
    [InlineData(null, null, null)]
    public void CombinesSessionLockAndMonitorDpmsStates(bool? sessionLocked, bool? monitorsOff, bool? expected) =>
        Assert.Equal(expected, LinuxSessionLock.Combine(sessionLocked, monitorsOff));

    [Fact]
    public async Task ScreenSynchronizerSleepsOnDpmsOffAndWakesOnDpmsOnWithoutDuplicates()
    {
        var dpmsOn = true;
        List<(string Device, bool Locked)> events = [];
        string? Run(string tool, string[] _) => tool switch
        {
            "gdbus" => "(<false>,)\n",
            "hyprctl" => $$$"""[{"name":"DP-1","disabled":false,"dpmsStatus":{{{(dpmsOn ? "true" : "false")}}}}]""",
            _ => null,
        };
        string? Env(string k) => k == "HYPRLAND_INSTANCE_SIGNATURE" ? "sig" : null;

        var sync = new ScreenSynchronizer(
            _ => LinuxSessionLock.Read(Run, Env),
            (device, locked, _) => { events.Add((device, locked)); return Task.CompletedTask; });

        // Initial awake state applied once; second poll with same state is a no-op.
        Assert.True(await sync.ReconcileAsync(["USB123"], CancellationToken.None));
        Assert.True(await sync.ReconcileAsync(["USB123"], CancellationToken.None));
        Assert.Single(events);
        Assert.Equal(("USB123", false), events[0]);

        // Monitor DPMS turns off while session is unlocked -> sleeps tablet once.
        dpmsOn = false;
        Assert.True(await sync.ReconcileAsync(["USB123"], CancellationToken.None));
        Assert.True(await sync.ReconcileAsync(["USB123"], CancellationToken.None));
        Assert.Equal(2, events.Count);
        Assert.Equal(("USB123", true), events[1]);

        // Monitor wakes -> wakes tablet once.
        dpmsOn = true;
        Assert.True(await sync.ReconcileAsync(["USB123"], CancellationToken.None));
        Assert.Equal(3, events.Count);
        Assert.Equal(("USB123", false), events[2]);
    }
}
