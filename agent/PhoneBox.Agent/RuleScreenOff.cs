namespace PhoneBox.Agent;

/// <summary>
/// "Also turn the phone's screen off" of a rule's night action (#944): when the first such rule starts to hold, the phone
/// chosen in "Phone to use" gets the sleep key over USB; when none holds any more, it is woken with the panel in front.
/// It reads the rules' state from <see cref="RuleEngine.Active"/>, so the rules themselves know nothing of phones.
/// </summary>
public sealed class RuleScreenOff(ConfigStore config, RuleEngine rules, AdbReverse adb, ILogger<RuleScreenOff> log) : BackgroundService
{
    private readonly RuleScreenPolicy _policy = new(
        () => Wanted(config.Get(), rules.Active()), () => AdbReverse.SessionEnding, adb.ComputerLockHoldsPhone, adb.SleepLitUsbAsync, adb.WakeAsleepAsync);

    /// <summary>Whether a rule that holds now asks for the screen to be off. Not one that runs on chosen phones: the sleep
    /// key goes to the phone chosen in "Phone to use" by its adb serial, which may be one the rule leaves alone.</summary>
    internal static bool Wanted(AgentConfig cfg, IReadOnlyList<string> active) =>
        active.Count > 0 && cfg.Rules.Any(r => r.Enabled && r.Then == "night" && r.ScreenOff && r.Phones is null && active.Contains(r.Id));

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await _policy.StepAsync(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { log.LogWarning("rules: the phone's screen could not be switched: {Msg}", ex.Message); }
            await Task.Delay(1000, ct);
        }
    }

    /// <summary>The agent stops (an update, Quit): nobody would wake the phone later, so it is woken now, within a moment.</summary>
    public override async Task StopAsync(CancellationToken ct)
    {
        await base.StopAsync(ct);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(3));
        try { await _policy.ReleaseAsync(limit.Token, stopping: true); }
        catch (Exception ex) { log.LogInformation("rules: the phone's screen stays off: {Msg}", ex.Message); }
    }
}

/// <summary>
/// The decisions of <see cref="RuleScreenOff"/>, apart from adb so that they can be tested. The sleep key is sent once, when
/// a rule starts to hold: a phone somebody switches on meanwhile stays on. Only a phone that was put to sleep here, and
/// still sleeps, is woken.
/// </summary>
/// <param name="lockHolds">Whether the computer is locked and "follow the computer lock" keeps the phone dark: it is then
/// woken after the unlock, not at the first touch of the mouse on the lock screen.</param>
/// <param name="sleep">Sends the sleep key to the phones that are lit, naming each just before.</param>
/// <param name="wake">Wakes these phones where they still sleep; returns the ids that need no further try.</param>
internal sealed class RuleScreenPolicy(Func<bool> wanted, Func<bool> ending, Func<CancellationToken, bool> lockHolds,
    Func<Action<string>, CancellationToken, Task> sleep, Func<IReadOnlyCollection<string>, CancellationToken, Task<string[]>> wake)
{
    /// <summary>How long a phone that is not connected right now or did not answer is tried again, a second apart.</summary>
    internal const long WakeForMs = 30_000;

    /// <summary>The clock (ms); the tests move it by hand.</summary>
    internal Func<long> Ticks { get; init; } = () => Environment.TickCount64;

    private bool _on;
    private long? _wakeSince;
    private volatile string[] _slept = [];

    public string[] Slept => _slept;

    public async Task StepAsync(CancellationToken ct)
    {
        if (ending()) return; // a process started while Windows ends the session fails (#179)
        if (!wanted())
        {
            _on = false;
            await ReleaseAsync(ct);
            return;
        }
        _wakeSince = null;
        if (_on) return;
        _on = true;
        await sleep(id => _slept = [.. _slept.Union([id])], ct); // one still waiting to be woken from the last time stays ours
    }

    /// <param name="stopping">The agent stops: there is no later unlock to wait for.</param>
    public async Task ReleaseAsync(CancellationToken ct, bool stopping = false)
    {
        if (_slept.Length == 0 || ending()) return;
        if (!stopping && lockHolds(ct)) { _wakeSince = null; return; }
        var since = _wakeSince ??= Ticks();
        var done = await wake(_slept, ct);
        _slept = Ticks() - since >= WakeForMs ? [] : [.. _slept.Except(done)];
        if (_slept.Length == 0) _wakeSince = null;
    }
}
