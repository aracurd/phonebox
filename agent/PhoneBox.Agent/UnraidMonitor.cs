using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// What a NAS widget gets for one Unraid server: its name and type (which picks the drawing), the connection's state (and
/// only the kind of an error), and what the server last said. Never the address, the key, the certificate's fingerprint or
/// a disk's serial number or device. <paramref name="Unanswered"/> names the optional parts the last round asked for and
/// did not get ("notifications", "docker"), each with why: "role" when the key's role may not read it, else "other".
/// </summary>
public sealed record UnraidServerStatus(string Name, string Type, string State, string? ErrorKind, long? Updated,
    UnraidInfo? Info, UnraidArray? Array, IReadOnlyList<UnraidPool>? Pools, IReadOnlyList<UnraidDisk>? Disks,
    UnraidNotices? Notices, IReadOnlyList<UnraidAlert>? Alerts, IReadOnlyList<UnraidContainer>? Docker,
    IReadOnlyDictionary<string, string>? Unanswered = null);

/// <summary>
/// The server: its name, its Unraid version and how long it has been up, as of <paramref name="UptimeAt"/> (unix ms, the
/// agent's clock) so the phone counts on, as for a TrueNAS server. Unraid gives its boot time; the agent makes it a duration.
/// </summary>
public sealed record UnraidInfo(string? Hostname, string? Version, double? UptimeSec, long UptimeAt);

/// <summary>
/// The array: its state (STARTED, STOPPED…), the space its data disks use of their total (bytes), how many data and parity
/// disks it has, and its parity check. An Unraid 7 server can keep all its storage in pools: its array is then started
/// with no disk, and the phone leaves it out.
/// </summary>
public sealed record UnraidArray(string? State, long? Used, long? Size, int Disks, int Parities, UnraidCheck? Check);

/// <summary>
/// The parity check under way or the last one: its status (NEVER_RUN, RUNNING, PAUSED, COMPLETED, CANCELLED, FAILED), its
/// progress while it runs or is paused, its errors when Unraid gives them, and when it started and ended (unix ms).
/// </summary>
public sealed record UnraidCheck(string Status, int? Progress, long? Errors, long? Started, long? Ended);

/// <summary>
/// One pool: the worst status of its devices, whether they are all healthy, the space its file system uses of its size
/// (bytes), how many devices it has and their errors.
/// </summary>
public sealed record UnraidPool(string Name, string? Status, bool? Healthy, long? Used, long? Size, int Disks, long? Errors);

/// <summary>
/// One parity, array or pool disk: its slot name, its role (parity, data or pool), its pool, its status and health, its
/// temperature (°C; none while it is spun down), its read errors, its size (bytes), and whether it is a spinning disk and
/// spinning now. All from Unraid's own disk state: reading it never wakes a disk.
/// </summary>
public sealed record UnraidDisk(string Name, string Role, string? Pool, string? Status, bool? Healthy, int? Temp, long? Errors,
    long? Size, bool? Spinning, bool? Rotational);

/// <summary>How many notifications are unread, by level.</summary>
public sealed record UnraidNotices(int Info, int Warning, int Alert);

/// <summary>An unread warning or alert: its level (ALERT or WARNING), its subject and description, and when it came (unix ms).</summary>
public sealed record UnraidAlert(string Level, string? Subject, string? Text, long? At);

/// <summary>
/// A Docker container: its name, its state (RUNNING, PAUSED or EXITED), its health when it has a health check (Docker
/// says it only in the status text, "Up 2 days (unhealthy)"), whether it starts on its own, and from the same text how
/// long it has been up (<paramref name="UpSec"/>), or how long ago it stopped and with which exit code. Docker rounds
/// those times to one unit ("47 hours", "2 days", "About an hour"): they are rough, in seconds. <paramref name="Icon"/>
/// is what the phone asks its picture by; the picture's address, <paramref name="IconUrl"/>, stays on the computer.
/// </summary>
public sealed record UnraidContainer(string Name, string State, bool? Healthy, bool? AutoStart, long? UpSec = null, long? StoppedSec = null, int? ExitCode = null,
    string? Icon = null, [property: JsonIgnore] string? IconUrl = null);

/// <summary>
/// Turns the Unraid API's answers into what the widget shows. Pure, so the tests feed it saved answers. Every field is
/// optional: a value of the wrong type is left out, never guessed.
/// </summary>
internal static class UnraidReport
{
    /// <summary>
    /// The two units behind the API's "KB": a disk's <c>size</c> counts 1,024 bytes (emhttp's own unit, passed on as it
    /// is), while <c>fsSize</c>, <c>fsUsed</c> and <c>fsFree</c> count 1,000 bytes (the API converts them). Both checked
    /// against the web interface's Main tab.
    /// </summary>
    internal const long SizeUnit = 1024, FsUnit = 1000;

