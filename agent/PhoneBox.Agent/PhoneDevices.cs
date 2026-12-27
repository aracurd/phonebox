namespace PhoneBox.Agent;

/// <summary>
/// The phone mic as seen from the phone: its state in /api/state (for a Custom HTML widget) and the shortcut command
/// that acts on it, so the panel needs no new widget or app build:
/// <list type="bullet">
/// <item><c>builtin:phone-mic</c>: toggles mute (args "mute" / "unmute" set it); as a toggle key it shows on while live.</item>
/// <item><c>builtin:phone-mic-power</c> (#1780): starts or stops recording the phone's mic, as the switch in Settings does
/// (args "on" / "off" set it). Off ends the recording on the phone, so Android's microphone sign goes away; mute doesn't.</item>
/// </list>
/// Set once by Program; null in tests and on platforms without it.
/// </summary>
public static class PhoneDevices
{
    public const string MicCmd = "builtin:phone-mic";

    public const string MicPowerCmd = "builtin:phone-mic-power";

    public static PhoneMic? Mic { get; set; }

    public static bool IsCommand(string? cmd) => cmd is MicCmd or MicPowerCmd;

    /// <summary>Runs one of the commands; throws with a message for the phone when it cannot.</summary>
    public static void Run(string cmd, string? args)
    {
        switch (cmd)
        {
            case MicCmd:
                if (Mic is not { Enabled: true } mic) throw new InvalidOperationException("the phone mic is off in the agent's settings");
                switch ((args ?? "").Trim().ToLowerInvariant())
                {
                    case "mute": mic.SetMuted(true); break;
                    case "unmute": mic.SetMuted(false); break;
                    default: mic.Toggle(); break;
                }
                break;
            case MicPowerCmd:
                bool? wanted = (args ?? "").Trim().ToLowerInvariant() switch
                {
                    "" or "toggle" => null,
                    "on" => true,
                    "off" => false,
                    _ => throw new InvalidOperationException("builtin:phone-mic-power takes on, off or no arguments"),
                };
                if (Mic is null) throw new InvalidOperationException("the phone mic is not ready yet");
                if (Mic.SetEnabled(wanted) is { } error) throw new InvalidOperationException(error);
                break;
        }
    }

    /// <summary>The power key's state: the mic is switched on, whether or not a phone is connected and muted or not.</summary>
    public static bool? MicPowerOn => Mic?.Enabled;

    /// <summary>A toggle key's state: the mic counts as on while it is live and not muted.</summary>
    public static bool? MicOn => Mic is { Enabled: true } m ? m.State == "live" && !m.Muted : null;
}
