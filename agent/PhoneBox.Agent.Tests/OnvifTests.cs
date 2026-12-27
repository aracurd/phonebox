using System.Net;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using PhoneBox.Agent;
using Xunit;

/// <summary>Finding an ONVIF camera from its row in Settings: the digests, which hosts are asked, what a camera's answer may
/// turn into, and that nothing hostile in it gets through. The probe answer in Fixtures was recorded from a camera (address,
/// ids and names replaced); the other answers are written after the ONVIF schema in the two shapes cameras use.</summary>
public sealed class OnvifTests
{
    private const string Ip = "192.168.1.20";
    private static readonly IPAddress[] Addresses = [IPAddress.Parse(Ip)];

    // shape 1: the usual prefixes, the media service in GetCapabilities
    private const string Envelope = "<s:Envelope xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:tds=\"http://www.onvif.org/ver10/device/wsdl\" " +
        "xmlns:trt=\"http://www.onvif.org/ver10/media/wsdl\" xmlns:tt=\"http://www.onvif.org/ver10/schema\"><s:Body>{0}</s:Body></s:Envelope>";
    private const string Clock = "<tds:GetSystemDateAndTimeResponse><tds:SystemDateAndTime><tt:UTCDateTime><tt:Time><tt:Hour>7</tt:Hour><tt:Minute>50</tt:Minute><tt:Second>45</tt:Second></tt:Time>" +
        "<tt:Date><tt:Year>2020</tt:Year><tt:Month>3</tt:Month><tt:Day>9</tt:Day></tt:Date></tt:UTCDateTime></tds:SystemDateAndTime></tds:GetSystemDateAndTimeResponse>";
    private const string Profiles = "<trt:GetProfilesResponse>" +
        "<trt:Profiles token=\"p1\"><tt:Name>Main</tt:Name><tt:VideoEncoderConfiguration><tt:Name>e1</tt:Name><tt:Encoding>H264</tt:Encoding><tt:Resolution><tt:Width>1920</tt:Width><tt:Height>1080</tt:Height></tt:Resolution></tt:VideoEncoderConfiguration>" +
        "<tt:AudioEncoderConfiguration><tt:Encoding>G711</tt:Encoding></tt:AudioEncoderConfiguration></trt:Profiles>" +
        "<trt:Profiles token=\"p2\"><tt:Name>Sub</tt:Name></trt:Profiles></trt:GetProfilesResponse>";

    private static string Wrap(string body) => string.Format(Envelope, body);
    // the camera names itself by an address of its own (10.0.0.5), as one behind a router does
    private static string Capabilities(string xaddr = "http://10.0.0.5:8000/onvif/media_service") =>
        Wrap($"<tds:GetCapabilitiesResponse><tds:Capabilities><tt:Media><tt:XAddr>{xaddr}</tt:XAddr></tt:Media></tds:Capabilities></tds:GetCapabilitiesResponse>");
    private static string StreamUri(string uri) =>
        Wrap($"<trt:GetStreamUriResponse><trt:MediaUri><tt:Uri>{uri}</tt:Uri></trt:MediaUri></trt:GetStreamUriResponse>");

    private static string Normal(string body) =>
        body.Contains("GetSystemDateAndTime") ? Wrap(Clock)
        : body.Contains("GetCapabilities") ? Capabilities()
        : body.Contains("GetProfiles") ? Wrap(Profiles)
        : body.Contains(">p1<") ? StreamUri($"rtsp://{Ip}:8554/main?x=1&amp;y=2") : StreamUri($"rtsp://{Ip}/sub");