    /// <summary>The parts a round may leave out when they fail: the widget still shows the storage without them.</summary>
    internal static readonly string[] Optional = ["notifications", "docker"];

    /// <summary>
    /// Statuses of a disk that needs a look: disabled, missing, or the wrong or an invalid disk in its slot. An empty slot
    /// (DISK_NP) is no disk at all.
    /// </summary>
    private static readonly string[] Problems = ["DISK_DSBL", "DISK_NP_DSBL", "DISK_DSBL_NEW", "DISK_NP_MISSING", "DISK_INVALID", "DISK_WRONG"];

    /// <summary>
    /// The query of one round: the server and the storage always (the overview's health and every view need them), the
    /// notifications for an overview or the alerts, the containers for an overview or a Docker view, with their pictures'
    /// addresses ("icons" in <paramref name="leaveOut"/> leaves those out: an older API does not have the field, and refuses
    /// the whole query for it). Never the root <c>disks</c>
    /// query: it lists the disks through a path that runs SMART commands, which can wake a sleeping disk.
    /// </summary>
    internal static string Query(TrueNasMonitor.Views views, IReadOnlyCollection<string>? leaveOut = null)
    {
        const string disk = "name status temp numErrors size fsSize fsUsed isSpinning rotational";
        var parts = new List<string>
        {
            "info { os { hostname uptime } versions { core { unraid } } }",
            "array { state parityCheckStatus { status progress errors date duration } parities { " + disk + " } disks { " + disk + " } caches { " + disk + " } }",
        };
        bool Wanted(string part) => leaveOut?.Contains(part) != true;
        if (views.HasFlag(TrueNasMonitor.Views.Alerts) && Wanted("notifications"))
            parts.Add("notifications { overview { unread { info warning alert } } warningsAndAlerts { subject title description importance timestamp } }");
        else if (views.HasFlag(TrueNasMonitor.Views.Overview) && Wanted("notifications"))
            parts.Add("notifications { overview { unread { info warning alert } } }");
        if (ReadsDocker(views) && Wanted("docker")) parts.Add("docker { containers { names state status autoStart" + (Wanted("icons") ? " iconUrl" : "") + " } }");
        return "{ " + string.Join(" ", parts) + " }";
    }

