using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

/// <summary>Calendar addresses are fetched as the feeds are: no redirect into this computer, a size cap, http(s) only.</summary>
public sealed class CalendarFetchTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "phonebox-calendar-fetch-" + Guid.NewGuid().ToString("N"));
    public CalendarFetchTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private CalendarMonitor Monitor(HttpMessageHandler? handler = null, Func<string, TimeSpan>? processingBudget = null) =>
        new(new ConfigStore(Path.Combine(_dir, "config.json")), NullLogger<CalendarMonitor>.Instance)
        {
            Handler = handler,
            ProcessingBudget = processingBudget ?? (_ => CalendarMonitor.DefaultProcessingBudget),
        };

    private const string Ics = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nEND:VCALENDAR\r\n";

    [Theory]
    [InlineData("webcal://calendar.example/a.ics", "https://calendar.example/a.ics")]
    [InlineData("WEBCALS://calendar.example/a.ics", "https://calendar.example/a.ics")]
    [InlineData(" https://calendar.example/a.ics ", "https://calendar.example/a.ics")]
    [InlineData("http://192.168.1.5/cal.ics", "http://192.168.1.5/cal.ics")]
    [InlineData("ftp://calendar.example/a.ics", null)]
    [InlineData("file:///etc/passwd", null)]
    [InlineData("feed://calendar.example/a.ics", null)]
    [InlineData("https://user:secret@calendar.example/a.ics", null)]
    [InlineData("webcal://user@calendar.example/a.ics", null)]
    [InlineData("calendar.example/a.ics", null)]
    [InlineData("", null)]
    public void OnlyWebAndWebcalAddressesWithoutUserInfo(string configured, string? expected) =>
        Assert.Equal(expected, CalendarMonitor.FetchAddress(configured));

    [Fact]
    public async Task ARedirectToTheAgentIsRefusedBeforeAnyRequest()
    {
        var handler = new FeedHttpTests.Fake(req => req.RequestUri!.Host == "calendar.example"
            ? FeedHttpTests.Redirect("http://127.0.0.1:8765/api/settings")
            : new HttpResponseMessage(HttpStatusCode.OK));
        using var monitor = Monitor(handler);
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => monitor.FetchAsync("webcal://calendar.example/a.ics", CancellationToken.None));
        Assert.Contains("refused", ex.Message);
        Assert.Single(handler.Seen);
    }

    [Fact]
    public async Task TheRealHandlerNeverConnectsToThisComputer()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var monitor = Monitor();
        await Assert.ThrowsAsync<HttpRequestException>(() => monitor.FetchAsync($"http://127.0.0.1:{port}/a.ics", CancellationToken.None));
        await Assert.ThrowsAsync<HttpRequestException>(() => monitor.FetchAsync($"http://localhost:{port}/a.ics", CancellationToken.None));
        Assert.False(listener.Pending()); // nothing reached the socket
    }

    [Fact]
    public async Task ACalendarMayBeLargerThanAFeedButNotUnbounded()
    {
        // between the feed cap and the calendar cap: taken
        var body = Ics + new string('X', FeedHttp.MaxBytes + 1024);
        using (var monitor = Monitor(new FeedHttpTests.Fake(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "text/calendar") })))
            Assert.Equal(body.Length, (await monitor.FetchAsync("https://calendar.example/a.ics", CancellationToken.None)).Length);
        // over it, without a Content-Length: the cap holds while reading
        var big = new byte[CalendarMonitor.MaxBytes + 1];
        using var over = Monitor(new FeedHttpTests.Fake(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new MemoryStream(big)) }));
        await Assert.ThrowsAsync<HttpRequestException>(() => over.FetchAsync("https://calendar.example/a.ics", CancellationToken.None));
    }

    [Fact]
    public async Task ACalendarWithItsWholeHistoryStillFindsTheUpcomingEvents()
    {
        // Google's secret iCal address sends the whole history: years of a busy calendar pass 8 MB (#2244)
        var now = DateTime.UtcNow;
        var ics = new StringBuilder("BEGIN:VCALENDAR\r\nVERSION:2.0\r\n");
        var past = now.AddYears(-8);
        for (var day = 0; ics.Length < 10 * 1024 * 1024 - 4096; day++)
            ics.Append($"BEGIN:VEVENT\r\nUID:past{day}\r\nDTSTART:{past.AddDays(day):yyyyMMdd'T'HHmmss'Z'}\r\n")
               .Append($"SUMMARY:Past event {day}\r\nDESCRIPTION:{new string('x', 1500)}\r\nEND:VEVENT\r\n");
        ics.Append($"BEGIN:VEVENT\r\nUID:soon\r\nDTSTART:{now.AddDays(1):yyyyMMdd'T'HHmmss'Z'}\r\nSUMMARY:Upcoming meeting\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
        var body = ics.ToString();
        Assert.True(body.Length > 8 * 1024 * 1024);
        using var monitor = Monitor(new FeedHttpTests.Fake(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "text/calendar") }));
        var text = await monitor.FetchAsync("https://calendar.google.com/calendar/ical/x/private-y/basic.ics", CancellationToken.None);
        var events = PhoneBox.Agent.Ics.Parse(text, now.Date.AddDays(-1), now.Date.AddDays(15), TimeZoneInfo.Utc).ToList();
        Assert.Contains(events, e => e.Title == "Upcoming meeting");
    }

    [Fact]
    public async Task ASlowFeedIsCutShortSoTheOtherCalendarsStillRefresh()
    {
        // a feed whose parse outlasts its processing budget (here: it has none) must not hold the loop or the healthy calendar's events
        var now = DateTime.UtcNow;
        var slow = new StringBuilder("BEGIN:VCALENDAR\r\nVERSION:2.0\r\n");
        for (var day = 0; slow.Length < 10 * 1024 * 1024; day++)
            slow.Append($"BEGIN:VEVENT\r\nUID:old{day}\r\nDTSTART:{now.AddDays(-day - 3):yyyyMMdd'T'HHmmss'Z'}\r\nSUMMARY:Old event {day}\r\nEND:VEVENT\r\n");
        slow.Append("END:VCALENDAR\r\n");
        var healthy = $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:soon\r\nDTSTART:{now.AddDays(1):yyyyMMdd'T'HHmmss'Z'}\r\nSUMMARY:Healthy meeting\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var slowFeed = slow.ToString();
        var handler = new FeedHttpTests.Fake(req => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(req.RequestUri!.Host == "slow.example" ? slowFeed : healthy, Encoding.UTF8, "text/calendar"),
        });
        using var monitor = Monitor(handler, url => url.Contains("slow.example") ? TimeSpan.Zero : CalendarMonitor.DefaultProcessingBudget);
        await monitor.Refresh(
        [
            new CalendarSource { Name = "Slow", Url = "https://slow.example/a.ics" },
            new CalendarSource { Name = "Healthy", Url = "https://healthy.example/b.ics" },
        ], CancellationToken.None);
        var snap = monitor.Snapshot();
        Assert.Contains(snap.Events, e => e.Title == "Healthy meeting");
        var error = Assert.Single(snap.Errors);
        Assert.StartsWith("Slow: the feed took longer than", error);
    }

    [Fact]
    public async Task ARuleRepeatingItsDaysByTheMillionDoesNotHoldTheLoop()
    {
        var now = DateTime.UtcNow;
        var rule = $"RRULE:FREQ=MONTHLY;BYDAY={string.Join(',', Enumerable.Repeat("MO,TU,WE,TH,FR,SA,SU", 60_000))};BYMONTHDAY={string.Join(',', Enumerable.Repeat(now.AddDays(1).Day, 400_000))}";
        var ics = $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:a\r\nDTSTART:{now.AddDays(1).AddYears(-1):yyyyMMdd'T'HHmmss'Z'}\r\n{rule}\r\nSUMMARY:Monthly\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var events = await Task.Run(() => PhoneBox.Agent.Ics.Parse(ics, now, now.AddDays(3), TimeZoneInfo.Utc, stop.Token).ToList()).WaitAsync(TimeSpan.FromSeconds(40));
        Assert.Equal("Monthly", Assert.Single(events).Title);
    }

    [Fact]
    public async Task ARuleWithEveryOrdinalThereIsDoesNotHoldTheLoop()
    {
        // each one different, so taking the repeats out does not help
        var now = DateTime.UtcNow;
        var rule = $"RRULE:FREQ=MONTHLY;BYDAY={string.Join(',', Enumerable.Range(1, 1_000_000).Select(n => n + "MO"))}";
        var ics = $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:a\r\nDTSTART:{now.AddYears(-1):yyyyMMdd'T'HHmmss'Z'}\r\n{rule}\r\nSUMMARY:Mondays\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var events = await Task.Run(() => PhoneBox.Agent.Ics.Parse(ics, now, now.AddDays(7), TimeZoneInfo.Utc, stop.Token).ToList()).WaitAsync(TimeSpan.FromSeconds(40));
        Assert.Equal("Mondays", Assert.Single(events).Title);
    }

    [Theory] // a filter whose every value is impossible matches no day; it is not the same as no filter
    [InlineData("FREQ=DAILY;BYMONTHDAY=40")]
    [InlineData("FREQ=MONTHLY;BYMONTHDAY=-40")]
    [InlineData("FREQ=YEARLY;BYMONTHDAY=40")]
    [InlineData("FREQ=MONTHLY;BYDAY=60MO")]
    [InlineData("FREQ=YEARLY;BYDAY=60MO")]
    [InlineData("FREQ=DAILY;BYSETPOS=400")]
    [InlineData("FREQ=DAILY;BYSETPOS=-400")]
    public void AFilterWithOnlyImpossibleValuesGivesNoEvents(string rule)
    {
        var from = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var ics = $"BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:a\r\nDTSTART:20251201T090000Z\r\nRRULE:{rule}\r\nSUMMARY:x\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        Assert.Empty(PhoneBox.Agent.Ics.Parse(ics, from, from.AddDays(60)));
    }

    [Fact]
    public async Task EachRequestCarriesOneUserAgent()
    {
        var agents = new List<string>();
        var handler = new FeedHttpTests.Fake(req =>
        {
            lock (agents) agents.Add(req.Headers.UserAgent.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Ics, Encoding.UTF8, "text/calendar") };
        });
        using var monitor = Monitor(handler);
        for (var i = 0; i < 3; i++) Assert.Equal(Ics, await monitor.FetchAsync("https://calendar.example/a.ics", CancellationToken.None));
        Assert.Equal(3, agents.Count);
        Assert.All(agents, a => Assert.Equal($"PhoneBox/{AppPaths.Version}", a)); // never one more "PhoneBox" per run
    }
}
