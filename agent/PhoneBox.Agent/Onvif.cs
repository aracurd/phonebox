using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace PhoneBox.Agent;

/// <summary>What a camera's row in Settings sends to ask for its streams. Used for that one request and never saved.</summary>
public sealed class OnvifRequest
{
    public string? Address { get; set; }
    public string? User { get; set; }
    public string? Password { get; set; }
}

/// <summary>A stream the camera offers. <see cref="Url"/> is an RTSP address with the login in it, as one typed into the
/// camera's address field; it goes only to the settings page that asked.</summary>
public sealed record OnvifProfile(string Name, string Url);

/// <summary>A camera that answered the search: <see cref="Address"/> is what its row's address field takes to ask it.</summary>
public sealed record OnvifFound(string Address, string Name);

/// <summary>
/// ONVIF for Settings › General › Cameras: finds cameras on the local network (WS-Discovery) and asks one for the RTSP
/// addresses of its streams. It runs only when a button there is pressed, and keeps nothing. What comes from the network is
/// untrusted: XML with a DTD is refused, answers are size-capped, redirects are not followed, a camera is asked only at the
/// host that was chosen and only on the local network, and a stream address counts only if it is RTSP on that host.
/// The password is only ever sent as a digest (WS-UsernameToken or HTTP digest). Nothing here logs.
/// Errors are short codes; the settings page has their words.
/// </summary>
public static partial class Onvif
{
    internal const int MaxBytes = 1 << 20;
    internal const int MaxProfiles = 8;
    internal const int MaxFound = 32;
    private const int MaxAdapters = 16;
    private const int SearchMs = 3000;
    private const int MaxAddress = 2048;
    private const string DevicePath = "/onvif/device_service";
    private static readonly TimeSpan AskLimit = TimeSpan.FromSeconds(20);

    private static readonly XNamespace S = "http://www.w3.org/2003/05/soap-envelope";
    private static readonly XNamespace Tds = "http://www.onvif.org/ver10/device/wsdl";
    private static readonly XNamespace Trt = "http://www.onvif.org/ver10/media/wsdl";
    private static readonly XNamespace Tt = "http://www.onvif.org/ver10/schema";
    private static readonly XNamespace Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    private static readonly XNamespace Wsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";

    private static readonly HttpClient Http = NewClient(Dns.GetHostAddressesAsync);