    // shape 2: the SOAP-ENV prefixes of gSOAP cameras, a default namespace on the reply and a login written into the address
    private static string Gsoap(string body)
    {
        static string W(string inner) => "<?xml version=\"1.0\" encoding=\"UTF-8\"?><SOAP-ENV:Envelope xmlns:SOAP-ENV=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:tt=\"http://www.onvif.org/ver10/schema\"><SOAP-ENV:Header/><SOAP-ENV:Body>" + inner + "</SOAP-ENV:Body></SOAP-ENV:Envelope>";
        if (body.Contains("GetSystemDateAndTime")) return W("<SOAP-ENV:Fault><SOAP-ENV:Reason><SOAP-ENV:Text>Action not supported</SOAP-ENV:Text></SOAP-ENV:Reason></SOAP-ENV:Fault>");
        if (body.Contains("GetCapabilities")) return W($"<GetCapabilitiesResponse xmlns=\"http://www.onvif.org/ver10/device/wsdl\"><Capabilities><tt:Device><tt:XAddr>http://{Ip}/onvif/device_service</tt:XAddr></tt:Device><tt:Media><tt:XAddr>http://{Ip}/onvif/Media</tt:XAddr><tt:StreamingCapabilities/></tt:Media></Capabilities></GetCapabilitiesResponse>");
        if (body.Contains("GetProfiles")) return W("<GetProfilesResponse xmlns=\"http://www.onvif.org/ver10/media/wsdl\"><Profiles fixed=\"true\" token=\"Profile_1\"><tt:Name>mainStream</tt:Name><tt:VideoSourceConfiguration token=\"v\"><tt:Name>VideoSourceConfig</tt:Name><tt:Bounds x=\"0\" y=\"0\" width=\"2560\" height=\"1440\"/></tt:VideoSourceConfiguration><tt:VideoEncoderConfiguration token=\"e\"><tt:Encoding>H265</tt:Encoding><tt:Resolution><tt:Width>2560</tt:Width><tt:Height>1440</tt:Height></tt:Resolution></tt:VideoEncoderConfiguration></Profiles></GetProfilesResponse>");
        return W($"<GetStreamUriResponse xmlns=\"http://www.onvif.org/ver10/media/wsdl\"><MediaUri><tt:Uri>rtsp://factory:factory@{Ip}:554/Streaming/Channels/101?transportmode=unicast&amp;profile=Profile_1</tt:Uri><tt:Timeout>PT60S</tt:Timeout></MediaUri></GetStreamUriResponse>");
    }

    private sealed record Call(Uri Url, string Body, string? Authorization);

