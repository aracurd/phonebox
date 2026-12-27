using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// Follows the current macOS or Linux session lock (and, on Linux, optional compositor monitor power-off / DPMS)
/// while the option is enabled. On Windows it runs the lock, sleep and resume follower instead
/// (<see cref="WindowsSessionPolicy"/>), which listens to Windows' own events.
/// </summary>
public sealed class SessionLockMonitor(ConfigStore cfg, AdbReverse adb, ILogger<SessionLockMonitor> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var windows = StartWindowsFollower();
        var warned = false;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (cfg.Get().Display.FollowComputerLock && (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()))
                {
                    var available = await adb.SyncSessionAsync(ct);
                    if (!available && !warned)
                    {
                        log.LogWarning(OperatingSystem.IsLinux()
                            ? "Lock sync is unavailable; neither org.freedesktop.login1 (LockedHint) nor a supported compositor DPMS check answered"
                            : "Lock sync is unavailable; start the agent in the macOS GUI session");
                    }
                    warned = !available;
                }
                else
                {
                    await adb.ResetSessionAsync(ct);
                    warned = false;
                }
                // Linux starts a tool or two for each look; macOS asks in this process
                await Task.Delay(TimeSpan.FromSeconds(OperatingSystem.IsLinux() ? 2 : 1), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                log.LogWarning(ex, OperatingSystem.IsLinux()
                    ? "Could not follow the Linux session lock"
                    : "Could not follow the macOS session lock");
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }
    }

    /// <summary>The Windows follower, or null off Windows (and in the cross-platform build, which has no Windows events).</summary>
    private WindowsSessionFollower? StartWindowsFollower()
    {
#if WINDOWS
        if (!OperatingSystem.IsWindows()) return null;
        var policy = new WindowsSessionPolicy(() => cfg.Get().WindowsSession.Follow, () => AdbReverse.SessionEnding, adb.ChosenPhoneControl, log);
        return new WindowsSessionFollower(new WindowsSessionEvents(), policy);
#else
        return null;
#endif
    }
}

/// <summary>Reads the caller's window-server session. An absent lock key means unlocked.</summary>
internal static class MacSessionLock
{
    public static bool? IsLocked()
    {
        if (!OperatingSystem.IsMacOS()) return null;
        var session = CGSessionCopyCurrentDictionary();
        if (session == IntPtr.Zero) return null;
        try
        {
            var onConsole = GetBoolean(session, "kCGSSessionOnConsoleKey");
            var locked = GetBoolean(session, "CGSSessionScreenIsLocked");
            return onConsole == false || locked == true;
        }
        finally { CFRelease(session); }
    }

    private static bool? GetBoolean(IntPtr dictionary, string name)
    {
        var key = CFStringCreateWithCString(IntPtr.Zero, name, 0x08000100); // UTF-8
        if (key == IntPtr.Zero) return null;
        try
        {
            var value = CFDictionaryGetValue(dictionary, key);
            return value == IntPtr.Zero || CFGetTypeID(value) != CFBooleanGetTypeID()
                ? null : CFBooleanGetValue(value) != 0;
        }
        finally { CFRelease(key); }
    }

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static extern IntPtr CGSessionCopyCurrentDictionary();
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", CharSet = CharSet.Ansi)]
    private static extern IntPtr CFStringCreateWithCString(IntPtr allocator, string text, uint encoding);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern IntPtr CFDictionaryGetValue(IntPtr dictionary, IntPtr key);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern nint CFGetTypeID(IntPtr value);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern nint CFBooleanGetTypeID();
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern byte CFBooleanGetValue(IntPtr value);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern void CFRelease(IntPtr value);
}

/// <summary>
/// Reads the local Linux session lock state from systemd-logind (<c>org.freedesktop.login1.Session.LockedHint</c>)
/// and, where the active compositor reports it (Hyprland <c>hyprctl monitors -j</c>, Sway <c>swaymsg -t get_outputs</c>),
/// whether all enabled monitors are powered off (DPMS off). Every tool is started with <c>ProcessStartInfo.ArgumentList</c>.
/// </summary>
internal static class LinuxSessionLock
{
    public static bool? IsLocked(CancellationToken ct) => OperatingSystem.IsLinux() ? Read((tool, args) => RunTool(tool, args, ct), Environment.GetEnvironmentVariable) : null;

    internal static bool? Read(Func<string, string[], string?> run, Func<string, string?> env) =>
        Combine(ReadLogindLocked(run, env), ReadMonitorsOff(run, env));