    /// <summary>
    /// What an answer holds: its data, or the kind of its failure. A refused key is "auth" and a part the key's role may not
    /// read "role". When only optional parts failed and took the whole answer with them (a non-null field that failed
    /// nulls its parents), <see cref="UnraidAnswer.Failed"/> names them so the round asks again without them.
    /// </summary>
    internal static UnraidAnswer Answer(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return new(null, "notUnraid", []);
        var codes = new HashSet<string>(StringComparer.Ordinal);
        // each top-level part that failed, and why: "role" when one of its errors is FORBIDDEN, else "other"
        var failed = new Dictionary<string, string>(StringComparer.Ordinal);
        var unplaced = false;
        if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array)
            foreach (var e in errors.EnumerateArray())
            {
                var code = Text(Obj(e, "extensions"), "code", 64) ?? "";
                codes.Add(code);
                if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.Array
                    && path.GetArrayLength() > 0 && path[0].ValueKind == JsonValueKind.String)
                {
                    var part = path[0].GetString()!;
                    failed[part] = code == "FORBIDDEN" || failed.GetValueOrDefault(part) == "role" ? "role" : "other";
                }
                else unplaced = true;
            }
        if (codes.Contains("UNAUTHENTICATED")) return new(null, "auth", []);
        var data = root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? d : (JsonElement?)null;
        if (data is { } ok) return new(ok, null, [.. failed.Keys], failed);
        // the query itself was refused: a field this version does not have, or not GraphQL at all
        if (codes.Count == 0 || codes.Contains("GRAPHQL_VALIDATION_FAILED") || codes.Contains("GRAPHQL_PARSE_FAILED")) return new(null, "notUnraid", [], Refused: codes.Contains("GRAPHQL_VALIDATION_FAILED"));
        if (!unplaced && failed.Count > 0 && failed.Keys.All(Optional.Contains)) return new(null, "partial", [.. failed.Keys], failed);
        return new(null, codes.Contains("FORBIDDEN") ? "role" : "other", []);
    }

    internal static UnraidInfo? Info(JsonElement info, long now)
    {
        if (info.ValueKind != JsonValueKind.Object) return null;
        var os = Obj(info, "os");
        double? up = null;
        // the boot time on the server's clock; a clock ahead of the agent's gives no uptime rather than a negative one
        if (Date(os, "uptime") is { } boot && now - boot >= 0) up = Math.Round((now - boot) / 1000.0);
        return new UnraidInfo(Text(os, "hostname", 64), Text(Obj(Obj(info, "versions"), "core"), "unraid", 32), up, now);
    }

    /// <summary>
    /// The array, the pools and every disk from <c>array</c>. The pools come from <c>caches</c>, one entry per device: a
    /// pool's first device has the pool's name and the next ones the name and a number ("cache", "cache2"), so a device is
    /// counted in the pool its name starts with. A pool's space is its file system's, which its first device reports.
    /// </summary>
    internal static (UnraidArray? Array, List<UnraidPool> Pools, List<UnraidDisk> Disks) Storage(JsonElement array)
    {
        if (array.ValueKind != JsonValueKind.Object) return (null, [], []);
        var disks = new List<UnraidDisk>();
        var parities = Devices(array, "parities").Select(d => Disk(d, "parity", null)).OfType<UnraidDisk>().ToList();
        var data = Devices(array, "disks").Select(d => (Json: d, Disk: Disk(d, "data", null))).Where(x => x.Disk is not null).ToList();
        disks.AddRange(parities);
        disks.AddRange(data.Select(x => x.Disk!));

        long? used = null, size = null;
        foreach (var (json, _) in data)
            if (Fs(json, "fsSize") is { } s && Fs(json, "fsUsed") is { } u) { size = (size ?? 0) + s; used = (used ?? 0) + u; }

        var caches = Devices(array, "caches").Where(d => Text(d, "name", 40) is not null).ToList();
        var names = caches.Select(d => Text(d, "name", 40)!).ToHashSet(StringComparer.Ordinal);
        var pools = new List<(string Name, List<(JsonElement Json, UnraidDisk Disk)> Devices)>();
        foreach (var d in caches)
        {
            var pool = PoolOf(Text(d, "name", 40)!, names);
            if (Disk(d, "pool", pool) is not { } disk) continue;
            var group = pools.FirstOrDefault(p => p.Name == pool);
            if (group.Devices is null) pools.Add(group = (pool, []));
            group.Devices.Add((d, disk));
            disks.Add(disk);
        }
        var poolList = pools.Select(p =>
        {
            // the first device that reports the file system: the one with the pool's name, else the next
            var fs = p.Devices.OrderBy(x => x.Disk.Name != p.Name).Select(x => x.Json).FirstOrDefault(j => Fs(j, "fsSize") is not null);
            var list = p.Devices.Select(x => x.Disk).ToList();
            var healthy = list.Any(x => x.Healthy == false) ? false : list.All(x => x.Healthy == true) ? true : (bool?)null;
            long? errors = list.Any(x => x.Errors is not null) ? list.Sum(x => x.Errors ?? 0) : null;
            return new UnraidPool(p.Name, Worst(list), healthy, fs.ValueKind == JsonValueKind.Object ? Fs(fs, "fsUsed") : null,
                fs.ValueKind == JsonValueKind.Object ? Fs(fs, "fsSize") : null, list.Count, errors);
        }).Take(16).ToList();

        var state = new UnraidArray(Text(array, "state", 32), used, size, data.Count, parities.Count, Check(Obj(array, "parityCheckStatus")));
        return (state, poolList, disks.Take(40).ToList());
    }

    /// <summary>The pool a device belongs to: the pool's name, with a number after it ("cache2" is in "cache").</summary>
    internal static string PoolOf(string name, IReadOnlySet<string> names)
    {
        var m = Regex.Match(name, @"^(.*\D)\d+$");
        return m.Success && names.Contains(m.Groups[1].Value) ? m.Groups[1].Value : name;
    }

    private static UnraidDisk? Disk(JsonElement d, string role, string? pool)
    {
        if (Text(d, "name", 40) is not { } name) return null;
        var status = Text(d, "status", 24);
        if (status == "DISK_NP") return null; // an empty slot
        var errors = Long(d, "numErrors");
        // errors make a disk unhealthy even without a status; without a status and errors, its health is unknown
        bool? healthy = errors > 0 || status is not null && Problems.Contains(status) ? false : status is null ? null : true;
        var temp = Long(d, "temp") is { } t && t is > 0 and < 150 ? (int?)t : null;
        var size = Long(d, "size") is { } s && s > 0 && s < long.MaxValue / SizeUnit ? s * SizeUnit : (long?)null;
        return new UnraidDisk(name, role, pool, status, healthy, temp, errors, size, Bool(d, "isSpinning"), Bool(d, "rotational"));
    }

    /// <summary>The worst of the devices' statuses: a problem first, then an unknown one, else DISK_OK.</summary>
    private static string? Worst(List<UnraidDisk> list) =>
        list.FirstOrDefault(x => x.Healthy == false && x.Status != "DISK_OK")?.Status ?? list.FirstOrDefault(x => x.Status != "DISK_OK")?.Status ?? list.FirstOrDefault()?.Status;

    /// <summary>The parity check from <c>parityCheckStatus</c>: <c>date</c> is when the last one started, <c>duration</c> how long it ran.</summary>
    internal static UnraidCheck? Check(JsonElement c)
    {
        if (Text(c, "status", 16) is not { } status) return null;
        var started = Date(c, "date");
        var running = status is "RUNNING" or "PAUSED";
        var done = status is "COMPLETED" or "CANCELLED" or "FAILED";
        int? progress = running && Long(c, "progress") is { } p ? (int)Math.Min(100, p) : null;
        long? ended = done && started is { } s && Long(c, "duration") is { } d
            && d <= (long.MaxValue - Math.Max(0L, s)) / 1000 ? s + d * 1000 : null;
        return new UnraidCheck(status, progress, Long(c, "errors"), status == "NEVER_RUN" ? null : started, ended);
    }

    internal static UnraidNotices? Notices(JsonElement notifications)
    {
        var u = Obj(Obj(notifications, "overview"), "unread");
        if (u.ValueKind != JsonValueKind.Object) return null;
        static int N(JsonElement o, string k) => Long(o, k) is { } n ? (int)Math.Min(n, 99_999) : 0;
        return new UnraidNotices(N(u, "info"), N(u, "warning"), N(u, "alert"));
    }

    /// <summary>The unread warnings and alerts (<c>warningsAndAlerts</c>), the alerts first, then the newest; at most 20.</summary>
    internal static List<UnraidAlert>? Alerts(JsonElement notifications)
    {
        if (notifications.ValueKind != JsonValueKind.Object || !notifications.TryGetProperty("warningsAndAlerts", out var list)
            || list.ValueKind != JsonValueKind.Array) return null;
        var alerts = new List<UnraidAlert>();
        foreach (var a in list.EnumerateArray())
        {
            var level = Text(a, "importance", 16);
            if (level is not ("ALERT" or "WARNING")) continue;
            alerts.Add(new UnraidAlert(level, Text(a, "subject", 200) ?? Text(a, "title", 200), Text(a, "description", 400), Date(a, "timestamp")));
        }
        return alerts.OrderBy(a => a.Level == "ALERT" ? 0 : 1).ThenByDescending(a => a.At ?? 0).Take(20).ToList();
    }

    /// <summary>The containers are read for the Docker view, and for the overview, which counts them.</summary>
    internal static bool ReadsDocker(TrueNasMonitor.Views views) => (views & (TrueNasMonitor.Views.Docker | TrueNasMonitor.Views.Overview)) != 0;

    /// <summary>The containers, by name (without Docker's leading '/'); at most 64.</summary>
    internal static List<UnraidContainer>? Containers(JsonElement docker)
    {
        if (docker.ValueKind != JsonValueKind.Object || !docker.TryGetProperty("containers", out var list) || list.ValueKind != JsonValueKind.Array) return null;
        var containers = new List<UnraidContainer>();
        foreach (var c in list.EnumerateArray())
        {
            var name = c.ValueKind == JsonValueKind.Object && c.TryGetProperty("names", out var n) && n.ValueKind == JsonValueKind.Array
                ? n.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => Clean(x.GetString()!.TrimStart('/'), 64)).FirstOrDefault(x => x is not null)
                : null;
            if (name is null) continue;
            var status = Text(c, "status", 160) ?? "";
            bool? healthy = status.Contains("(unhealthy)", StringComparison.Ordinal) ? false : status.Contains("(healthy)", StringComparison.Ordinal) ? true : null;
            var (up, stopped, code) = Since(status);
            // asked with one more character than is kept: an address cut short would be another one
            var icon = Text(c, "iconUrl", 2049) is { Length: <= 2048 } url ? UnraidIcons.Usable(url) : null;
            containers.Add(new UnraidContainer(name, Text(c, "state", 16) ?? "UNKNOWN", healthy, Bool(c, "autoStart"), up, stopped, code,
                icon is null ? null : UnraidIcons.Id(icon), icon));
        }
        return containers.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Take(64).ToList();
    }

    /// <summary>
    /// How long a container has been up, or how long ago it stopped and with which exit code, from Docker's status text:
    /// "Up 2 days (healthy)", "Up About an hour", "Exited (137) 9 days ago". Any other text (Created, Restarting, Dead)
    /// gives nothing.
    /// </summary>
    internal static (long? Up, long? Stopped, int? Code) Since(string status)
    {
        var up = Regex.Match(status, @"^Up (.+?)(?: \(.*\))?$");
        if (up.Success) return (Seconds(up.Groups[1].Value), null, null);
        var exited = Regex.Match(status, @"^Exited \((-?\d{1,4})\) (.+) ago$");
        return exited.Success ? (null, Seconds(exited.Groups[2].Value), int.Parse(exited.Groups[1].Value, CultureInfo.InvariantCulture)) : (null, null, null);
    }

    /// <summary>A time as Docker writes it, rounded to one unit ("47 hours", "About a minute"), in seconds; null for anything else.</summary>
    private static long? Seconds(string text)
    {
        switch (text)
        {
            case "Less than a second": return 0;
            case "About a minute": return 60;
            case "About an hour": return 3600;
        }
        var m = Regex.Match(text, @"^(\d{1,6}) (second|minute|hour|day|week|month|year)s?$");
        if (!m.Success) return null;
        long unit = m.Groups[2].Value switch { "second" => 1, "minute" => 60, "hour" => 3600, "day" => 86_400, "week" => 604_800, "month" => 2_592_000, _ => 31_536_000 };
        return long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * unit;
    }

    private static IEnumerable<JsonElement> Devices(JsonElement array, string name) =>
        array.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).Take(40)
            : [];

    /// <summary>A file system figure in bytes: the API gives it in units of 1,000 bytes.</summary>
    private static long? Fs(JsonElement d, string name) => Long(d, name) is { } v && v < long.MaxValue / FsUnit ? v * FsUnit : null;

    internal static JsonElement Obj(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : default;

    /// <summary>An ISO date, as the API sends <c>DateTime</c> values, in unix ms.</summary>
    private static long? Date(JsonElement o, string name) =>
        Text(o, name, 40) is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
            ? at.ToUnixTimeMilliseconds() : null;

    internal static string? Text(JsonElement o, string name, int max) => TrueNasReport.Text(o, name, max);

    private static string? Clean(string text, int max)
    {
        var s = new string(text.Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        return s.Length == 0 ? null : s.Length > max ? s[..max] : s;
    }

    private static bool? Bool(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) ? v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null } : null;

    /// <summary>A whole number, sent as a number or (a BigInt) as a string of digits.</summary>
    private static long? Long(JsonElement o, string name)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d) && d >= 0 && d < 1e18) return (long)d;
        if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return n;
        return null;
    }
}

