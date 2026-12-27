namespace PhoneBox.Agent;

/// <summary>
/// The Numpad widget (#909): the 17 keys of a PC keypad, sent through <see cref="KeySender"/>. The phone names one of
/// the fixed key ids below and the widget it comes from; the agent maps the id to the key itself and refuses anything
/// else, and refuses unless that widget is on an enabled page of this phone with its own "control" option on. One
/// request is one press and release: nothing is held down and nothing repeats.
/// </summary>
public sealed class Numpad(ConfigStore config, ILogger<Numpad> log)
{
    public const string WidgetType = "numpad";

    /// <summary>The ids the phone may send, and the <see cref="KeySender"/> key each one presses.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Keys = new Dictionary<string, string>
    {
        ["numlock"] = "numlock", ["divide"] = "numpaddivide", ["multiply"] = "numpadmultiply", ["subtract"] = "numpadsubtract",
        ["add"] = "numpadadd", ["enter"] = "numpadenter", ["decimal"] = "numpaddecimal",
        ["0"] = "numpad0", ["1"] = "numpad1", ["2"] = "numpad2", ["3"] = "numpad3", ["4"] = "numpad4",
        ["5"] = "numpad5", ["6"] = "numpad6", ["7"] = "numpad7", ["8"] = "numpad8", ["9"] = "numpad9",
    };

    internal Func<List<string>, bool> SendCombo { get; set; } = KeySender.SendCombo;
    internal bool Mac { get; set; } = OperatingSystem.IsMacOS();

    // one key at a time, in the order the taps came: two quick taps must not land swapped
    private readonly SemaphoreSlim _sending = new(1, 1);

    /// <summary>
    /// The Numpad widget the phone names, as "pageId/widgetId" ("pageId/stackId:cardId" in a Smart Stack), if it is on
    /// an enabled page this phone shows. Each widget's own "control" option counts, not another one's.
    /// </summary>
    public static WidgetConfig? WidgetFor(AgentConfig c, string? deviceId, string? key) => PanelWidgets.Find(c, deviceId, key, WidgetType);

    /// <summary>Presses one keypad key for the widget the phone names.</summary>
    public async Task<(int Status, string? Error)> Press(string? deviceId, string? widget, string key, CancellationToken ct)
    {
        // looked up by the id only: the phone never sends a key name the agent would parse
        if (!Keys.TryGetValue(key, out var name)) return (404, "no such keypad key");
        if (WidgetFor(config.Get(), deviceId, widget)?.Bool("control") != true)
            return (403, "sending keys is off: turn on \"Send keypad keys to the computer\" in the Numpad widget's settings");
        if (key == "numlock" && Mac) return (409, "a Mac keyboard has no Num Lock key");

        if (!await _sending.WaitAsync(TimeSpan.FromSeconds(2), ct)) return (429, "still sending the previous key");
        try
        {
            // the switch can be turned off (or the widget removed) while this waited
            if (WidgetFor(config.Get(), deviceId, widget)?.Bool("control") != true) return (403, "sending keys was turned off");
            ct.ThrowIfCancellationRequested();
            return SendCombo([name]) ? (200, null) : (500, "the computer refused the key press");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning("numpad {Key}: {Msg}", key, ex.Message);
            // only the agent's own fixed hint goes to the phone as it is (it says what to do); never other exception text
            return (500, ex.Message.Contains(KeySender.AccessibilityHint, StringComparison.Ordinal)
                ? KeySender.AccessibilityHint
                : "the key could not be sent");
        }
        finally { _sending.Release(); }
    }
}
