using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>Streamer.bot actions in the Control Deck (#2559), against answers in the shape its documentation gives.</summary>
public sealed class StreamerBotTests : IDisposable
{
    private const string Id = "4af4bdef-f396-421f-a1a5-02983ae638cb";
    private readonly string _dir = Directory.CreateTempSubdirectory("phonebox-streamerbot-").FullName;
    private readonly List<(string Method, string Url, string Body)> _calls = [];
    private Func<HttpResponseMessage> _answer = () => new(HttpStatusCode.NoContent);

    private sealed class Handler(StreamerBotTests test) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            test._calls.Add((r.Method.Method, r.RequestUri!.AbsoluteUri, r.Content is null ? "" : await r.Content.ReadAsStringAsync(ct)));
            return test._answer();
        }
    }
    private StreamerBot Client() => new(new HttpClient(new Handler(this)));
    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public async Task TheListHasTheActionsThatCanBeChosen()
    {
        using var bot = Client();
        _answer = () => Json($$"""{"actions":[{"id":"{{Id.ToUpperInvariant()}}","name":"Sound","group":"x","enabled":true},{"id":"7c1d2e60-55aa-4c1e-9f0a-1d3b5c7e9f10","name":"BRB"},{"id":"no","name":"Bad"},{"id":"{{Id}}"},5]}""");
        var list = await bot.List(null, default);
        Assert.Null(list.ErrorKind);
        Assert.Equal([new("7c1d2e60-55aa-4c1e-9f0a-1d3b5c7e9f10", "BRB"), new StreamerBotAction(Id, "Sound")], list.Actions);
        Assert.Equal(("GET", "http://127.0.0.1:7474/GetActions", ""), Assert.Single(_calls));
    }

    [Fact]
    public async Task AListThatCannotBeReadSaysWhy()
    {
        using var bot = Client();
        foreach (var port in new[] { "0", "65536", "-1", "7474/x", "host:1" }) Assert.Equal("port", (await bot.List(port, default)).ErrorKind);
        Assert.Empty(_calls);
        foreach (var body in new[] { "<html>", "[]", "{}", """{"actions":5}""" })
        {
            _answer = () => Json(body);
            Assert.Equal("notStreamerBot", (await bot.List(" 8080 ", default)).ErrorKind);
        }
        _answer = () => new(HttpStatusCode.NotFound);
        Assert.Equal("notStreamerBot", (await bot.List("8080", default)).ErrorKind);
        _answer = () => throw new HttpRequestException("refused");
        Assert.Equal("unreachable", (await bot.List("8080", default)).ErrorKind);
        Assert.All(_calls, c => Assert.Equal("http://127.0.0.1:8080/GetActions", c.Url));
    }

    private ControlDeck Deck(string target, string? device = null, bool enabled = true, string pad = "macro-pad", object? options = null, bool page = true)
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            controls = new { actions = new[] { new { id = "brb", label = "Be right back", kind = "streamerbot", target, device, argument = "secret", enabled } }, profiles = new[] { new { id = "live", label = "Live", actions = new[] { "brb" } } } },
            pages = new object[]
            {
                new { id = "home", title = "Home", widgets = Array.Empty<object>() },
                new { id = "p", title = "P", enabled = page, widgets = new[] { new { id = "w", type = pad, x = 0, y = 0, w = 6, h = 4, options = options ?? new { streamerbot = true } } } },
            },
        }));
        return new(new ConfigStore(path), new PortableDeckNative(null!, null!), NullLogger<ControlDeck>.Instance) { StreamerBot = Client() };
    }

    [Fact]
    public async Task ATapRunsTheChosenActionOnce()
    {
        using var deck = Deck(Id, "8080");
        Assert.True((await deck.Act("action", "brb", null, null, null, null, default)).Ok);
        Assert.Equal(("POST", "http://127.0.0.1:8080/DoAction", $$$"""{"action":{"id":"{{{Id}}}"}}"""), Assert.Single(_calls));

        _answer = () => throw new HttpRequestException("refused");
        var failed = await deck.Act("action", "brb", null, null, null, null, default);
        Assert.Equal((false, StreamerBot.NoAnswer), (failed.Ok, failed.Error));
        Assert.Equal(2, _calls.Count); // not repeated: the first one may have run
    }

    public static TheoryData<string, string, bool, bool> Pads => new()
    {
        { "macro-pad", """{"streamerbot":true}""", true, true },
        { "script-pad", """{"streamerbot":true,"ids":["other","brb"]}""", true, true },
        { "macro-pad", "{}", true, false }, // off by default
        { "macro-pad", """{"streamerbot":true}""", false, false }, // its page is hidden
        { "macro-pad", """{"streamerbot":true,"ids":["other"]}""", true, false }, // it does not show this control
        { "macro-pad", """{"streamerbot":true,"ids":"other"}""", true, false }, // no list: not taken for "all of them"
        { "clock", """{"streamerbot":true}""", true, false },
    };

    [Theory]
    [MemberData(nameof(Pads))]
    public async Task ItRunsOnlyWhileAPadThatMayShowsIt(string pad, string options, bool page, bool runs)
    {
        using var deck = Deck(Id, pad: pad, options: JsonDocument.Parse(options).RootElement, page: page);
        var result = await deck.Act("action", "brb", null, null, null, null, default);
        Assert.Equal((runs, runs ? null : StreamerBot.NotAllowed), (result.Ok, result.Error));
        Assert.Equal(runs ? 1 : 0, _calls.Count);
    }

    [Fact]
    public async Task AnAudioProfileThatMayNotRunItChangesNothing()
    {
        using var deck = Deck(Id, options: new { }); // reading or changing the sound would throw here: there is no native side
        var result = await deck.Act("profile", "live", null, null, null, null, default);
        Assert.Equal((false, StreamerBot.NotAllowed), (result.Ok, result.Error));
        Assert.Empty(_calls);
    }

    [Theory]
    [InlineData("", null, true)]
    [InlineData("Be right back", null, true)]
    [InlineData(Id, "example.com:80", true)]
    [InlineData(Id, null, false)]
    public async Task OneThatIsNotSetUpOrIsOffSendsNothing(string target, string? device, bool enabled)
    {
        using var deck = Deck(target, device, enabled);
        Assert.False((await deck.Act("action", "brb", null, null, null, null, default)).Ok);
        Assert.False((await deck.Act("action", Id, null, null, null, null, default)).Ok); // Streamer.bot's own id is no control
        Assert.Empty(_calls);
    }

    [Theory]
    [InlineData(Id, null, true)]
    [InlineData(Id, "8080", true)]
    [InlineData(Id, "70000", false)]
    [InlineData(Id, "abc", false)]
    [InlineData("Be right back", null, false)]
    public void OneThatCannotRunShowsAsUnavailable(string target, string? device, bool available)
    {
        using var deck = Deck(target, device);
        Assert.Equal(available, deck.Describe(new() { Id = "brb", Label = "Be right back", Kind = StreamerBot.Kind, Target = target, Device = device }).Available);
    }

    [Fact]
    public void TheListIsForTheSettingsPageOnly() =>
        Assert.False(Lan.AllowedOverLan(new PathString("/api/controls/streamerbot/actions")));
}