/// <summary>
/// An answer's data, or the kind of its failure; <paramref name="Failed"/> the top-level parts that failed, and
/// <paramref name="Why"/> for each of them "role" (the key's role may not read it) or "other".
/// <paramref name="Refused"/>: the server did not run the query, as it asks for a field its version does not have.
/// </summary>
internal sealed record UnraidAnswer(JsonElement? Data, string? Kind, string[] Failed, IReadOnlyDictionary<string, string>? Why = null,
    bool Refused = false);

/// <summary>
/// The Unraid API of one server: <c>POST https://host:port/graphql</c> with the key in the <c>x-api-key</c> header. The
/// connection goes only to a local address and only to the pinned certificate (<see cref="TrueNasRpc.PinnedHandler"/>), so
/// the key never leaves for anywhere else. It sends queries only, never a mutation.
/// </summary>
internal sealed class UnraidApi : IDisposable
{
    /// <summary>The largest answer read: 64 containers and 20 alerts stay far below it.</summary>
    internal const int MaxAnswerBytes = 4 * 1024 * 1024;
    private readonly HttpClient _http;
    private readonly Uri _url;
    private readonly string _key;
    private readonly TrueNasRpc.Trust _trust;
    private readonly string _pin;
    private readonly TimeSpan _deadline;

