namespace PhoneBox.Agent;

// A rule's "also turn the phone's screen off" (see RuleScreenOff): the phone side of it.
public sealed partial class AdbReverse
{
    /// <summary>
    /// Sends the sleep key to the chosen phone when it is connected over USB and its screen is on. Over Wi-Fi nothing is
    /// sent: a sleeping phone may drop its Wi-Fi, and then nothing could wake it. <paramref name="ours"/> hears the phone's id
    /// just before the key goes out, so a call that is cut off halfway still leaves it known.
    /// </summary>
    internal async Task SleepLitUsbAsync(Action<string> ours, CancellationToken ct)
    {
        if (ResolveAdb() is not { } adb) return;
        foreach (var d in ChosenUsbPhones())
        {
            var asleep = await AsleepAsync(adb, d, ct);
            if (asleep == true) _ruleWoken.TryRemove(StableIdOf(d), out _); // somebody put it to sleep since: an old wake is over
            if (asleep != false) continue; // dark already, or it can't be told: not ours to wake later
            if (!ChosenUsbPhones().Contains(d)) continue;         // another phone was chosen meanwhile
            _ruleWoken.TryRemove(StableIdOf(d), out _);
            ours(StableIdOf(d));
            try
            {
                await Adb(adb, ["-s", d, "shell", "input", "keyevent", "KEYCODE_SLEEP"], ct);
                log.LogInformation("{Device}: phone screen off (rule)", d);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { log.LogWarning(ex, "{Device}: failed to turn the phone screen off", d); }
        }
    }

    // phones whose wake was begun here but didn't get as far as the panel: awake by our doing, not by somebody's hand
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _ruleWoken = new();

    /// <summary>
    /// Wakes the phones in <paramref name="ids"/> that still sleep, with the panel in front, whether or not they are still the
    /// one chosen in "Phone to use" (a secure lock screen stays and asks). One that is awake already is left alone, whatever it
    /// shows. Returns the ids that need no further try; one that isn't connected or gave no answer is not among them.
    /// </summary>
    internal async Task<string[]> WakeAsleepAsync(IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        if (ResolveAdb() is not { } adb) return [];
        // _devices holds only the phone chosen now. So: the choice of a round with no "Phone to use" set, which keeps its
        // rules for ignored phones and for one attached over USB and Wi-Fi. One that lost its trust meanwhile gets nothing
        var c = cfg.Get();
        var usable = AdbAutoConnect.Choose(_all, new AgentConfig { IgnoredDeviceSerials = c.IgnoredDeviceSerials }, _hwView, auto?.Phones ?? [])
            .Where(d => trust is null || UsbTrust.IsTrusted(c, d)).ToArray();
        List<string> done = [];
        foreach (var id in ids)
        {
            if (usable.FirstOrDefault(d => StableIdOf(d) == id) is not { } device) continue;
            var asleep = await AsleepAsync(adb, device, ct);
            if (asleep is null) continue;
            if (asleep == true || _ruleWoken.ContainsKey(id))
            {
                try { await WakeWithPanelAsync(adb, device, ct, () => _ruleWoken[id] = true); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { log.LogWarning(ex, "{Device}: failed to wake phone screen", device); continue; }
                log.LogInformation("{Device}: phone screen on, panel opened (rule)", device);
            }
            _ruleWoken.TryRemove(id, out _);
            done.Add(id);
        }
        return [.. done];
    }

    /// <summary>Whether the computer is locked while the phone's screen follows its lock, so that the unlock wakes the phone.</summary>
    internal bool ComputerLockHoldsPhone(CancellationToken ct) => WindowsSessionState.Locked
        || cfg.Get().Display.FollowComputerLock && (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()) && ComputerLocked(ct) == true;

    private async Task<bool?> AsleepAsync(string adb, string d, CancellationToken ct)
    {
        try { return Asleep(await Adb(adb, ["-s", d, "shell", "dumpsys", "power"], ct, anyExit: true)); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            log.LogInformation("{Device}: could not read whether the screen is on ({Why})", d, ex.Message);
            return null;
        }
    }

    /// <summary>Reads "mWakefulness=Awake" from a "dumpsys power" dump: true for Asleep and Dozing, null when it isn't there.</summary>
    internal static bool? Asleep(string dump)
    {
        const string key = "mWakefulness=";
        foreach (var line in dump.Split('\n'))
            if (line.Trim() is var text && text.StartsWith(key, StringComparison.Ordinal))
                return text[key.Length..] switch { "Asleep" or "Dozing" => true, "Awake" or "Dreaming" => false, _ => null };
        return null;
    }
}
