using System.Net;
using System.Text;
using System.Text.Json;

namespace PhoneBox.Agent;

public sealed record StreamerBotAction(string Id, string Name);
/// <summary>The answer to the picker in Settings: Streamer.bot's own actions, or the kind of failure.</summary>
public sealed record StreamerBotList(IReadOnlyList<StreamerBotAction> Actions, string? ErrorKind);

/// <summary>
/// Runs an action of the Streamer.bot on this computer, for a Control Deck action of the kind "streamerbot" (#2559), over
/// the HTTP server Streamer.bot has (Servers/Clients › HTTP Server). It asks 127.0.0.1 only, whatever the settings say, and
/// makes two requests: the list of actions for the picker in Settings, and "run this one", by its id and without arguments.
/// </summary>
internal sealed class StreamerBot : IDisposable
{
    internal const string Kind = "streamerbot";
    internal const int DefaultPort = 7474;
    internal const string NotAllowed = "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings";

    /// <summary>
    /// Whether a Macro pad or Script pad on an enabled page has its own option on (off by default) and shows this control:
    /// removing or hiding the pad, or leaving the control out of its list, takes the right to run it away.
    /// </summary>
    internal static bool Allowed(AgentConfig c, string id) => c.Widgets(enabledPagesOnly: true).Any(w =>
        w.Type is "macro-pad" or "script-pad" && w.Bool("streamerbot") == true
        && (w.Opt("ids") is not { ValueKind: not JsonValueKind.Null } ids // without a list the pad shows every control
            || ids.ValueKind == JsonValueKind.Array
            && (ids.GetArrayLength() == 0 || ids.EnumerateArray().Any(i => i.ValueKind == JsonValueKind.String && i.GetString() == id))));
    internal const string NoAnswer = "Streamer.bot does not answer. Is its HTTP server on?", NotChosen = "Choose a Streamer.bot action in the computer’s Control Deck settings";
    private const int MaxBytes = 4 * 1024 * 1024, MaxActions = 2000;
    private readonly HttpClient _http;

    public StreamerBot() : this(new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(3) })) { }
    internal StreamerBot(HttpClient http)
    {
        _http = http;
        _http.Timeout = TimeSpan.FromSeconds(6);
        _http.MaxResponseContentBufferSize = MaxBytes;
    }

    /// <summary>The port typed in the action's Device field; Streamer.bot's own when it is empty, null when it is no port.</summary>
    internal static int? Port(string? typed) =>
        string.IsNullOrWhiteSpace(typed) ? DefaultPort : int.TryParse(typed.Trim(), System.Globalization.NumberStyles.None, null, out var p) && p is > 0 and <= 65535 ? p : null;

    private static Uri At(int port, string path) => new($"http://127.0.0.1:{port}/{path}");

    public async Task<StreamerBotList> List(string? typedPort, CancellationToken ct)
    {
        if (Port(typedPort) is not { } port) return new([], "port");
        try
        {
            using var response = await _http.GetAsync(At(port, "GetActions"), ct);
            if (!response.IsSuccessStatusCode) return new([], "notStreamerBot");
            using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("actions", out var list) || list.ValueKind != JsonValueKind.Array)
                return new([], "notStreamerBot");
            var actions = new List<StreamerBotAction>();
            foreach (var a in list.EnumerateArray().Take(MaxActions))
                if (a.ValueKind == JsonValueKind.Object && Text(a, "id") is { } id && Guid.TryParse(id, out var guid) && JellyfinMonitor.Clean(Text(a, "name"), 200) is { } name)
                    actions.Add(new(guid.ToString(), name));
            return new(actions.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList(), null);
        }
        catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (JsonException) { return new([], "notStreamerBot"); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException) { return new([], "unreachable"); }
    }

    /// <summary>Runs the action once; a request that fails is not repeated. Streamer.bot says that it took it, not how it went.</summary>
    public async Task<DeckResult> Run(DeckAction action, CancellationToken ct)
    {
        if (Port(action.Device) is not { } port || !Guid.TryParse(action.Target, out var id)) return new(false, NotChosen);
        using var content = new StringContent(JsonSerializer.Serialize(new { action = new { id = id.ToString() } }), Encoding.UTF8, "application/json");
        try
        {
            using var response = await _http.PostAsync(At(port, "DoAction"), content, ct);
            return response.IsSuccessStatusCode ? new(true) : new(false, NoAnswer);
        }
        catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException) { return new(false, NoAnswer); }
    }

    private static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public void Dispose() => _http.Dispose();
}