    internal UnraidApi(TrueNasServer s, Func<string, CancellationToken, Task<IPAddress[]>> resolve, TrueNasRpc.Trust trust, TimeSpan? deadline = null)
    {
        _pin = s.Fingerprint ?? throw new TrueNasFailure("config");
        _key = s.ApiKey ?? throw new TrueNasFailure("config");
        _trust = trust;
        _deadline = deadline ?? TimeSpan.FromSeconds(15);
        // the deadline is per query, in QueryAsync: HttpClient.Timeout would stop at the headers, the body being a stream
        _http = new HttpClient(TrueNasRpc.PinnedHandler(_pin, resolve, trust)) { Timeout = Timeout.InfiniteTimeSpan };
        var host = s.Host!.Contains(':') ? $"[{s.Host}]" : s.Host;
        _url = new Uri($"https://{host}:{s.Port}/graphql");
    }

    /// <summary>
    /// Sends one query and answers the parsed reply. An HTTP failure becomes a <see cref="TrueNasFailure"/> with a kind; the
    /// whole query, the answer's body included, has one deadline, and passing it is a timeout, while the caller's own cancel
    /// stays a cancel.
    /// </summary>
    internal async Task<JsonElement> QueryAsync(string query, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(_deadline);
        using var req = new HttpRequestMessage(HttpMethod.Post, _url)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { query }), Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("x-api-key", _key);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.UserAgent.ParseAdd("PhoneBox/" + AppPaths.Version);
        HttpResponseMessage res;
        try { res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, deadline.Token); }
        catch (Exception e) when (!ct.IsCancellationRequested) { throw Failure(e, deadline); }
        using (res)
        {
            var code = (int)res.StatusCode;
            // Strict mode sends every request to the server's myunraid.net name
            if (code is >= 300 and < 400) throw new TrueNasFailure(TrueNasConfig.IsMyUnraid(res.Headers.Location?.IsAbsoluteUri == true ? res.Headers.Location.Host : null) ? "strict" : "notUnraid");
            if (code == 401) throw new TrueNasFailure("auth");
            if (code == 403) throw new TrueNasFailure("role");
            if (code >= 500) throw new TrueNasFailure("other");
            // GraphQL answers its errors with 200, a query it cannot run with 400: anything else is not this API
            if (code is not (200 or 400)) throw new TrueNasFailure("notUnraid");
            try
            {
                await using var body = await res.Content.ReadAsStreamAsync(deadline.Token);
                using var buffer = new MemoryStream();
                var chunk = new byte[64 * 1024];
                for (int n; (n = await body.ReadAsync(chunk, deadline.Token)) > 0;)
                {
                    if (buffer.Length + n > MaxAnswerBytes) throw new TrueNasFailure("other");
                    buffer.Write(chunk, 0, n);
                }
                using var doc = JsonDocument.Parse(buffer.ToArray());
                return doc.RootElement.Clone();
            }
            catch (JsonException) { throw new TrueNasFailure("notUnraid"); }
            catch (Exception e) when (e is not TrueNasFailure && !ct.IsCancellationRequested) { throw Failure(e, deadline); }
        }
    }

    /// <summary>
    /// The kind of a failed query: past the deadline it is a timeout, whatever the exception (a read stopped by it can come
    /// as an aborted socket); else what the exception says.
    /// </summary>
    private TrueNasFailure Failure(Exception e, CancellationTokenSource deadline) =>
        new(deadline.IsCancellationRequested ? "timeout" : KindOf(e, _trust, _pin));

    /// <summary>The kind of a failed request, as for a TrueNAS connection; never its text, which names the address.</summary>
    internal static string KindOf(Exception e, TrueNasRpc.Trust trust, string? pin) => TrueNasRpc.KindOf(e, trust, pin) switch
    {
        "notTrueNas" => "notUnraid",
        var kind => kind,
    };

    public void Dispose() => _http.Dispose();
}

