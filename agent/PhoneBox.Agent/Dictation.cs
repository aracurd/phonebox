namespace PhoneBox.Agent;

/// <summary>
/// Dictation widget: the phone turns speech into text with its own recognizer and sends the text here, to be typed into
/// the app in front. Off unless the widget's own "Type the text on the computer" option is on, on an enabled page of
/// this phone. Control characters are removed here (a line break would be Enter, which sends a chat message or runs a
/// command), so Enter is pressed only with the widget's "Press Enter after the text" option. The text is never logged.
/// The same switch covers the text typed in the widget's own field and its key row (<see cref="Keys"/> with
/// <see cref="Mods"/>); a pressed key is not logged either. A Camera widget that controls this computer's screen
/// (<see cref="CameraFeeds.Controls"/>) types here too, as a keyboard: its text as it is and any key it names.
/// </summary>
public sealed class Dictation(ConfigStore config, ILogger<Dictation> log)
{
    public const string WidgetType = "dictate";
    /// <summary>
    /// The longest dictation. Its time budget: typing gets at most 3 s + 20 ms a character (23 s, KeySender) plus up to
    /// 2 s waiting for the previous text, inside the phone's 30 s request deadline.
    /// </summary>
    public const int MaxChars = 1000;

    internal Func<string, CancellationToken, bool> TypeText { get; set; } = KeySender.TryTypeText;
    internal Func<List<string>, bool> SendCombo { get; set; } = KeySender.SendCombo;
    internal Func<FocusedApp?> Focused { get; set; } = AppConsole.FocusedNow;
    internal Func<(string Text, bool Private)> ReadClipboard { get; set; } = Clipboard.GetShareableText;
    // sensitive: the phone's text is pasted, not kept (Win+V history, the cloud clipboard and clipboard managers skip it)
    internal Action<string> WriteClipboard { get; set; } = text => Clipboard.SetText(text, sensitive: true);

    /// <summary>The most text the clipboard carries either way: a long document, not a whole log.</summary>
    public const int MaxClipboard = 100_000;
    internal bool CheckElevation { get; set; } = OperatingSystem.IsWindows();
    internal bool AgentElevated { get; set; } = Environment.IsPrivilegedProcess;

    private readonly SemaphoreSlim _typing = new(1, 1);

    /// <summary>One line of plain text: control characters become spaces, runs of spaces one, at most <see cref="MaxChars"/>.</summary>
    public static string Clean(string? text)
    {
        var chars = (text ?? "").Select(ch => char.IsControl(ch) || ch is '\u2028' or '\u2029' ? ' ' : ch).ToArray();
        var line = string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return line.Length > MaxChars ? line[..MaxChars] : line;
    }

    /// <summary>The keys the widget's key row can press: editing and moving, never a shortcut of the computer's own.</summary>
    public static readonly IReadOnlySet<string> Keys = new HashSet<string> { "enter", "backspace", "esc", "tab", "up", "down", "left", "right" };

    /// <summary>The modifiers the key row can hold for its next key. Not Win / Cmd: those open the computer's own menus.</summary>
    public static readonly IReadOnlySet<string> Mods = new HashSet<string> { "ctrl", "alt", "shift" };

    /// <summary>What the keyboard of a Camera widget on the screen adds: it is the computer's own keyboard.</summary>
    public static readonly IReadOnlySet<string> ScreenKeys = new HashSet<string>
        { "delete", "insert", "home", "end", "pageup", "pagedown", "space", "win" };