    /// <summary>True when either the session is locked or all active monitors are powered off; null when neither source answered.</summary>
    internal static bool? Combine(bool? sessionLocked, bool? monitorsOff)
    {
        if (sessionLocked == true || monitorsOff == true) return true;
        if (sessionLocked == false || monitorsOff == false) return false;
        return null;
    }

    internal static bool? ReadLogindLocked(Func<string, string[], string?> run, Func<string, string?> env)
    {
        var gdbus = run("gdbus", [
            "call", "--system",
            "--dest", "org.freedesktop.login1",
            "--object-path", "/org/freedesktop/login1/session/auto",
            "--method", "org.freedesktop.DBus.Properties.Get",
            "org.freedesktop.login1.Session", "LockedHint",
        ]);
        if (ParseGdbusBool(gdbus) is { } locked) return locked;

        var sessionId = SafeSessionId(env("XDG_SESSION_ID")) ?? "auto";
        var loginctl = run("loginctl", ["show-session", sessionId, "-p", "LockedHint", "--value"]);
        return ParseLoginctlBool(loginctl);
    }

    internal static bool? ReadMonitorsOff(Func<string, string[], string?> run, Func<string, string?> env)
    {
        if (!string.IsNullOrWhiteSpace(env("HYPRLAND_INSTANCE_SIGNATURE")))
        {
            if (ParseHyprlandMonitorsOff(run("hyprctl", ["monitors", "-j"])) is { } off) return off;
        }
        if (!string.IsNullOrWhiteSpace(env("SWAYSOCK")))
        {
            if (ParseSwayOutputsOff(run("swaymsg", ["-t", "get_outputs"])) is { } off) return off;
        }
        return null;
    }

    internal static bool? ParseGdbusBool(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        var s = output.Trim();
        if (s is "(<true>,)" or "(true,)" or "<true>" or "true") return true;
        if (s is "(<false>,)" or "(false,)" or "<false>" or "false") return false;
        return null;
    }

    internal static bool? ParseLoginctlBool(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        return output.Trim().ToLowerInvariant() switch
        {
            "yes" or "true" or "1" => true,
            "no" or "false" or "0" => false,
            _ => null,
        };
    }

    internal static string? SafeSessionId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var s = id.Trim();
        if (s[0] == '-') return null;
        return s.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') ? s : null;
    }

    /// <summary>True when at least one enabled Hyprland monitor reports dpmsStatus and every enabled one is off.</summary>
    internal static bool? ParseHyprlandMonitorsOff(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            var seen = 0;
            var anyOn = false;
            foreach (var mon in doc.RootElement.EnumerateArray())
            {
                if (mon.ValueKind != JsonValueKind.Object) continue;
                if (mon.TryGetProperty("disabled", out var dis) && dis.ValueKind == JsonValueKind.True) continue;
                if (!mon.TryGetProperty("dpmsStatus", out var dpms)) continue;
                if (dpms.ValueKind == JsonValueKind.True) { seen++; anyOn = true; }
                else if (dpms.ValueKind == JsonValueKind.False) { seen++; }
            }
            return seen == 0 ? null : !anyOn;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>True when at least one active Sway output reports dpms and every active one is off.</summary>
    internal static bool? ParseSwayOutputsOff(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            var seen = 0;
            var anyOn = false;
            foreach (var o in doc.RootElement.EnumerateArray())
            {
                if (o.ValueKind != JsonValueKind.Object) continue;
                if (o.TryGetProperty("active", out var active) && active.ValueKind == JsonValueKind.False) continue;
                if (!o.TryGetProperty("dpms", out var dpms)) continue;
                if (dpms.ValueKind == JsonValueKind.True) { seen++; anyOn = true; }
                else if (dpms.ValueKind == JsonValueKind.False) { seen++; }
            }
            return seen == 0 ? null : !anyOn;
        }
        catch (JsonException) { return null; }
    }

    private static string? RunTool(string tool, string[] args, CancellationToken ct)
    {
        var path = ToolProcess.Find(tool);
        if (path is null) return null;
        try
        {
            var psi = new ProcessStartInfo(path);
            foreach (var a in args) psi.ArgumentList.Add(a);
            var result = Task.Run(() => ToolProcess.RunAsync(psi, TimeSpan.FromSeconds(2), ct))
                .GetAwaiter().GetResult();
            return result.ExitCode == 0 ? result.Output : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; } // the agent stops: the tool was killed
        catch { return null; }
    }
}