    /// <summary>No redirects, cookies, proxy or <c>Credentials</c>: with none set, .NET can never answer a Basic challenge.</summary>
    internal static HttpClient NewClient(Func<string, CancellationToken, Task<IPAddress[]>> resolve) => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectTimeout = TimeSpan.FromSeconds(4),
        // cameras are on the local network: a name is resolved once and the connection goes to an address that passed
        ConnectCallback = async (ctx, ct) =>
        {
            var local = await KlipperMonitor.LocalAddressesAsync(ctx.DnsEndPoint.Host, resolve, ct);
            for (var i = 0; ; i++)
            {
                var socket = new Socket(local[i].AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(local[i], ctx.DnsEndPoint.Port), ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch (SocketException) when (i < local.Count - 1) { socket.Dispose(); }
                catch { socket.Dispose(); throw; }
            }
        },
        // A camera makes its own certificate, which names no address a system could check, and there is no saved setting to
        // pin it in. So it is accepted, as BambuCamera does for a printer's: the connection never leaves the local network
        // (above) and carries a digest, not the password.
        SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = (_, _, _, _) => true },
    })
    { Timeout = TimeSpan.FromSeconds(8) };

    // ---------------------------------------------------------------- asking one camera

    /// <summary>The device service for what is in the address field: "host[:port]", an http(s) address, or a stream address
    /// (its host only: port and path there are RTSP's). Null when it is none of these.</summary>
    internal static Uri? ServiceUrl(string? address)
    {
        var a = (address ?? "").Trim();
        if (a.Length is 0 or > MaxAddress) return null;
        if (!a.Contains("://", StringComparison.Ordinal)) a = "http://" + a;
        if (!Uri.TryCreate(a, UriKind.Absolute, out var u) || u.Host.Length == 0) return null;
        if (u.Scheme is "rtsp" or "rtsps") return new UriBuilder(u.Scheme == "rtsps" ? "https" : "http", u.Host) { Path = DevicePath }.Uri;
        if (u.Scheme is not ("http" or "https") || u.UserInfo.Length > 0) return null;
        return new UriBuilder(u.Scheme, u.Host, u.Port, u.AbsolutePath == "/" ? DevicePath : u.AbsolutePath).Uri;
    }

    /// <summary>
    /// Where to send a request the camera announced a service address for. The host is always the chosen one: a camera may
    /// name itself by an address that is valid only inside it, or name another machine. The announced port goes with that
    /// host or with another scheme; HTTPS is never turned into HTTP, whichever side said HTTPS.
    /// </summary>
    internal static Uri? Announced(Uri chosen, string? announced)
    {
        if (!Uri.TryCreate(announced?.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return null;
        var scheme = chosen.Scheme == "https" ? "https" : u.Scheme;
        var sameHost = string.Equals(u.Host, chosen.Host, StringComparison.OrdinalIgnoreCase);
        var port = sameHost && u.Scheme == scheme ? u.Port : scheme == chosen.Scheme ? chosen.Port : u.Port;
        return new UriBuilder(scheme, chosen.Host, port, u.AbsolutePath).Uri;
    }

    /// <summary>The streams the camera offers, each as an RTSP address; or an error code.</summary>
    public static Task<(List<OnvifProfile>? Streams, string? Error)> StreamsAsync(OnvifRequest request, CancellationToken ct) =>
        StreamsAsync(request.Address, request.User, request.Password, Http, Dns.GetHostAddressesAsync, ct);

    internal static async Task<(List<OnvifProfile>? Streams, string? Error)> StreamsAsync(string? address, string? user, string? password,
        HttpClient http, Func<string, CancellationToken, Task<IPAddress[]>> resolve, CancellationToken ct)
    {
        if (ServiceUrl(address) is not { } device) return (null, "address");
        if (IPAddress.TryParse(device.DnsSafeHost, out var typed) && !KlipperConfig.IsLocal(typed)) return (null, "notLocal");
        var login = new Login((user ?? "").Trim(), password ?? "");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(AskLimit);
        try
        {
            var offset = await ClockOffsetAsync(http, device, limit.Token);
            var caps = await CallAsync(http, device, Tds, "GetCapabilities", [new XElement(Tds + "Category", "Media")], login, offset, limit.Token);
            if (caps.Error is not null) return (null, caps.Error);
            var announced = Child(caps.Doc!.Descendants().FirstOrDefault(e => e.Name.LocalName == "Media"), "XAddr")?.Value;
            if (Announced(device, announced) is not { } media) return (null, "badAnswer");

            var list = await CallAsync(http, media, Trt, "GetProfiles", [], login, offset, limit.Token);
            if (list.Error is not null) return (null, list.Error);
            // a camera chosen by name may answer with its address: the addresses of that name are the same host
            var same = IPAddress.TryParse(device.DnsSafeHost, out var ip) ? [ip] : await resolve(device.DnsSafeHost, limit.Token);
            var found = new List<OnvifProfile>();
            foreach (var profile in list.Doc!.Descendants().Where(e => e.Name.LocalName == "Profiles").Take(MaxProfiles))
            {
                var token = (string?)profile.Attribute("token");
                if (string.IsNullOrEmpty(token)) continue;
                var setup = new XElement(Trt + "StreamSetup",
                    new XElement(Tt + "Stream", "RTP-Unicast"),
                    new XElement(Tt + "Transport", new XElement(Tt + "Protocol", "RTSP")));
                var reply = await CallAsync(http, media, Trt, "GetStreamUri", [setup, new XElement(Trt + "ProfileToken", token)], login, offset, limit.Token);
                if (reply.Error == "login") return (null, reply.Error); // don't try a refused password again for every profile
                var uri = reply.Doc?.Descendants().FirstOrDefault(e => e.Name.LocalName == "Uri")?.Value;
                if (StreamUrl(uri, device, same, login.User, login.Password) is { } url) found.Add(new(Label(profile, token), url));
            }
            return found.Count > 0 ? (found, null) : (null, "noStream");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (null, "noAnswer"); }
        catch (HttpRequestException ex) { return (null, ex.InnerException is KlipperMonitor.NotLocalException ? "notLocal" : "noAnswer"); }
        catch (Exception ex) when (ex is IOException or SocketException) { return (null, "noAnswer"); }
    }

    /// <summary>The stream address the camera gave, on the chosen host and with the login; null when it is not RTSP or names
    /// another host. Any login the camera wrote into it is dropped.</summary>
    internal static string? StreamUrl(string? uri, Uri device, IPAddress[] addresses, string user, string password)
    {
        if (!Uri.TryCreate(uri?.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("rtsp" or "rtsps")) return null;
        if (!string.Equals(u.Host, device.Host, StringComparison.OrdinalIgnoreCase)
            && !(IPAddress.TryParse(u.DnsSafeHost, out var ip) && addresses.Contains(ip))) return null;
        var login = user.Length > 0 ? Uri.EscapeDataString(user) + ":" + Uri.EscapeDataString(password) + "@" : "";
        var url = $"{u.Scheme}://{login}{device.Host}{(u.Port < 0 ? "" : ":" + u.Port)}{u.PathAndQuery}";
        return url.Length <= MaxAddress && CameraFeeds.ValidUrl(url) ? url : null;
    }

    private static XElement? Child(XElement? parent, string name) => parent?.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    /// <summary>A name that tells the main stream from the lighter one: "Name (H264 1920x1080)".</summary>
    private static string Label(XElement profile, string token)
    {
        var video = Child(profile, "VideoEncoderConfiguration");
        var size = Child(video, "Resolution");
        var width = Child(size, "Width")?.Value;
        var height = Child(size, "Height")?.Value;
        var detail = string.Join(' ', new[] { Child(video, "Encoding")?.Value, width is not null && height is not null ? $"{width}x{height}" : null }
            .Where(s => !string.IsNullOrEmpty(s)));
        var name = Child(profile, "Name")?.Value is { Length: > 0 } n ? n : token;
        return Text(detail.Length > 0 ? $"{name} ({detail})" : name, 80);
    }

    /// <summary>A name from the network as one short line: no control or direction characters.</summary>
    private static string Text(string value, int max)
    {
        var clean = new string(value.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != UnicodeCategory.Format).ToArray()).Trim();
        return clean.Length > max ? clean[..max] : clean;
    }

    /// <summary>The login digest holds the time, and a camera refuses one far from its own clock, which is often wrong: ask
    /// for that clock first (this question needs no login).</summary>
    private static async Task<TimeSpan> ClockOffsetAsync(HttpClient http, Uri device, CancellationToken ct)
    {
        var reply = await CallAsync(http, device, Tds, "GetSystemDateAndTime", [], new("", ""), TimeSpan.Zero, ct);
        var utc = reply.Doc?.Descendants().FirstOrDefault(e => e.Name.LocalName == "UTCDateTime");
        int Part(string group, string name) => int.TryParse(Child(Child(utc, group), name)?.Value, out var n) ? n : -1;
        try
        {
            var camera = new DateTime(Part("Date", "Year"), Part("Date", "Month"), Part("Date", "Day"),
                Part("Time", "Hour"), Part("Time", "Minute"), Part("Time", "Second"), DateTimeKind.Utc);
            // the last year there is leaves no room to add to
            return camera.Year < 9999 ? camera - DateTime.UtcNow : TimeSpan.Zero;
        }
        catch (ArgumentOutOfRangeException) { return TimeSpan.Zero; }
    }

    private readonly record struct Login(string User, string Password);
    private readonly record struct Reply(XDocument? Doc, string? Error);

    private static async Task<Reply> CallAsync(HttpClient http, Uri url, XNamespace ns, string action, XElement[] body, Login login, TimeSpan offset, CancellationToken ct)
    {
        async Task<HttpResponseMessage> Send(string? authorization)
        {
            var header = new XElement(S + "Header");
            if (login.User.Length > 0) header.Add(UsernameToken(login, DateTime.UtcNow.Add(offset)));
            var envelope = new XElement(S + "Envelope", header, new XElement(S + "Body", new XElement(ns + action, body)));
            using var message = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(envelope.ToString(SaveOptions.DisableFormatting), Encoding.UTF8) };
            message.Content.Headers.ContentType = new("application/soap+xml") { CharSet = "utf-8", Parameters = { new("action", $"\"{ns.NamespaceName}/{action}\"") } };
            if (authorization is not null) message.Headers.TryAddWithoutValidation("Authorization", authorization);
            return await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct);
        }

        var response = await Send(null);
        try
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized && login.User.Length > 0)
            {
                var challenges = response.Headers.WwwAuthenticate;
                var digest = DigestAuthorization(challenges, "POST", url.PathAndQuery, login.User, login.Password, Convert.ToHexString(RandomNumberGenerator.GetBytes(16)));
                // Basic would send the password as plain text: it is never answered
                if (digest is null) return new(null, challenges.Any(c => c.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase))
                    && !challenges.Any(c => c.Scheme.Equals("Digest", StringComparison.OrdinalIgnoreCase)) ? "basic" : "login");
                response.Dispose();
                response = await Send(digest);
            }
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return new(null, "login");
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + read > MaxBytes) return new(null, "tooLarge");
                buffer.Write(chunk, 0, read);
            }
            XDocument doc;
            try { doc = Parse(buffer.ToArray()); }
            catch (XmlException) { return new(null, "badAnswer"); }
            var fault = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Fault");
            if (fault is not null)
                return new(null, fault.Value.Contains("NotAuthorized", StringComparison.OrdinalIgnoreCase)
                    || fault.Value.Contains("not authorized", StringComparison.OrdinalIgnoreCase) ? "login" : "badAnswer");
            return response.IsSuccessStatusCode ? new(doc, null) : new(null, "badAnswer");
        }
        finally { response.Dispose(); }
    }

    private static XElement UsernameToken(Login login, DateTime now)
    {
        var nonce = RandomNumberGenerator.GetBytes(16);
        var created = now.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        return new(Wsse + "Security", new XElement(Wsse + "UsernameToken",
            new XElement(Wsse + "Username", login.User),
            new XElement(Wsse + "Password", new XAttribute("Type", "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-username-token-profile-1.0#PasswordDigest"), Digest(nonce, created, login.Password)),
            new XElement(Wsse + "Nonce", new XAttribute("EncodingType", "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-soap-message-security-1.0#Base64Binary"), Convert.ToBase64String(nonce)),
            new XElement(Wsu + "Created", created)));
    }

    /// <summary>WS-Security UsernameToken digest: Base64(SHA-1(nonce + created + password)).</summary>
    internal static string Digest(byte[] nonce, string created, string password)
        => Convert.ToBase64String(SHA1.HashData([.. nonce, .. Encoding.UTF8.GetBytes(created), .. Encoding.UTF8.GetBytes(password)]));

    /// <summary>The HTTP digest answer (RFC 7616, MD5 or SHA-256) to a camera's challenges; null when none of them is a
    /// digest it can answer. It is written here rather than left to <c>Credentials</c>, which would also answer Basic.</summary>
    internal static string? DigestAuthorization(IEnumerable<AuthenticationHeaderValue> challenges, string method, string uri,
        string user, string password, string cnonce)
    {
        string? best = null;
        foreach (var challenge in challenges.Where(c => c.Scheme.Equals("Digest", StringComparison.OrdinalIgnoreCase)))
        {
            var p = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in ChallengeParameter().Matches(challenge.Parameter ?? ""))
                p[m.Groups[1].Value] = m.Groups[2].Success ? QuotedPair().Replace(m.Groups[2].Value, "$1") : m.Groups[3].Value;
            var algorithm = p.GetValueOrDefault("algorithm") ?? "MD5";
            var session = algorithm.EndsWith("-sess", StringComparison.OrdinalIgnoreCase);
            var name = (session ? algorithm[..^5] : algorithm).ToUpperInvariant();
            if (name is not ("MD5" or "SHA-256") || !p.TryGetValue("realm", out var realm) || !p.TryGetValue("nonce", out var nonce)) continue;
            var qop = p.TryGetValue("qop", out var offered);
            if (qop && !offered!.Split(',', StringSplitOptions.TrimEntries).Contains("auth", StringComparer.OrdinalIgnoreCase)) continue;

            string Hash(string s) => Convert.ToHexStringLower(name == "MD5" ? MD5.HashData(Encoding.UTF8.GetBytes(s)) : SHA256.HashData(Encoding.UTF8.GetBytes(s)));
            var a1 = Hash($"{user}:{realm}:{password}");
            if (session) a1 = Hash($"{a1}:{nonce}:{cnonce}");
            var a2 = Hash($"{method}:{uri}");
            var response = Hash(qop ? $"{a1}:{nonce}:00000001:{cnonce}:auth:{a2}" : $"{a1}:{nonce}:{a2}");

            static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
            var header = $"Digest username={Quote(user)}, realm={Quote(realm)}, nonce={Quote(nonce)}, uri={Quote(uri)}, response=\"{response}\", algorithm={algorithm}"
                + (qop ? $", qop=auth, nc=00000001, cnonce={Quote(cnonce)}" : session ? $", cnonce={Quote(cnonce)}" : "")
                + (p.TryGetValue("opaque", out var opaque) ? $", opaque={Quote(opaque)}" : "");
            if (name == "SHA-256") return header;
            best ??= header;
        }
        return best;
    }

    [GeneratedRegex("""([A-Za-z-]+)\s*=\s*(?:"((?:\\.|[^"\\])*)"|([^\s,]*))""")]
    private static partial Regex ChallengeParameter();

    [GeneratedRegex(@"\\(.)")]
    private static partial Regex QuotedPair();

    /// <summary>XML from the network: no DTD (so no entities), nothing fetched, no larger than an answer may be.</summary>
    private static XDocument Parse(byte[] xml)
    {
        using var reader = XmlReader.Create(new MemoryStream(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxBytes });
        return XDocument.Load(reader);
    }

    // ---------------------------------------------------------------- looking for cameras (WS-Discovery)

    private static readonly IPEndPoint DiscoveryGroup = new(IPAddress.Parse("239.255.255.250"), 3702);

    /// <summary>One address per active private network adapter: the adapters Wake-on-LAN uses, so no VPN, tunnel, container
    /// or public address.</summary>
    internal static IReadOnlyList<IPAddress> ProbeAddresses(IEnumerable<WakeOnLan.LanNic> nics) =>
        nics.GroupBy(n => n.Name).Select(g => g.First().Address).Take(MaxAdapters).ToList();

    /// <summary>Asks the local networks which ONVIF cameras are there and collects the answers for a few seconds.</summary>
    public static Task<List<OnvifFound>> DiscoverAsync(CancellationToken ct) =>
        DiscoverAsync(ProbeAddresses(WakeOnLan.EligibleNics()), DiscoveryGroup, SearchMs, ct);

    internal static async Task<List<OnvifFound>> DiscoverAsync(IReadOnlyList<IPAddress> from, IPEndPoint to, int waitMs, CancellationToken ct)
    {
        var probe = Encoding.UTF8.GetBytes(
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><e:Envelope xmlns:e=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:w=\"http://schemas.xmlsoap.org/ws/2004/08/addressing\" " +
            "xmlns:d=\"http://schemas.xmlsoap.org/ws/2005/04/discovery\" xmlns:dn=\"http://www.onvif.org/ver10/network/wsdl\"><e:Header><w:MessageID>uuid:" + Guid.NewGuid() +
            "</w:MessageID><w:To>urn:schemas-xmlsoap-org:ws:2005:04:discovery</w:To><w:Action>http://schemas.xmlsoap.org/ws/2005/04/discovery/Probe</w:Action></e:Header>" +
            "<e:Body><d:Probe><d:Types>dn:NetworkVideoTransmitter</d:Types></d:Probe></e:Body></e:Envelope>");
        var found = new ConcurrentDictionary<string, OnvifFound>(StringComparer.OrdinalIgnoreCase);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(waitMs);
        await Task.WhenAll(from.Select(local => ProbeAsync(local, to, probe, found, stop.Token)));
        ct.ThrowIfCancellationRequested();
        return [.. found.Values.OrderBy(f => f.Address, StringComparer.OrdinalIgnoreCase).Take(MaxFound)];
    }

    private static async Task ProbeAsync(IPAddress local, IPEndPoint to, byte[] probe, ConcurrentDictionary<string, OnvifFound> found, CancellationToken ct)
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Bind(new IPEndPoint(local, 0));
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1); // this network only
            await socket.SendToAsync(probe, SocketFlags.None, to, ct);
            var buffer = new byte[64 * 1024];
            EndPoint any = new IPEndPoint(IPAddress.Any, 0);
            while (found.Count < MaxFound)
            {
                var received = await socket.ReceiveFromAsync(buffer, SocketFlags.None, any, ct);
                if (received.RemoteEndPoint is IPEndPoint sender && KlipperConfig.IsLocal(sender.Address)
                    && ParseProbeMatch(buffer.AsSpan(0, received.ReceivedBytes), sender.Address) is { } hit)
                    found.TryAdd(hit.Address, hit);
            }
        }
        catch (OperationCanceledException) { } // the wait is over
        catch (SocketException) { } // an adapter that cannot send or has gone: the others still search
    }

    /// <summary>One camera's answer to the probe. Its host is the address it answered from; scheme, port and path are what
    /// it announced, HTTPS first.</summary>
    internal static OnvifFound? ParseProbeMatch(ReadOnlySpan<byte> datagram, IPAddress sender)
    {
        XDocument doc;
        try { doc = Parse(datagram.ToArray()); }
        catch (XmlException) { return null; }
        string[] Words(string element) => (doc.Descendants().FirstOrDefault(e => e.Name.LocalName == element)?.Value ?? "")
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        var announced = Words("XAddrs")
            .Select(x => Uri.TryCreate(x, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u : null)
            .OfType<Uri>()
            .OrderByDescending(u => u.Scheme == "https")
            .ThenByDescending(u => u.DnsSafeHost == sender.ToString())
            .FirstOrDefault();
        if (announced is null) return null;
        var host = sender.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{sender}]" : sender.ToString();
        var url = new UriBuilder(announced.Scheme, host, announced.Port, announced.AbsolutePath).Uri;

        var scopes = Words("Scopes");
        string? Scope(string key) => scopes.Where(s => s.StartsWith($"onvif://www.onvif.org/{key}/", StringComparison.OrdinalIgnoreCase))
            .Select(s => s[$"onvif://www.onvif.org/{key}/".Length..]).FirstOrDefault(s => s.Length > 0);
        return new(FieldAddress(url), Text(Uri.UnescapeDataString(Scope("name") ?? Scope("hardware") ?? ""), 60));
    }

    /// <summary>The shortest text <see cref="ServiceUrl"/> reads back as this address: "host:port" for the usual plain one.</summary>
    private static string FieldAddress(Uri u)
    {
        var path = u.AbsolutePath is DevicePath or "/" ? "" : u.AbsolutePath;
        var authority = u.IsDefaultPort ? u.Host : $"{u.Host}:{u.Port}";
        return u.Scheme == "http" && path == "" ? authority : $"{u.Scheme}://{authority}{path}";
    }
}