    private sealed class Camera(Func<Call, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public Camera(Func<string, string> body) : this(c => Xml(body(c.Body))) { }
        public readonly List<Call> Calls = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var call = new Call(request.RequestUri!, await request.Content!.ReadAsStringAsync(ct),
                request.Headers.TryGetValues("Authorization", out var a) ? string.Join(",", a) : null);
            Calls.Add(call);
            return reply(call);
        }
    }

    private static HttpResponseMessage Xml(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/soap+xml") };

    private static HttpResponseMessage Challenge(params string[] challenges)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("") };
        foreach (var c in challenges) response.Headers.TryAddWithoutValidation("WWW-Authenticate", c);
        return response;
    }

    private static Func<string, CancellationToken, Task<IPAddress[]>> Resolves(params string[] ips) =>
        (_, _) => Task.FromResult(ips.Select(IPAddress.Parse).ToArray());

    private static Task<(List<OnvifProfile>? Streams, string? Error)> Ask(HttpMessageHandler camera, string address = Ip + ":8000",
        string user = "admin", string password = "hunter2-secret") =>
        Onvif.StreamsAsync(address, user, password, new HttpClient(camera), Resolves(Ip), CancellationToken.None);

    // ---------------------------------------------------------------- digests

    [Fact]
    public void TheUsernameTokenDigestMatchesTheOnvifExample()
    {
        var nonce = Convert.FromBase64String("LKqI6G/AikKCQrN0zqZFlg==");
        Assert.Equal("tuOSpGlFlIXsozq4HFNeeGeFLEI=", Onvif.Digest(nonce, "2010-09-16T07:50:45Z", "userpassword"));
    }

    // RFC 7616 §3.9.1
    [Theory]
    [InlineData("MD5", "8ca523f5e9506fed4657c9700eebdbec")]
    [InlineData("SHA-256", "753927fa0e85d155564e2e272a28d1802ca10daf4496794697cf8db5856cb6c1")]
    public void TheHttpDigestMatchesTheRfcExample(string algorithm, string response)
    {
        var challenge = new AuthenticationHeaderValue("Digest", "realm=\"http-auth@example.org\", qop=\"auth, auth-int\", algorithm=" + algorithm +
            ", nonce=\"7ypf/xlj9XXwfDPEoM4URrv/xwf94BcCAzFZH4GiTo0v\", opaque=\"FQhe/qaU925kfnzjCev0ciny7QMkPqMAFRtzCUYo5tdS\"");
        var header = Onvif.DigestAuthorization([challenge], "GET", "/dir/index.html", "Mufasa", "Circle of Life", "f2/wE4q74E6zIJEtWaHKaf5wv/H5QzzpXusqGemxURZJ");
        Assert.Contains($"response=\"{response}\"", header);
        Assert.Contains("qop=auth, nc=00000001", header);
        Assert.Contains("opaque=\"FQhe/qaU925kfnzjCev0ciny7QMkPqMAFRtzCUYo5tdS\"", header);
        Assert.DoesNotContain("Circle of Life", header);
    }

    [Fact]
    public void BasicAndUnknownChallengesAreNotAnswered() => Assert.Null(Onvif.DigestAuthorization(
        [new("Basic", "realm=\"cam\""), new("Digest", "realm=\"cam\", nonce=\"n\", algorithm=SHA-512-256"), new("Digest", "realm=\"cam\", nonce=\"n\", qop=\"auth-int\"")],
        "POST", "/", "admin", "pw", "c"));

    [Fact]
    public async Task ACameraThatOnlyOffersBasicNeverGetsThePassword()
    {
        var camera = new Camera(c => c.Body.Contains("GetSystemDateAndTime") ? Xml(Wrap(Clock)) : Challenge("Basic realm=\"cam\""));
        var (streams, error) = await Ask(camera);
        Assert.Null(streams);
        Assert.Equal("basic", error);
        Assert.All(camera.Calls, c => Assert.Null(c.Authorization));
        Assert.DoesNotContain(camera.Calls, c => c.Body.Contains("hunter2-secret"));
    }

    [Fact]
    public async Task AnHttpDigestCameraIsAnswered()
    {
        var camera = new Camera(c => c.Body.Contains("GetSystemDateAndTime") || c.Authorization is not null
            ? Xml(Normal(c.Body)) : Challenge("Basic realm=\"cam\"", "Digest realm=\"cam\", nonce=\"abc\", qop=\"auth\""));
        var (streams, error) = await Ask(camera);
        Assert.Null(error);
        Assert.Equal(2, streams!.Count);
        Assert.All(camera.Calls.Where(c => c.Authorization is not null), c =>
        {
            Assert.StartsWith("Digest username=\"admin\", realm=\"cam\"", c.Authorization);
            Assert.Contains($"uri=\"{c.Url.AbsolutePath}\"", c.Authorization);
        });
    }

    [Fact]
    public async Task ARefusedLoginIsTriedOnce()
    {
        var camera = new Camera(c => c.Body.Contains("GetSystemDateAndTime") ? Xml(Wrap(Clock)) : Challenge("Digest realm=\"cam\", nonce=\"abc\""));
        Assert.Equal("login", (await Ask(camera)).Error);
        Assert.Equal(3, camera.Calls.Count); // the clock, the challenge, the answer
    }

    [Fact]
    public async Task ANotAuthorizedFaultIsALoginProblem()
    {
        var fault = Wrap("<s:Fault><s:Code><s:Value>s:Sender</s:Value><s:Subcode><s:Value>ter:NotAuthorized</s:Value></s:Subcode></s:Code><s:Reason><s:Text>Sender not Authorized</s:Text></s:Reason></s:Fault>");
        var camera = new Camera(c => c.Body.Contains("GetSystemDateAndTime") ? Xml(Wrap(Clock)) : Xml(fault, HttpStatusCode.BadRequest));
        Assert.Equal("login", (await Ask(camera)).Error);
    }

    // ---------------------------------------------------------------- asking a camera

    [Fact]
    public async Task StreamsComeBackOnTheChosenHostWithTheLogin()
    {
        var camera = new Camera(Normal);
        var (streams, error) = await Ask(camera, password: "p@ss word");
        Assert.Null(error);
        Assert.Equal(
            [new OnvifProfile("Main (H264 1920x1080)", $"rtsp://admin:p%40ss%20word@{Ip}:8554/main?x=1&y=2"), new("Sub", $"rtsp://admin:p%40ss%20word@{Ip}/sub")], streams);
        Assert.All(streams!, s => Assert.True(CameraFeeds.ValidUrl(s.Url)));
        // the media service is asked at the chosen host, with the path the camera announced
        Assert.All(camera.Calls, c => Assert.Equal(Ip, c.Url.Host));
        Assert.Contains(camera.Calls, c => c.Url.AbsoluteUri == $"http://{Ip}:8000/onvif/media_service");
    }

    [Fact]
    public async Task TheOtherShapeOfAnswerWorksToo()
    {
        var (streams, error) = await Ask(new Camera(Gsoap), Ip, password: "pw");
        Assert.Null(error);
        // the login the camera wrote into its address is replaced by the one typed
        Assert.Equal([new OnvifProfile("mainStream (H265 2560x1440)", $"rtsp://admin:pw@{Ip}:554/Streaming/Channels/101?transportmode=unicast&profile=Profile_1")], streams);
    }

    [Fact]
    public async Task ThePasswordIsNeverSentAsTextAndTheCamerasClockIsUsed()
    {
        var camera = new Camera(Normal);
        await Ask(camera);
        Assert.DoesNotContain(camera.Calls, c => c.Body.Contains("hunter2-secret"));
        Assert.DoesNotContain("UsernameToken", camera.Calls[0].Body); // the clock is asked without a login
        Assert.Contains("PasswordDigest", camera.Calls[1].Body);
        Assert.Contains(">2020-03-09T07:5", camera.Calls[1].Body);
    }

    [Theory]
    [InlineData("9999")]
    [InlineData("0")]
    [InlineData("soon")]
    public async Task ANonsenseClockIsIgnored(string year)
    {
        var clock = Wrap(Clock.Replace("2020", year).Replace("<tt:Month>3<", "<tt:Month>12<").Replace("<tt:Day>9<", "<tt:Day>31<")
            .Replace("<tt:Hour>7<", "<tt:Hour>23<").Replace("<tt:Minute>50<", "<tt:Minute>59<").Replace("<tt:Second>45<", "<tt:Second>59<"));
        var (streams, _) = await Ask(new Camera(b => b.Contains("GetSystemDateAndTime") ? clock : Normal(b)));
        Assert.Equal(2, streams!.Count);
    }

    [Fact]
    public async Task ACameraWithoutALoginIsAskedWithoutOne()
    {
        var camera = new Camera(Normal);
        var (streams, _) = await Ask(camera, user: "", password: "");
        Assert.DoesNotContain(camera.Calls, c => c.Body.Contains("UsernameToken") || c.Authorization is not null);
        Assert.Equal($"rtsp://{Ip}:8554/main?x=1&y=2", streams![0].Url);
    }

    [Theory]
    [InlineData("192.168.1.20:8000", "http://192.168.1.20:8000/onvif/device_service")]
    [InlineData(" cam.local ", "http://cam.local/onvif/device_service")]
    [InlineData("https://192.168.1.20", "https://192.168.1.20/onvif/device_service")]
    [InlineData("http://192.168.1.20:2020/custom/path?x=1", "http://192.168.1.20:2020/custom/path")]
    [InlineData("rtsp://admin:secret@192.168.1.20:554/stream1", "http://192.168.1.20/onvif/device_service")]
    [InlineData("rtsps://192.168.1.20:322/a", "https://192.168.1.20/onvif/device_service")]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("file:///etc/passwd", null)]
    [InlineData("ftp://192.168.1.20", null)]
    [InlineData("http://admin:secret@192.168.1.20", null)]
    public void TheAddressFieldBecomesTheDeviceService(string? typed, string? expected) => Assert.Equal(expected, Onvif.ServiceUrl(typed)?.AbsoluteUri);

    [Theory]
    [InlineData("http://192.168.1.20/d", "http://192.168.1.20:8899/m", "http://192.168.1.20:8899/m")]
    [InlineData("http://192.168.1.20:8000/d", "http://10.0.0.5:81/m", "http://192.168.1.20:8000/m")] // another host: nothing of its authority
    [InlineData("http://192.168.1.20/d", "https://192.168.1.20/m", "https://192.168.1.20/m")]
    [InlineData("http://192.168.1.20/d", "https://10.0.0.5:8443/m", "https://192.168.1.20:8443/m")] // announced HTTPS is kept
    [InlineData("https://192.168.1.20:8443/d", "http://192.168.1.20:80/m", "https://192.168.1.20:8443/m")] // never back to HTTP
    [InlineData("http://192.168.1.20/d", "ftp://192.168.1.20/m", null)]
    [InlineData("http://192.168.1.20/d", "", null)]
    public void AnAnnouncedAddressStaysOnTheChosenHost(string chosen, string announced, string? expected) =>
        Assert.Equal(expected, Onvif.Announced(new Uri(chosen), announced)?.AbsoluteUri);

    // ---------------------------------------------------------------- hostile answers

    [Theory]
    [InlineData("rtsp://203.0.113.9/live")] // another host
    [InlineData("rtsp://192.168.1.99:554/live")]
    [InlineData("rtsp://192.168.1.20@evil.example/live")]
    [InlineData("http://192.168.1.20/evil.mp4")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("concat:/etc/passwd")]
    [InlineData("")]
    public async Task AStreamAddressThatIsNotRtspOnThatHostIsDropped(string uri)
    {
        var (streams, error) = await Ask(new Camera(b => b.Contains("GetStreamUri") ? StreamUri(uri) : Normal(b)));
        Assert.Null(streams);
        Assert.Equal("noStream", error);
    }

    [Fact]
    public async Task ACameraChosenByNameMayAnswerWithThatNamesAddress()
    {
        var (streams, _) = await Ask(new Camera(Normal), "cam.local", password: "pw");
        Assert.Equal("rtsp://admin:pw@cam.local:8554/main?x=1&y=2", streams![0].Url);
    }

    [Fact]
    public async Task AForeignMediaServiceIsNotAsked()
    {
        var camera = new Camera(b => b.Contains("GetCapabilities") ? Capabilities("http://evil.example:9999/collect") : Normal(b));
        await Ask(camera);
        Assert.All(camera.Calls, c => Assert.Equal(($"{Ip}", 8000), (c.Url.Host, c.Url.Port)));
    }

    [Fact]
    public async Task XmlWithADtdIsRefused()
    {
        var xxe = "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e SYSTEM \"file:///C:/Windows/win.ini\">]><s:Envelope xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\"><s:Body>&e;</s:Body></s:Envelope>";
        var (streams, error) = await Ask(new Camera(b => b.Contains("GetSystemDateAndTime") ? Wrap(Clock) : xxe));
        Assert.Null(streams);
        Assert.Equal("badAnswer", error);
    }

    [Fact]
    public async Task AnAnswerOverOneMegabyteIsRefused()
    {
        var big = Wrap(new string('a', Onvif.MaxBytes));
        Assert.Equal("tooLarge", (await Ask(new Camera(b => b.Contains("GetSystemDateAndTime") ? Wrap(Clock) : big))).Error);
    }

    [Fact]
    public async Task ScriptAndControlCharactersInAProfileNameStayText()
    {
        var name = "&lt;img src=x onerror=alert(1)&gt;\u202E\u0085" + new string('n', 200);
        var (streams, _) = await Ask(new Camera(b => b.Contains("GetProfiles")
            ? Wrap($"<trt:GetProfilesResponse><trt:Profiles token=\"p1\"><tt:Name>{name}</tt:Name></trt:Profiles></trt:GetProfilesResponse>") : Normal(b)));
        Assert.StartsWith("<img src=x onerror=alert(1)>n", streams![0].Name);
        Assert.Equal(80, streams[0].Name.Length);
    }

    [Fact]
    public async Task AtMostEightProfilesAreAsked()
    {
        var many = Wrap("<trt:GetProfilesResponse>" + string.Concat(Enumerable.Range(0, 50).Select(i => $"<trt:Profiles token=\"t{i}\"/>")) + "</trt:GetProfilesResponse>");
        var camera = new Camera(b => b.Contains("GetProfiles") ? many : Normal(b));
        var (streams, _) = await Ask(camera);
        Assert.Equal(Onvif.MaxProfiles, streams!.Count);
        Assert.Equal(Onvif.MaxProfiles, camera.Calls.Count(c => c.Body.Contains("GetStreamUri")));
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("https://203.0.113.9/onvif/device_service")]
    [InlineData("rtsp://[2001:db8::1]/x")]
    public async Task AnInternetAddressIsNotAsked(string address)
    {
        var camera = new Camera(Normal);
        Assert.Equal("notLocal", (await Ask(camera, address)).Error);
        Assert.Empty(camera.Calls);
    }

    [Fact]
    public async Task ANameThatResolvesToTheInternetIsNotConnectedTo()
    {
        var resolve = Resolves("8.8.8.8");
        var (_, error) = await Onvif.StreamsAsync("camera.example", "admin", "pw", Onvif.NewClient(resolve), resolve, CancellationToken.None);
        Assert.Equal("notLocal", error);
    }

    // ---------------------------------------------------------------- over a real connection

    private static async Task<(WebApplication App, int Port)> Serve(RequestDelegate handle, X509Certificate2? certificate = null)
    {
        var port = TestPorts.Reserve();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrelHttpsConfiguration();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, port, l => { if (certificate is not null) l.UseHttps(certificate); }));
        var app = builder.Build();
        app.Run(handle);
        await app.StartAsync();
        return (app, port);
    }

    [Fact]
    public async Task ARedirectIsNotFollowed()
    {
        var followed = 0;
        var (other, otherPort) = await Serve(_ => { Interlocked.Increment(ref followed); return Task.CompletedTask; });
        var (camera, port) = await Serve(context =>
        {
            context.Response.StatusCode = 307;
            context.Response.Headers.Location = $"http://127.0.0.1:{otherPort}/collect";
            return Task.CompletedTask;
        });
        await using (other)
        await using (camera)
        {
            var resolve = Resolves("127.0.0.1");
            var (_, error) = await Onvif.StreamsAsync($"127.0.0.1:{port}", "admin", "pw", Onvif.NewClient(resolve), resolve, CancellationToken.None);
            Assert.Equal("badAnswer", error);
            Assert.Equal(0, followed);
        }
    }

    [Fact]
    public async Task ACamerasOwnCertificateIsAccepted_AndBasicIsNotSent()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=camera", key, HashAlgorithmName.SHA256);
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        using var certificate = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
        var authorizations = new List<string>();
        var (app, port) = await Serve(context =>
        {
            lock (authorizations) authorizations.AddRange(context.Request.Headers.Authorization.Select(a => a!));
            context.Response.StatusCode = 401;
            context.Response.Headers.WWWAuthenticate = "Basic realm=\"camera\"";
            return Task.CompletedTask;
        }, certificate);
        await using (app)
        {
            var resolve = Resolves("127.0.0.1");
            var (_, error) = await Onvif.StreamsAsync($"https://127.0.0.1:{port}", "admin", "pw", Onvif.NewClient(resolve), resolve, CancellationToken.None);
            Assert.Equal("basic", error); // the TLS connection was made, and Basic was left unanswered
            Assert.Empty(authorizations);
        }
    }

    // ---------------------------------------------------------------- the search

    [Fact]
    public void ARecordedProbeAnswerGivesTheSendersAddressThePortAndTheName()
    {
        var answer = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "onvif-probe-match.xml"));
        // the camera names itself 192.0.2.10; it answered from another address
        Assert.Equal(new OnvifFound($"{Ip}:8000", "Camera 1"), Onvif.ParseProbeMatch(answer, IPAddress.Parse(Ip)));
    }

    private static byte[] ProbeMatch(string xaddrs, string scopes = "") => Encoding.UTF8.GetBytes(
        "<e:Envelope xmlns:e=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:d=\"http://schemas.xmlsoap.org/ws/2005/04/discovery\"><e:Body><d:ProbeMatches><d:ProbeMatch>" +
        $"<d:Scopes>{scopes}</d:Scopes><d:XAddrs>{xaddrs}</d:XAddrs></d:ProbeMatch></d:ProbeMatches></e:Body></e:Envelope>");

    [Theory]
    [InlineData("http://192.168.1.20/onvif/device_service", Ip)]
    [InlineData("http://169.254.3.4/onvif/device_service http://192.168.1.20:2020/onvif/device_service", Ip + ":2020")]
    [InlineData("http://192.168.1.20/onvif/device_service https://192.168.1.20/onvif/device_service", "https://" + Ip)] // HTTPS first
    [InlineData("http://192.168.1.20:8000/custom", "http://" + Ip + ":8000/custom")]
    public void TheAnnouncedServiceBecomesWhatTheAddressFieldTakes(string xaddrs, string expected)
    {
        var found = Onvif.ParseProbeMatch(ProbeMatch(xaddrs), IPAddress.Parse(Ip));
        Assert.Equal(expected, found?.Address);
        Assert.Equal(Ip, Onvif.ServiceUrl(found!.Address)!.Host);
    }

    [Fact]
    public void AHostileProbeAnswerIsIgnoredOrKeptAsText()
    {
        var ip = IPAddress.Parse(Ip);
        Assert.Null(Onvif.ParseProbeMatch("not xml"u8, ip));
        Assert.Null(Onvif.ParseProbeMatch([], ip)); // cameras send empty datagrams too
        Assert.Null(Onvif.ParseProbeMatch("<!DOCTYPE x [<!ENTITY e \"1\">]><x/>"u8, ip));
        Assert.Null(Onvif.ParseProbeMatch(ProbeMatch("ftp://192.168.1.20/x javascript:alert(1)"), ip));
        var found = Onvif.ParseProbeMatch(ProbeMatch("http://evil.example/d", "onvif://www.onvif.org/name/%3Cscript%3E%0A" + new string('n', 200)), ip);
        Assert.Equal($"http://{Ip}/d", found!.Address); // the host it answered from, not the one it points to
        Assert.StartsWith("<script>n", found.Name);
        Assert.Equal(60, found.Name.Length);
    }

    [Fact]
    public async Task TheSearchKeepsAtMostItsCapAndStopsAfterItsWait()
    {
        using var network = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var cameras = Task.Run(async () =>
        {
            var probe = await network.ReceiveAsync();
            Assert.Contains("NetworkVideoTransmitter", Encoding.UTF8.GetString(probe.Buffer));
            for (var i = 0; i < Onvif.MaxFound + 8; i++) await network.SendAsync(ProbeMatch($"http://10.0.0.5:{8000 + i}/onvif/device_service"), probe.RemoteEndPoint);
        });
        var found = await Onvif.DiscoverAsync([IPAddress.Loopback], (IPEndPoint)network.Client.LocalEndPoint!, 5000, CancellationToken.None);
        await cameras;
        Assert.Equal(Onvif.MaxFound, found.Count);

        // nothing answers: the search ends by itself
        var quiet = Onvif.DiscoverAsync([IPAddress.Loopback], (IPEndPoint)network.Client.LocalEndPoint!, 200, CancellationToken.None);
        Assert.Empty(await quiet.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Theory]
    [InlineData(NetworkInterfaceType.Ethernet, "Ethernet", "192.168.1.5", true)]
    [InlineData(NetworkInterfaceType.Wireless80211, "Wi-Fi", "10.1.2.3", true)]
    [InlineData(NetworkInterfaceType.Ethernet, "Ethernet", "203.0.113.5", false)]
    [InlineData(NetworkInterfaceType.Ethernet, "WireGuard Tunnel", "10.1.2.3", false)]
    [InlineData(NetworkInterfaceType.Ppp, "Dial-up", "10.1.2.3", false)]
    [InlineData(NetworkInterfaceType.Ethernet, "Tailscale", "100.64.1.2", false)]
    public void OnlyPrivateNetworkAdaptersAreSearched(NetworkInterfaceType type, string name, string address, bool searched) =>
        Assert.Equal(searched, WakeOnLan.IsEligible(type, name, hasGateway: true, IPAddress.Parse(address), IPAddress.Parse("255.255.255.0")));

    [Fact]
    public void EachAdapterIsProbedOnce()
    {
        static WakeOnLan.LanNic Nic(string name, string address) => new(name, IPAddress.Parse(address), IPAddress.Broadcast, new byte[6], Wired: true);
        Assert.Equal([IPAddress.Parse("192.168.1.5"), IPAddress.Parse("10.0.0.2")],
            Onvif.ProbeAddresses([Nic("Ethernet", "192.168.1.5"), Nic("Ethernet", "192.168.1.6"), Nic("Wi-Fi", "10.0.0.2")]));
    }

    [Theory]
    [InlineData("/api/onvif/search")]
    [InlineData("/api/onvif/streams")]
    public void ThePhoneCannotSearchOrAsk(string path)
    {
        Assert.False(Lan.AllowedOverLan(path));
        var lan = new LanConfig { Enabled = true, Token = new string('p', 32), WebhookToken = new string('w', 32) };
        foreach (var token in new[] { lan.Token, lan.WebhookToken })
            Assert.Equal(Lan.LanAccess.Denied, Lan.AuthorizeRequest(lan, "POST", path, "", "Bearer " + token, null));
    }
}
