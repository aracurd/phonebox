using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PhoneBox.Agent;

/// <summary>
/// The local port (#682) for the installers, behind <c>--print-install-dir</c>: an agent from before the setting knows
/// neither flag, only prints its folder, and setup then knows that it starts on 8765 whatever it is told.
/// <list type="bullet">
/// <item><c>--write-port &lt;file&gt; [--wanted-port &lt;port&gt;]</c> describes the saved port, or the one setup was
/// given (<see cref="Describe"/>).</item>
/// <item><c>--save-port &lt;port&gt;</c> saves one, as Settings › System › Local port does (<see cref="Save"/>).</item>
/// </list>
/// The agent reads the port at its next start, and moves the AI agents' hooks there (<see cref="HookPorts"/>).
/// </summary>
internal static class InstallerPort
{
    /// <summary>How many ports above 8765 are tried for one to offer.</summary>
    internal const int Tries = 100;

    /// <summary>Handles the two flags (either, both or neither); an error to show, or null.</summary>
    internal static string? Run(string[] args, string configPath, bool defaultConfig)
    {
        var writeAt = Array.IndexOf(args, "--write-port");
        if (writeAt >= 0)
        {
            if (writeAt + 1 >= args.Length) return "--write-port needs a file";
            var saved = AgentEndpoint.SavedPort(configPath);
            var port = saved;
            var wantedAt = Array.IndexOf(args, "--wanted-port");
            if (wantedAt >= 0 && (wantedAt + 1 >= args.Length || !TryPort(args[wantedAt + 1], out port)))
                return "The local port must be " + AgentEndpoint.Rule;
            var lines = Describe(saved, port, WifiPort(configPath),
                p => Lan.PortProblem(p, IPAddress.Loopback), p => ListeningPorts.ProgramOn(IPAddress.Loopback, p));
            try { File.WriteAllLines(args[writeAt + 1], lines); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return $"Could not write {args[writeAt + 1]}: {ex.Message}";
            }
        }
        var saveAt = Array.IndexOf(args, "--save-port");
        if (saveAt >= 0)
        {
            if (saveAt + 1 >= args.Length || !TryPort(args[saveAt + 1], out var port))
                return "The local port must be " + AgentEndpoint.Rule;
            // as at a first start: the defaults with the pages of this system, which the agent would write itself
            if (defaultConfig) AppPaths.EnsureConfig();
            if (Save(configPath, port) is { } error) return error;
            AppPaths.RestrictConfig(configPath);
        }
        return null;
    }

    /// <summary>
    /// <c>key=value</c> lines: <c>saved</c>, the saved port; <c>port</c>, the one asked about (the saved one unless setup
    /// was given one). When the agent could not use it: <c>problem</c> (<c>in-use</c>, <c>reserved</c>, <c>failed</c>, as
    /// <see cref="Lan.PortProblem"/> says, or <c>wifi</c>: it is the Wi-Fi port), <c>program</c> (on Windows the program
    /// that listens on it, as "Code (PID 23788)") and <c>free</c>, the first port above 8765 to offer instead, if any.
    /// </summary>
    internal static List<string> Describe(int saved, int port, int wifiPort, Func<int, string?> problem, Func<int, string?> program)
    {
        var lines = new List<string> { $"saved={saved.ToString(CultureInfo.InvariantCulture)}", $"port={port.ToString(CultureInfo.InvariantCulture)}" };
        // the agent would start, with Wi-Fi off (see Program.cs), and Settings refuses the same port for both
        var why = port == wifiPort ? "wifi" : problem(port);
        if (why is null) return lines;
        lines.Add($"problem={why}");
        if (why is "in-use" or "reserved" && program(port) is { } name)
            lines.Add($"program={name.ReplaceLineEndings(" ")}");
        var free = Enumerable.Range(AgentEndpoint.DefaultPort + 1, Tries)
            .FirstOrDefault(p => p != port && p != wifiPort && problem(p) is null);
        if (free != 0) lines.Add($"free={free.ToString(CultureInfo.InvariantCulture)}");
        return lines;
    }

    /// <summary>
    /// Saves <paramref name="port"/> as the local port through <see cref="ConfigStore.Save(string, long?)"/>, as the
    /// settings page does; an error, or null. A settings file that cannot be read is left alone: saved from the defaults
    /// <see cref="ConfigStore.Get"/> falls back to, it would lose everything else.
    /// </summary>
    internal static string? Save(string configPath, int port)
    {
        if (!AgentEndpoint.Valid(port)) return "The local port must be " + AgentEndpoint.Rule;
        JsonObject settings;
        AgentConfig read, current;
        try
        {
            settings = File.Exists(configPath)
                ? JsonNode.Parse(File.ReadAllText(configPath), null, new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                }) as JsonObject ?? throw new JsonException("the settings are not a JSON object")
                // a new file, as the defaults have it: a file without the trusted USB phones is taken for one an earlier
                // version wrote (UsbTrust.Migrate)
                : new JsonObject { ["trustedUsbSerials"] = new JsonArray() };
            // a name in another case would be read in place of the new one (case-insensitive, the last one wins)
            foreach (var key in settings.Select(p => p.Key).Where(k => k.Equals("port", StringComparison.OrdinalIgnoreCase)).ToList())
                settings.Remove(key);
            // as the agent reads them, leaving out a value of the wrong type; the save gets them as read, so its own
            // checks (two quota accounts with one label) see what the file holds rather than what normalizing keeps
            read = ConfigLoad.Read(settings.ToJsonString()).Config;
            // the Wi-Fi port the agent would use: a "lan": null or a port out of range is put back first, as ConfigStore does
            current = ConfigStore.Normalize(ConfigLoad.Read(settings.ToJsonString()).Config);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException)
        {
            return $"Could not read the settings ({configPath}): {ex.Message}";
        }
        if (port == current.Lan.Port) return $"Port {port} is the Wi-Fi port (Settings › Wi-Fi): choose another one";
        // the settings as the agent read them, not the file's text: a hand-written value of the wrong type that the
        // agent leaves out would fail the save's own check, and the save keeps the file as written first
        // (config.json.unreadable) when it left something out
        read.Port = port;
        string json;
        // a number the reader takes and the writer does not (1e400 is infinity): an error for setup, as any other
        try { json = JsonSerializer.Serialize(read, ConfigStore.WriteOpts); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or JsonException)
        {
            return $"Could not save the settings ({configPath}): {ex.Message}";
        }
        return new ConfigStore(configPath).Save(json);
    }

    private static bool TryPort(string text, out int port) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && AgentEndpoint.Valid(port);

    /// <summary>The saved Wi-Fi port, as the agent starts with it (its default when the settings cannot be read).</summary>
    private static int WifiPort(string configPath) =>
        File.Exists(configPath) ? new ConfigStore(configPath).Get().Lan.Port : new LanConfig().Port;
}