    /// <summary>
    /// "ctrl,shift" and "left" as one combo (modifiers first, each once), or null when either holds anything outside
    /// <see cref="Keys"/> and <see cref="Mods"/>: the phone sends exactly these names, so nothing is guessed or aliased.
    /// For the <paramref name="screen"/>'s keyboard also <see cref="ScreenKeys"/>, a letter, a digit, F1 to F12 and Win.
    /// </summary>
    public static List<string>? Combo(string? key, string? mods, bool screen = false)
    {
        if (key is null || !(Keys.Contains(key) || screen && ScreenKey(key))) return null;
        var held = (mods ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (held.Any(m => !(Mods.Contains(m) || screen && m == "win")) || held.Distinct().Count() != held.Length || held.Contains(key)) return null;
        return [.. held, key];
    }

    private static bool ScreenKey(string k) => ScreenKeys.Contains(k) || (k.Length == 1 && (k[0] is >= 'a' and <= 'z' || char.IsAsciiDigit(k[0])))
        || (k.Length is 2 or 3 && k[0] == 'f' && int.TryParse(k[1..], out var n) && n is >= 1 and <= 12 && k[1] != '0');

    /// <summary>The screen keyboard's text: as typed, spaces and all, without control characters.</summary>
    public static string Raw(string? text)
    {
        var line = new string((text ?? "").Where(ch => !char.IsControl(ch) && ch is not '\u2028' and not '\u2029').ToArray());
        return line.Length > MaxChars ? line[..MaxChars] : line;
    }

    // the dictation widget with its switch on, or a Camera widget that controls this computer's screen
    private (WidgetConfig W, bool Screen)? Typer(string? deviceId, string? widget, CameraRoute route)
    {
        var cfg = config.Get();
        if (PanelWidgets.Find(cfg, deviceId, widget, WidgetType) is { } d) return d.Bool("control") == true ? (d, false) : null;
        return PanelWidgets.Find(cfg, deviceId, widget, CameraFeeds.WidgetType) is { } c && CameraFeeds.Controls(cfg, c, route) ? (c, true) : null;
    }

    public async Task<(int Status, string? Error)> TypeAsync(string? deviceId, string? widget, string? text, CancellationToken ct,
        CameraRoute route = CameraRoute.Local)
    {
        if (Typer(deviceId, widget, route) is not var (_, screen)) return Off;
        if ((text ?? "").Length > MaxChars * 2) return (413, "the text is too long"); // the phone keeps to MaxChars
        var line = screen ? Raw(text) : Clean(text);
        if (line.Length == 0) return (400, "nothing to type");
        if (Refused() is { } refused) return refused;

        if (!await _typing.WaitAsync(TimeSpan.FromSeconds(2), ct)) return (429, "still typing the previous text");
        try
        {
            // the switch can be turned off while this waited for the previous text: decide with the settings of now
            if (Typer(deviceId, widget, route) is not var (w, nowScreen) || nowScreen != screen) return (403, "typing was turned off");
            // and the app in front too: an administrator window may have come to the front meanwhile
            if (Refused() is { } refusedNow) return refusedNow;
            var enter = !screen && w.Bool("enter") == true;
            ct.ThrowIfCancellationRequested();
            // a trailing space keeps the next dictation from running into this one; the screen's keyboard types key by key
            if (!TypeText(enter || screen ? line : line + " ", ct)) return (500, "the computer refused the typing");
            // a cancelled request never presses Enter: that would send or run what the caller gave up on
            ct.ThrowIfCancellationRequested();
            if (enter && !SendCombo(["enter"])) return (500, "the computer refused the Enter key");
            return (200, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning("dictation: typing failed ({Type})", ex.GetType().Name); // never the text
            return (500, "the text could not be typed");
        }
        finally { _typing.Release(); }
    }

    /// <summary>
    /// One key from the widget's key row, with the modifiers held for it, behind the same switch as the text. It waits
    /// for a text still being typed, so a Backspace or Enter right after Send lands after that text, not inside it.
    /// </summary>
    public async Task<(int Status, string? Error)> PressAsync(string? deviceId, string? widget, string? key, string? mods, CancellationToken ct,
        CameraRoute route = CameraRoute.Local)
    {
        if (Typer(deviceId, widget, route) is not var (_, screen)) return Off;
        if (Combo(key, mods, screen) is not { } combo) return (400, "not a key the dictation widget can press");
        if (Refused() is { } refused) return refused;

        if (!await _typing.WaitAsync(TimeSpan.FromSeconds(2), ct)) return (429, "still typing the previous text");
        try
        {
            if (Typer(deviceId, widget, route) is not var (_, nowScreen) || nowScreen != screen) return (403, "typing was turned off");
            if (Refused() is { } refusedNow) return refusedNow;
            ct.ThrowIfCancellationRequested();
            return SendCombo(combo) ? (200, null) : (500, "the computer refused the key");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning("dictation: a key failed ({Type})", ex.GetType().Name); // never which key
            return (500, "the key could not be pressed");
        }
        finally { _typing.Release(); }
    }

    /// <summary>The computer's clipboard text, for the screen's own keyboard only: the dictation widget never reads it.</summary>
    public (int Status, string? Text, string? Error) CopyFromComputer(string? deviceId, string? widget, CameraRoute route = CameraRoute.Local)
    {
        if (Typer(deviceId, widget, route) is not (_, true)) return (403, null, ScreenOnly);
        try
        {
            var (text, hidden) = ReadClipboard();
            // a password manager's copy stays on this computer, as clipboard history leaves it out
            if (hidden) return (403, null, "the copied text is marked private (a password manager's), so it stays on the computer");
            return (200, text.Length > MaxClipboard ? text[..MaxClipboard] : text, null);
        }
        catch (Exception ex)
        {
            log.LogWarning("screen clipboard: reading failed ({Type})", ex.GetType().Name); // never the text
            return (500, null, "the computer's clipboard could not be read");
        }
    }

    /// <summary>The phone's text onto the computer's clipboard, then pasted where the computer's cursor is.</summary>
    public async Task<(int Status, string? Error)> PasteAsync(string? deviceId, string? widget, string? text, CancellationToken ct,
        CameraRoute route = CameraRoute.Local)
    {
        if (Typer(deviceId, widget, route) is not (_, true)) return (403, ScreenOnly);
        if (string.IsNullOrEmpty(text)) return (400, "nothing to paste");
        if (text.Length > MaxClipboard) return (413, "the text is too long");
        if (Refused() is { } refused) return refused;

        if (!await _typing.WaitAsync(TimeSpan.FromSeconds(2), ct)) return (429, "still typing the previous text");
        try
        {
            if (Typer(deviceId, widget, route) is not (_, true)) return (403, "typing was turned off");
            ct.ThrowIfCancellationRequested();
            WriteClipboard(text);
            // the write can take seconds: a request given up meanwhile must not paste
            ct.ThrowIfCancellationRequested();
            // Cmd on a Mac: KeySender sends "win" as Cmd there
            return SendCombo([OperatingSystem.IsMacOS() ? "win" : "ctrl", "v"]) ? (200, null) : (500, "the computer refused the paste");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning("screen clipboard: pasting failed ({Type})", ex.GetType().Name);
            return (500, "the text could not be pasted");
        }
        finally { _typing.Release(); }
    }

    private const string ScreenOnly = "only a Camera widget that controls this computer's screen shares the clipboard";

    private static readonly (int, string?) Off =
        (403, "typing is off: turn on \"Type the text on the computer\" in the dictation widget's settings");

    // Windows drops input to an app running as administrator without a word (UIPI): say so instead
    private (int, string?)? Refused() => CheckElevation && Focused() is { Elevated: true } && !AgentElevated
        ? (409, "the app in front runs as administrator, so Windows doesn't let the agent type into it")
        : null;
}

public sealed record ClipboardPaste(string? Text);