/// <summary>
/// The connections to the Unraid servers in the settings, each one only while a NAS widget on an enabled page shows it.
/// Every minute it sends one GraphQL query holding only what the shown views need: the server and the storage always, the
/// notifications for an overview or the alerts, the containers for a Docker view. Queries only, never a mutation, and
/// never the root <c>disks</c> query, which can wake a sleeping disk. A failure is retried with a longer wait each time,
/// as for TrueNAS, and only the kind of an error is kept.
/// </summary>
public sealed class UnraidMonitor(ConfigStore config, ILogger<UnraidMonitor> log) : BackgroundService
{
    private sealed class Link
    {
        /// <summary>The server's address, port, key and pin this link uses; <see cref="Shows"/> the views it reads for.</summary>
        public required string Signature;
        public required TrueNasMonitor.Views Shows;
        public required CancellationTokenSource Stop;
        /// <summary><see cref="Stop"/>'s token, still readable once the link has ended.</summary>
        public required CancellationToken Life;
        private readonly object _gate = new();
        private bool _ended;
        public void Cancel() { lock (_gate) if (!_ended) Stop.Cancel(); }
        public void End() { lock (_gate) { _ended = true; Stop.Dispose(); } }
        public volatile string State = TrueNasMonitor.Connecting;
        public volatile string? ErrorKind;
        public long Updated;
        public volatile UnraidInfo? Info;
        public volatile UnraidArray? Array;
        public volatile IReadOnlyList<UnraidPool>? Pools;
        public volatile IReadOnlyList<UnraidDisk>? Disks;
        public volatile UnraidNotices? Notices;
        public volatile IReadOnlyList<UnraidAlert>? Alerts;
        public volatile IReadOnlyList<UnraidContainer>? Docker;
        public volatile IReadOnlyDictionary<string, string>? Unanswered;
        /// <summary>This server's API has no container pictures: not asked again until the next connection.</summary>
        public volatile bool NoIcons;
    }

    private readonly ConcurrentDictionary<string, Link> _links = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>For tests: how often a shown server is read, the first wait after a failure, and how names resolve.</summary>
    internal TimeSpan PollEvery { get; init; } = TimeSpan.FromSeconds(60);
    internal TimeSpan FirstRetry { get; init; } = TimeSpan.FromSeconds(10);
    internal TimeSpan MaxRetry { get; init; } = TimeSpan.FromMinutes(5);
    internal TimeSpan ConfigCheck { get; init; } = TimeSpan.FromSeconds(1);
    internal Func<string, CancellationToken, Task<IPAddress[]>> Resolve { get; init; } = Dns.GetHostAddressesAsync;

    internal UnraidIcons Icons { get; init; } = new();

