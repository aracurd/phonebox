using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// Settings › Phone connection › Wi-Fi ADB › Show QR code (#2317): Android's "Pair device with QR code". The code holds a
/// random name and password, new each time. The phone that scans it opens a pairing service under that name on the local
/// network; the agent looks for exactly that name in adb's mDNS list, pairs with the password, then finds the same phone's
/// Wireless debugging port in the list and connects. It looks only while the code is on screen: <see cref="Life"/> at most,
/// and no longer than <see cref="Unwatched"/> after the settings page last asked how it goes. One code at a time.
/// The password is never logged or sent back, and goes to adb on standard input like the six-digit code.
/// </summary>
internal sealed partial class WifiAdbQr
{
    internal const string Waiting = "waiting", Connecting = "connecting", Done = "done", Failed = "failed", Expired = "expired";

    /// <summary>What the settings page is told: the state, the kind of failure (<see cref="WifiAdb.Messages"/>), the seconds
    /// left to scan the code, and whether the phone is a remembered one now.</summary>
    internal sealed record Status(string State, string? ErrorKind = null, int SecondsLeft = 0, bool Remembered = false);

    /// <summary>A new code: its id (to ask about it) and its picture.</summary>
    internal sealed record Shown(string Id, string Svg, int Seconds);

    /// <summary>The adb calls, so that tests need no adb: the mDNS list, a pairing and a connection.</summary>
    internal interface IAdb
    {
        Task<string> Services(CancellationToken ct);
        Task<WifiAdb.Outcome> Pair(string address, string password, CancellationToken ct);
        Task<WifiAdb.Outcome> Connect(string address, bool remember, string? serial, CancellationToken ct);
    }

    internal TimeSpan Life { get; init; } = TimeSpan.FromMinutes(2);
    internal TimeSpan Every { get; init; } = TimeSpan.FromSeconds(1.5);
    internal TimeSpan Unwatched { get; init; } = TimeSpan.FromSeconds(10);
    /// <summary>How long a paired phone has to show its Wireless debugging port.</summary>
    internal TimeSpan ConnectLimit { get; init; } = TimeSpan.FromSeconds(20);

    private sealed class Session(string id, string name, string password, bool remember, long now, TimeSpan life)
    {
        public string Id => id;
        public string Name => name;
        public string Password => password;
        public bool Remember => remember;
        public long EndsAt => now + (long)life.TotalMilliseconds;
        public long SeenAt = now;
        public volatile Status Status = new(Waiting);
        public readonly CancellationTokenSource Stop = new();
        public Task? Work;
    }

    private readonly Lock _lock = new();
    private Session? _current;

    /// <summary>Starts a new code; one that is still shown ends.</summary>
    internal Shown Start(IAdb adb, bool remember)
    {
        // letters and digits only: the code's text has separators of its own (";" ":" "," "\")
        var name = "phonebox-" + RandomNumberGenerator.GetString(Letters, 10);
        var password = RandomNumberGenerator.GetString(Letters, 16);
        var session = new Session(RandomNumberGenerator.GetString(Letters, 16), name, password, remember, Environment.TickCount64, Life);
        lock (_lock)
        {
            _current?.Stop.Cancel();
            _current = session;
            session.Work = Task.Run(() => RunAsync(session, adb));
        }
        return new(session.Id, PairingCodes.Svg(CodeText(name, password)), (int)Life.TotalSeconds);
    }

    private const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";

    /// <summary>The text Android's "Pair device with QR code" reads.</summary>
    internal static string CodeText(string name, string password) => $"WIFI:T:ADB;S:{name};P:{password};;";

    /// <summary>How the code <paramref name="id"/> is doing; null for one that is not the last one shown.</summary>
    internal Status? Look(string? id)
    {
        lock (_lock)
        {
            if (_current is not { } s || s.Id != id) return null;
            s.SeenAt = Environment.TickCount64;
            var status = s.Status;
            return status.State == Waiting ? status with { SecondsLeft = (int)Math.Max(0, (s.EndsAt - s.SeenAt + 999) / 1000) } : status;
        }
    }

    /// <summary>The page took the code away.</summary>
    internal void Hide(string? id)
    {
        lock (_lock)
        {
            if (_current is not { } s || s.Id != id) return;
            s.Stop.Cancel();
            _current = null;
        }
    }

    /// <summary>The name in the code shown last (tests).</summary>
    internal string? ShownName { get { lock (_lock) return _current?.Name; } }

    /// <summary>Waits for the code shown last (tests).</summary>
    internal Task Settled() { lock (_lock) return _current?.Work ?? Task.CompletedTask; }

    private async Task RunAsync(Session s, IAdb adb)
    {
        var ct = s.Stop.Token;
        try
        {
            s.Status = await PairAsync(s, adb, ct);
        }
        catch (OperationCanceledException) { s.Status = new(Expired); }
        catch (Exception ex) when (ex is IOException or TimeoutException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            s.Status = new(Failed, "adb");
        }
    }

    /// <summary>The settings page still asks how it goes.</summary>
    private bool Watched(Session s) { lock (_lock) return Environment.TickCount64 - s.SeenAt <= Unwatched.TotalMilliseconds; }

    private async Task<Status> PairAsync(Session s, IAdb adb, CancellationToken ct)
    {
        while (true)
        {
            if (Environment.TickCount64 >= s.EndsAt || !Watched(s)) return new(Expired);
            foreach (var address in Addresses(await adb.Services(ct), s.Name, "_adb-tls-pairing._tcp"))
            {
                // adb may have taken its time
                if (Environment.TickCount64 >= s.EndsAt || !Watched(s)) return new(Expired);
                var paired = await adb.Pair(address, s.Password, ct);
                if (paired.Ok)
                {
                    s.Status = new(Connecting);
                    return await ConnectAsync(s, adb, paired.Guid, address, ct);
                }
                // a phone with an IPv4 and an IPv6 address is listed twice, and a typed request may hold adb for a moment:
                // the next address, or the next look
                if (paired.ErrorKind is not ("unreachable" or "busy")) return new(Failed, paired.ErrorKind);
            }
            await Task.Delay(Every, ct);
        }
    }

    /// <summary>
    /// The phone is paired: its Wireless debugging port appears under the name adb gave at the pairing. The list is only what
    /// devices on the network say of themselves, so the port counts only at the address where the pairing, which proved the
    /// password, was made, and the phone there must report the serial number in that name (<see cref="WifiAdb.RunAsync"/>).
    /// </summary>
    private async Task<Status> ConnectAsync(Session s, IAdb adb, string? guid, string pairedAt, CancellationToken ct)
    {
        var end = Environment.TickCount64 + (long)ConnectLimit.TotalMilliseconds;
        string? kind = null;
        while (true)
        {
            var list = await adb.Services(ct);
            // an adb that doesn't say the name (null): any port at that address
            foreach (var address in Addresses(list, guid, ConnectType).Where(a => HostOf(a) == HostOf(pairedAt)))
            {
                if (!Watched(s)) return new(Expired);
                var connected = await adb.Connect(address, s.Remember, SerialOf(guid), ct);
                if (connected.Ok) return new(Done, Remembered: connected.Remembered);
                if (connected.ErrorKind == "identityMismatch") return new(Failed, connected.ErrorKind);
                kind = connected.ErrorKind;
            }
            if (!Watched(s)) return new(Expired);
            // paired all the same: the page says that connecting is left
            if (Environment.TickCount64 >= end) return new(Failed, kind is null or "busy" ? "qrNoPort" : kind);
            await Task.Delay(Every, ct);
        }
    }

    private const string ConnectType = "_adb-tls-connect._tcp";

    /// <summary>The serial number in the name adb gives a paired phone ("adb-serial-id"); null without one.</summary>
    internal static string? SerialOf(string? guid) => guid is not null && GuidPattern().Match(guid) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex(@"^adb-(\S+)-[A-Za-z0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex GuidPattern();

    private static string HostOf(string endpoint) => endpoint[..endpoint.LastIndexOf(':')];

    /// <summary>
    /// The addresses of the services named <paramref name="name"/> (null: any) of <paramref name="type"/> in the answer of
    /// <c>adb mdns services</c>; addresses the typed fields would refuse are left out (<see cref="WifiAdb.TryEndpoint"/>).
    /// </summary>
    internal static List<string> Addresses(string output, string? name, string type)
    {
        var found = new List<string>();
        foreach (var line in output.Split('\n', StringSplitOptions.TrimEntries))
        {
            var m = ServiceLine().Match(line);
            if (!m.Success || m.Groups["type"].Value != type || (name is not null && m.Groups["name"].Value != name)) continue;
            if (WifiAdb.TryEndpoint(m.Groups["ep"].Value, out var address) && !found.Contains(address)) found.Add(address);
        }
        return found;
    }

    [GeneratedRegex(@"^(?<name>\S+)\s+(?<type>_adb-tls-(?:pairing|connect)\._tcp)\.?\s+(?<ep>\S+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ServiceLine();

    /// <summary>The real adb.</summary>
    internal sealed class Adb(ConfigStore config, ILogger log, AdbAutoConnect? auto) : IAdb
    {
        public async Task<string> Services(CancellationToken ct)
        {
            if (AdbReverse.SessionEnding || AdbReverse.FindAdb(config.Get().AdbPath) is not { } exe) throw new IOException("no adb");
            var start = new System.Diagnostics.ProcessStartInfo(exe);
            start.ArgumentList.Add("mdns");
            start.ArgumentList.Add("services");
            return (await ToolProcess.RunAsync(start, WifiAdb.Timeout, ct)).Output;
        }

        public Task<WifiAdb.Outcome> Pair(string address, string password, CancellationToken ct) =>
            WifiAdb.RunAsync(config, new(address, password), pair: true, log, ct, auto, qr: true);

        public Task<WifiAdb.Outcome> Connect(string address, bool remember, string? serial, CancellationToken ct) =>
            WifiAdb.RunAsync(config, new(address, Remember: remember), pair: false, log, ct, auto, serial: serial);
    }
}