    /// <summary>The picture of a container the last read gave out, by its id; null for any other id.</summary>
    public async Task<(byte[] Data, string Type)?> Icon(string? id, CancellationToken ct)
    {
        // as in Status: only the servers in the settings now, and not what a link read before its server's address or key changed
        (string Url, CancellationToken Life)? Find()
        {
            var cfg = config.Get().TrueNas;
            if (id is null || !cfg.Enabled) return null;
            foreach (var s in cfg.Servers)
                if (_links.GetValueOrDefault(s.Name!) is { } link && link.Signature == TrueNasMonitor.Signature(s)
                    && link.Docker?.FirstOrDefault(c => c.Icon == id)?.IconUrl is { } url) return (url, link.Life);
            return null;
        }
        return Find() is { } icon ? await Icons.GetAsync(icon.Url, () => Find()?.Url == icon.Url, icon.Life, ct) : null;
    }

    /// <summary>One server's status, as this reader knows it.</summary>
    internal UnraidServerStatus Status(TrueNasConfig cfg, TrueNasServer s)
    {
        var type = TrueNasConfig.CleanType(s.Type);
        var link = cfg.Enabled ? _links.GetValueOrDefault(s.Name!) : null;
        if (link is null) return new UnraidServerStatus(s.Name!, type, TrueNasMonitor.Off, null, null, null, null, null, null, null, null, null);
        // the server's address or key changed and the old link isn't replaced yet: what it read is another server's
        if (link.Signature != TrueNasMonitor.Signature(s))
            return new UnraidServerStatus(s.Name!, type, TrueNasMonitor.Connecting, null, null, null, null, null, null, null, null, null);
        var at = Interlocked.Read(ref link.Updated);
        return new UnraidServerStatus(s.Name!, type, link.State, link.ErrorKind, at > 0 ? at : null, link.Info, link.Array, link.Pools,
            link.Disks, link.Notices, link.Alerts, link.Docker, link.Unanswered);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var all = config.Get();
                var wanted = all.TrueNas.Enabled ? TrueNasMonitor.Shown(all, TrueNasConfig.UnraidType) : [];
                foreach (var (key, link) in _links)
                    // a changed server, or a view added or taken away (each view adds its own part of the query)
                    if (!wanted.TryGetValue(key, out var w) || TrueNasMonitor.Signature(w.Server) != link.Signature || w.Views != link.Shows)
                    {
                        link.Cancel();
                        _links.TryRemove(key, out _);
                    }
                if (!wanted.Values.Any(w => UnraidReport.ReadsDocker(w.Views))) Icons.Clear();
                foreach (var (key, (server, views)) in wanted)
                {
                    if (_links.ContainsKey(key)) continue;
                    var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var token = stop.Token;
                    var link = new Link { Signature = TrueNasMonitor.Signature(server), Shows = views, Stop = stop, Life = token };
                    _links[key] = link;
                    _ = Task.Run(async () =>
                    {
                        try { await RunAsync(server, link, token); }
                        finally { link.End(); }
                    }, CancellationToken.None);
                }
                await Task.Delay(ConfigCheck, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            foreach (var link in _links.Values) link.Cancel();
            _links.Clear();
            Icons.Clear();
        }
    }

    /// <summary>One server: read every minute until it fails; wait longer each time it fails.</summary>
    private async Task RunAsync(TrueNasServer s, Link link, CancellationToken ct)
    {
        var wait = FirstRetry;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // Strict mode is not supported yet; and never without a pin and a key: the key goes only to the pinned certificate
                if (TrueNasConfig.IsMyUnraid(s.Host)) throw new TrueNasFailure("strict");
                if (s.Fingerprint is null || s.ApiKey is null) throw new TrueNasFailure("config");
                link.State = TrueNasMonitor.Connecting;
                using var api = new UnraidApi(s, Resolve, new TrueNasRpc.Trust());
                link.NoIcons = false; // the server may have been updated since
                var reported = link.ErrorKind is not null;
                while (!ct.IsCancellationRequested)
                {
                    await ReadAsync(api, link, ct);
                    if (reported) { log.LogInformation("Unraid server {Name}: connected", s.Name); reported = false; }
                    link.ErrorKind = null;
                    link.State = TrueNasMonitor.Connected;
                    wait = FirstRetry;
                    await Task.Delay(PollEvery, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                var kind = e is TrueNasFailure f ? f.Kind : "other";
                if (link.ErrorKind != kind) log.LogInformation("Unraid server {Name}: {Kind}", s.Name, kind); // never the address
                link.ErrorKind = kind;
                link.State = TrueNasMonitor.Error;
                // a refused key, a missing role, a changed certificate or an unsupported mode will not fix itself soon: wait
                // long, from the first failure on; anything else waits longer each time
                var lasting = kind is "auth" or "role" or "pinChanged" or "config" or "strict";
                try { await Task.Delay(lasting ? MaxRetry : wait, ct); } catch (OperationCanceledException) { return; }
                if (!lasting) wait = TimeSpan.FromMilliseconds(Math.Min(MaxRetry.TotalMilliseconds, wait.TotalMilliseconds * 2));
            }
        }
    }

    /// <summary>
    /// One round: one query for the shown views. When only optional parts failed (the notifications, the containers) and
    /// took the whole answer with them, it asks once more without them, and their views say so; the storage still shows.
    /// An API too old to know the containers' pictures refuses the query: it is asked again without them.
    /// </summary>
    private static async Task ReadAsync(UnraidApi api, Link link, CancellationToken ct)
    {
        var views = link.Shows;
        // for an overview too, which draws none: the settings' live preview can show the Docker view before it is saved. Only
        // the addresses are read here; a picture is downloaded when a widget asks for it
        var icons = UnraidReport.ReadsDocker(views) && !link.NoIcons;
        async Task<UnraidAnswer> Ask(params string[] leaveOut) =>
            UnraidReport.Answer(await api.QueryAsync(UnraidReport.Query(views, icons ? leaveOut : [.. leaveOut, "icons"]), ct));
        var answer = await Ask();
        if (icons && answer.Refused) // only then: one odd answer must not take the pictures away until the next connection
        {
            icons = false;
            answer = await Ask();
            link.NoIcons = !answer.Refused;
        }
        // the optional parts that did not answer, and why: those the first answer lost, then those the second one did
        var unanswered = new Dictionary<string, string>(StringComparer.Ordinal);
        void Note(UnraidAnswer a) { foreach (var (part, why) in a.Why ?? new Dictionary<string, string>()) if (UnraidReport.Optional.Contains(part)) unanswered[part] = why; }
        Note(answer);
        if (answer is { Data: null, Kind: "partial" })
        {
            answer = await Ask(answer.Failed);
            Note(answer);
        }
        if (answer.Data is not { } data) throw new TrueNasFailure(answer.Kind is null or "partial" ? "other" : answer.Kind);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var (array, pools, disks) = UnraidReport.Storage(UnraidReport.Obj(data, "array"));
        if (array is null) throw new TrueNasFailure("notUnraid");
        var notifications = UnraidReport.Obj(data, "notifications");
        link.Info = UnraidReport.Info(UnraidReport.Obj(data, "info"), now);
        link.Array = array;
        link.Pools = pools;
        link.Disks = disks;
        link.Notices = UnraidReport.Notices(notifications);
        link.Alerts = views.HasFlag(TrueNasMonitor.Views.Alerts) ? UnraidReport.Alerts(notifications) : null;
        link.Docker = UnraidReport.ReadsDocker(views) ? UnraidReport.Containers(UnraidReport.Obj(data, "docker")) : null;
        link.Unanswered = unanswered.Count > 0 ? unanswered : null;
        Interlocked.Exchange(ref link.Updated, now);
    }

    /// <summary>
    /// Settings › Test for an Unraid server. A myunraid.net address (Strict mode) is not supported yet: answered before any
    /// connection. With no pin yet: only the TLS handshake, to read the certificate for the page to show and pin; the key
    /// goes on the next Test, to that certificate only. With a pin: another certificate is refused before anything is sent
    /// ("pinChanged", with its fingerprint); else the key reads the server's name and version and the array's state, which
    /// the widget needs.
    /// </summary>
    internal static async Task<TrueNasTestResult> TestAsync(TrueNasServer s, CancellationToken ct, Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null)
    {
        if (TrueNasConfig.IsMyUnraid(s.Host)) return new(false, "strict", null, null, null);
        resolve ??= Dns.GetHostAddressesAsync;
        await TrueNasMonitor.TestGate.WaitAsync(ct);
        try
        {
            if (s.Fingerprint is null) return await TrueNasMonitor.ReadPinAsync(s, resolve, ct);
            if (s.ApiKey is null) return new(false, "config", null, null, null);
            var trust = new TrueNasRpc.Trust();
            try
            {
                using var api = new UnraidApi(s, resolve, trust);
                var answer = UnraidReport.Answer(await api.QueryAsync("{ info { os { hostname } versions { core { unraid } } } array { state } }", ct));
                if (answer.Data is not { } data) return new(false, answer.Kind is null or "partial" ? "other" : answer.Kind, null, null, null);
                // answered, but without the server's version: not the API this widget reads
                if (UnraidReport.Info(UnraidReport.Obj(data, "info"), 0) is not { Version: not null } info) return new(false, "notUnraid", null, null, null);
                // the array part failed while the rest answered: the widget cannot read this server (it says notUnraid), so
                // neither may the Test say it works
                if (UnraidReport.Storage(UnraidReport.Obj(data, "array")).Array is null) return new(false, "notUnraid", null, null, null);
                return new(true, null, trust.Seen, info.Hostname, info.Version);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (TrueNasFailure f) { return new(false, f.Kind, f.Kind == "pinChanged" ? trust.Seen : null, null, null); }
            catch (Exception e) { return new(false, UnraidApi.KindOf(e, trust, s.Fingerprint), null, null, null); }
        }
        finally { TrueNasMonitor.TestGate.Release(); }
    }
}
