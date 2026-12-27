using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

/// <summary>
/// The NAS widget's Unraid servers: the API's answers (recorded on a server with no array disk, and built from the API's
/// source for an array with parity) become what the phone gets, a server is read only while a widget shows it and only for
/// the parts its views need, the key goes only to the pinned certificate, and the address, the key and the pin never
/// reach the phone.
/// </summary>
public sealed class UnraidTests : IDisposable
{
    private readonly string _configPath = Path.Combine(Path.GetTempPath(), $"phonebox-unraid-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        try { File.Delete(_configPath); } catch (IOException) { }
    }

    private static JsonObject Fixture() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "unraid-7.4.json")))!.AsObject();

    /// <summary>One part of a saved answer, as the reader gets it: <c>data.&lt;part&gt;</c>.</summary>
    private static JsonElement Part(string set, string part) =>
        JsonDocument.Parse(Fixture()[set]![part]!["data"]![part]!.ToJsonString()).RootElement.Clone();

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact(DisplayName = "A server with no array disk: a started, empty array, NEVER_RUN, and the pools in both units")]
    public void PoolsOnly()
    {
        var (array, pools, disks) = UnraidReport.Storage(Part("recorded", "array"));
        Assert.NotNull(array);
        Assert.Equal("STARTED", array.State);
        Assert.Equal(0, array.Disks);
        Assert.Equal(0, array.Parities);
        Assert.Null(array.Size); // no data disk: no space to show, rather than 0 of 0
        Assert.Null(array.Used);
        Assert.Equal("NEVER_RUN", array.Check!.Status);
        Assert.Null(array.Check.Started);
        Assert.Null(array.Check.Ended);

        Assert.Equal(["cache", "storage"], pools.Select(p => p.Name));
        // the space in units of 1,000 bytes, as the web interface's Main tab shows it (265 GB and 4.87 TB used)
        Assert.Equal(264_523_686_000, pools[0].Used);
        Assert.Equal(999_715_369_000, pools[0].Size);
        Assert.Equal(4_866_655_683_000, pools[1].Used);
        Assert.Equal(10_000_831_295_000, pools[1].Size);
        Assert.All(pools, p => Assert.Equal((1, true, "DISK_OK", 0L), (p.Disks, p.Healthy, p.Status, p.Errors)));

        // a disk's size in units of 1,024 bytes: the same 10.0 TB as its file system
        Assert.Equal(["cache", "storage"], disks.Select(d => d.Name));
        Assert.Equal(976_761_560L * 1024, disks[0].Size);
        Assert.Equal(9_766_436_812L * 1024, disks[1].Size);
        Assert.Equal(10.0, Math.Round(disks[1].Size!.Value / 1e12, 1));
        Assert.Equal(Math.Round(pools[1].Size!.Value / 1e12, 1), Math.Round(disks[1].Size!.Value / 1e12, 1));
        Assert.All(disks, d => Assert.Equal(("pool", 32, true, true), (d.Role, d.Temp!.Value, d.Healthy!.Value, d.Spinning!.Value)));
        Assert.Equal([false, true], disks.Select(d => d.Rotational));
        Assert.Equal(["cache", "storage"], disks.Select(d => d.Pool));
    }

    [Fact(DisplayName = "An array with parity: its space from its data disks, a spun-down disk without a temperature, a disabled one, a pool of two devices")]
    public void ArrayWithParity()
    {
        var (array, pools, disks) = UnraidReport.Storage(Part("made", "array"));
        Assert.NotNull(array);
        Assert.Equal((3, 1), (array.Disks, array.Parities)); // the empty slot (DISK_NP) is no disk
        Assert.Equal((2_100_000_000L + 3_700_000_000 + 1_000_000_000) * 1000, array.Used);
        Assert.Equal(3L * 3_998_639_460 * 1000, array.Size);
        Assert.Equal(("RUNNING", 42), (array.Check!.Status, array.Check.Progress!.Value));
        Assert.Equal(DateTimeOffset.Parse("2026-12-20T02:00:00Z").ToUnixTimeMilliseconds(), array.Check.Started);
        Assert.Null(array.Check.Ended); // still running

        Assert.Equal(["parity", "disk1", "disk2", "disk3", "cache", "cache2", "vms"], disks.Select(d => d.Name));
        Assert.Equal(["parity", "data", "data", "data", "pool", "pool", "pool"], disks.Select(d => d.Role));
        var disk2 = disks.Single(d => d.Name == "disk2");
        Assert.Equal((false, (int?)null, true), (disk2.Spinning!.Value, disk2.Temp, disk2.Healthy!.Value)); // spun down: no temperature, still healthy
        var disk3 = disks.Single(d => d.Name == "disk3");
        Assert.Equal(("DISK_DSBL", false, 12L), (disk3.Status, disk3.Healthy!.Value, disk3.Errors!.Value));

        // "cache2" is the second device of "cache": one pool of two, with the space its first device reports
        Assert.Equal(["cache", "vms"], pools.Select(p => p.Name));
        Assert.Equal((2, 450_000_000_000L, 1_000_203_000_000L), (pools[0].Disks, pools[0].Used!.Value, pools[0].Size!.Value));
        Assert.Equal(["cache", "cache"], disks.Where(d => d.Name.StartsWith("cache")).Select(d => d.Pool));
        Assert.Equal((1, true), (pools[1].Disks, pools[1].Healthy!.Value));
    }

    [Fact(DisplayName = "The parity check: a finished one ends at its start plus its duration, with its errors; a pool's health is its devices'")]
    public void ParityAndPoolHealth()
    {
        var done = UnraidReport.Check(Json("""{ "status": "COMPLETED", "progress": 0, "errors": 3, "date": "2026-12-14T01:00:00.000Z", "duration": 36000 }"""))!;
        Assert.Equal(DateTimeOffset.Parse("2026-12-14T11:00:00Z").ToUnixTimeMilliseconds(), done.Ended);
        Assert.Equal(3, done.Errors);
        Assert.Null(done.Progress);
        var paused = UnraidReport.Check(Json("""{ "status": "PAUSED", "progress": 140, "date": "2026-12-14T01:00:00.000Z", "duration": 600 }"""))!;
        Assert.Equal((100, (long?)null), (paused.Progress!.Value, paused.Ended));
        Assert.Null(UnraidReport.Check(Json("""{ "progress": 3 }""")));

        var names = new HashSet<string> { "fast", "fast2", "fast3", "slow" };
        Assert.Equal("fast", UnraidReport.PoolOf("fast3", names));
        Assert.Equal("slow", UnraidReport.PoolOf("slow", names));
        Assert.Equal("disk2", UnraidReport.PoolOf("disk2", names)); // no "disk" pool: a name of its own

        var (_, pools, _) = UnraidReport.Storage(Json("""
            { "state": "STARTED", "caches": [
              { "name": "fast", "status": "DISK_OK", "numErrors": 0, "fsSize": 100, "fsUsed": 10 },
              { "name": "fast2", "status": "DISK_DSBL", "numErrors": 2 },
              { "name": "slow", "status": null, "fsSize": "300", "fsUsed": "30" } ] }
            """));
        Assert.Equal(("DISK_DSBL", false, 2L), (pools[0].Status, pools[0].Healthy!.Value, pools[0].Errors!.Value));
        Assert.Null(pools[1].Healthy); // a device of unknown status: neither healthy nor in trouble
        Assert.Equal((30_000L, 300_000L), (pools[1].Used!.Value, pools[1].Size!.Value)); // a BigInt sent as a string
    }

    [Fact(DisplayName = "info: the name, the Unraid version, and the boot time made an uptime on the agent's clock")]
    public void Info()
    {
        var info = Part("recorded", "info");
        var boot = DateTimeOffset.Parse("2026-12-17T17:14:53.285Z").ToUnixTimeMilliseconds();
        var i = UnraidReport.Info(info, boot + 2 * 86_400_000L)!;
        Assert.Equal(("Tower", "7.4.1", 172_800.0), (i.Hostname, i.Version, i.UptimeSec!.Value));
        Assert.Equal(boot + 2 * 86_400_000L, i.UptimeAt);
        Assert.Null(UnraidReport.Info(info, boot - 5000)!.UptimeSec); // the server's clock ahead of the agent's: no uptime rather than a negative one
        Assert.Null(UnraidReport.Info(Json("[]"), 0));
        Assert.Null(UnraidReport.Info(Json("""{ "os": { "uptime": "yesterday" } }"""), 0)!.UptimeSec);
    }

    [Fact(DisplayName = "Docker: names without the '/', health and times only from the status text, the state and autostart")]
    public void Containers()
    {
        var list = UnraidReport.Containers(Part("recorded", "docker"))!;
        Assert.Equal(21, list.Count);
        Assert.Equal(list.Select(c => c.Name).Order(StringComparer.OrdinalIgnoreCase), list.Select(c => c.Name));
        Assert.All(list, c => Assert.DoesNotContain("/", c.Name));
        Assert.Equal(2, list.Count(c => c.Healthy == false)); // "Up 2 days (unhealthy)", while the state says RUNNING
        Assert.Equal(7, list.Count(c => c.Healthy == true));
        Assert.All(list.Where(c => c.Healthy == false), c => Assert.Equal("RUNNING", c.State));
        Assert.Equal(("EXITED", (bool?)null), list.Where(c => c.State != "RUNNING").Select(c => (c.State, c.Healthy)).Single());
        Assert.Equal(4, list.Count(c => c.AutoStart == false));
        // "Up 2 days", with or without a health, and "Up 47 hours"; the one stopped, "Exited (137) 9 days ago"
        Assert.Equal(17, list.Count(c => c.UpSec == 2 * 86_400));
        Assert.Equal(3, list.Count(c => c.UpSec == 47 * 3600));
        Assert.Equal(((long?)null, (long?)(9 * 86_400), (int?)137), list.Where(c => c.State == "EXITED").Select(c => (c.UpSec, c.StoppedSec, c.ExitCode)).Single());
        Assert.All(list.Where(c => c.State == "RUNNING"), c => Assert.Null(c.StoppedSec));

        var odd = UnraidReport.Containers(Json("""
            { "containers": [ { "names": [], "state": "RUNNING" }, { "names": ["/a"], "status": "Up 5 seconds (health: starting)" }, 7 ] }
            """))!;
        Assert.Equal(new UnraidContainer("a", "UNKNOWN", null, null, 5), odd.Single());
        Assert.Null(UnraidReport.Containers(Json("""{ "containers": null }""")));
    }

    [Theory(DisplayName = "Docker's status text: how long up, or how long ago stopped and with which code; nothing else")]
    [InlineData("Up 2 days (healthy)", 172_800L, null, null)]
    [InlineData("Up About an hour", 3600L, null, null)]
    [InlineData("Up Less than a second", 0L, null, null)]
    [InlineData("Up About a minute (health: starting)", 60L, null, null)]
    [InlineData("Up 3 months (Paused)", 7_776_000L, null, null)]
    [InlineData("Up 2 years", 63_072_000L, null, null)]
    [InlineData("Exited (0) 2 weeks ago", null, 1_209_600L, 0)]
    [InlineData("Exited (137) 1 second ago", null, 1L, 137)]
    [InlineData("Exited (-1) About an hour ago", null, 3600L, -1)]
    [InlineData("Created", null, null, null)]
    [InlineData("Restarting (1) 5 seconds ago", null, null, null)]
    [InlineData("Up for a while", null, null, null)]
    [InlineData("", null, null, null)]
    public void Since(string status, long? up, long? stopped, int? code) =>
        Assert.Equal((up, stopped, code), UnraidReport.Since(status));

    [Fact(DisplayName = "Notifications: the unread counts; the warnings and alerts, the alerts first, never an info")]
    public void Notifications()
    {
        var none = Part("recorded", "notifications");
        Assert.Equal(new UnraidNotices(0, 0, 0), UnraidReport.Notices(none));
        Assert.Empty(UnraidReport.Alerts(none)!);

        var some = Part("made", "notifications");
        Assert.Equal(new UnraidNotices(3, 1, 1), UnraidReport.Notices(some));
        var alerts = UnraidReport.Alerts(some)!;
        Assert.Equal(["ALERT", "WARNING"], alerts.Select(a => a.Level));
        Assert.Equal("Alert [TOWER] - Disk 3 in error state (disk dsbl)", alerts[0].Subject);
        Assert.Equal("WDC_WD40EFRX (sdd)", alerts[0].Text);
        Assert.Equal(DateTimeOffset.Parse("2026-12-19T22:40:00Z").ToUnixTimeMilliseconds(), alerts[0].At);
        Assert.Equal("Unraid Disk 9", UnraidReport.Alerts(Json("""{ "warningsAndAlerts": [ { "title": "Unraid Disk 9", "importance": "WARNING" } ] }"""))!.Single().Subject);
        Assert.Null(UnraidReport.Alerts(Json("""{ "overview": {} }"""))); // not asked for: not an empty list
    }

    [Fact(DisplayName = "Answers: a refused key, a role that may not read, a part that failed alone, a query this version cannot run")]
    public void Answers()
    {
        // the answer of the server checked on 2026-12-20 to a wrong key: HTTP 200, no data
        var refused = UnraidReport.Answer(Json("""
            {"errors":[{"message":"API key validation failed","locations":[{"line":1,"column":3}],"path":["info"],"extensions":{"code":"UNAUTHENTICATED","originalError":{"message":"API key validation failed","error":"Unauthorized","statusCode":401}}}],"data":null}
            """));
        Assert.Equal(("auth", false), (refused.Kind, refused.Data.HasValue));
        Assert.Equal("role", UnraidReport.Answer(Json("""{"errors":[{"message":"no","path":["array"],"extensions":{"code":"FORBIDDEN"}}],"data":null}""")).Kind);
        // the notifications cannot be null, so their failure took the whole answer: ask again without them
        var partial = UnraidReport.Answer(Json("""{"errors":[{"message":"x","path":["notifications","warningsAndAlerts"],"extensions":{"code":"INTERNAL_SERVER_ERROR"}}],"data":null}"""));
        Assert.Equal("partial", partial.Kind);
        Assert.Equal(["notifications"], partial.Failed);
        Assert.Equal("other", partial.Why!["notifications"]);
        // a role that may not read the notifications: still asked again without them, and the reason is kept
        var forbidden = UnraidReport.Answer(Json("""{"errors":[{"message":"no","path":["notifications","overview"],"extensions":{"code":"FORBIDDEN"}}],"data":null}"""));
        Assert.Equal(("partial", "role"), (forbidden.Kind, forbidden.Why!["notifications"]));
        // Docker can be null: its failure leaves the rest
        var docker = UnraidReport.Answer(Json("""{"errors":[{"message":"x","path":["docker","containers"],"extensions":{"code":"INTERNAL_SERVER_ERROR"}}],"data":{"array":{"state":"STARTED"},"docker":null}}"""));
        Assert.True(docker.Data.HasValue);
        Assert.Equal("other", docker.Why!["docker"]);
        Assert.Null(UnraidReport.Containers(UnraidReport.Obj(docker.Data!.Value, "docker")));
        Assert.Equal("notUnraid", UnraidReport.Answer(Json("""{"errors":[{"message":"Cannot query field","extensions":{"code":"GRAPHQL_VALIDATION_FAILED"}}]}""")).Kind);
        Assert.Equal("notUnraid", UnraidReport.Answer(Json("[1]")).Kind);
        Assert.Equal("notUnraid", UnraidReport.Answer(Json("{}")).Kind);
        Assert.Equal("other", UnraidReport.Answer(Json("""{"errors":[{"message":"x","path":["array"],"extensions":{"code":"INTERNAL_SERVER_ERROR"}}],"data":null}""")).Kind);
    }

    [Fact(DisplayName = "One query per round, holding only what the shown views need; never the root disks query, never a mutation")]
    public void TheQuery()
    {
        var pools = UnraidReport.Query(TrueNasMonitor.Views.Pools);
        Assert.StartsWith("{ info {", pools);
        Assert.Contains("array { state parityCheckStatus", pools);
        Assert.DoesNotContain("notifications", pools);
        Assert.DoesNotContain("docker", pools);
        var overview = UnraidReport.Query(TrueNasMonitor.Views.Overview);
        Assert.Contains("notifications { overview { unread", overview);
        Assert.Contains("docker { containers {", overview); // the overview counts the containers
        Assert.DoesNotContain("warningsAndAlerts", overview);
        Assert.Contains("warningsAndAlerts", UnraidReport.Query(TrueNasMonitor.Views.Alerts | TrueNasMonitor.Views.Overview));
        var all = UnraidReport.Query(TrueNasMonitor.Views.Overview | TrueNasMonitor.Views.Pools | TrueNasMonitor.Views.Alerts | TrueNasMonitor.Views.Disks | TrueNasMonitor.Views.Docker);
        Assert.Contains("docker { containers { names state status autoStart iconUrl } }", all);
        Assert.Contains("iconUrl", overview); // the settings' preview can show the Docker view before it is saved
        Assert.DoesNotContain("iconUrl", pools);
        Assert.Contains("docker { containers { names state status autoStart } }", UnraidReport.Query(TrueNasMonitor.Views.Docker, ["icons"]));
        foreach (var q in new[] { pools, overview, all })
        {
            Assert.DoesNotContain("mutation", q);
            Assert.Equal(1, q.Split(" disks {").Length - 1); // the array's data disks; the root disks query runs SMART commands
            Assert.DoesNotContain("smart", q, StringComparison.OrdinalIgnoreCase);
        }
        var without = UnraidReport.Query(TrueNasMonitor.Views.Overview | TrueNasMonitor.Views.Docker, ["notifications", "docker"]);
        Assert.Equal(UnraidReport.Query(TrueNasMonitor.Views.Pools), without);
    }

    [Fact(DisplayName = "A container's picture: an id for the phone, its address kept on the computer, and only a public one")]
    public void IconAddresses()
    {
        static string Container(string name, string icon) => $$"""{ "names": ["/{{name}}"], "state": "RUNNING", "status": "Up 2 days", "iconUrl": {{icon}} }""";
        var list = UnraidReport.Containers(Json($$"""
            { "containers": [ {{Container("a", "\"https://icons.example.com/a.png\"")}}, {{Container("b", "\"http://192.168.1.50/b.png\"")}},
              {{Container("c", "\"/plugins/images/question.png\"")}}, {{Container("d", "null")}}, {{Container("e", "\"file:///etc/passwd\"")}},
              {{Container("f", "\"https://icons.example.com/" + new string('f', 2100) + "\"")}} ] }
            """))!;
        Assert.Equal("https://icons.example.com/a.png", list[0].IconUrl);
        Assert.Matches("^[0-9a-f]{16}$", list[0].Icon);
        Assert.All(list.Skip(1), c => Assert.Equal((null, null), (c.Icon, c.IconUrl)));
        var phone = JsonSerializer.Serialize(list, JsonSerializerOptions.Web);
        Assert.Contains($"\"icon\":\"{list[0].Icon}\"", phone);
        Assert.DoesNotContain("example.com", phone);
    }

    private sealed class Site(Func<Uri, HttpResponseMessage> answer, Func<int, CancellationToken, Task>? before = null) : HttpMessageHandler
    {
        public readonly ConcurrentQueue<HttpRequestMessage> Asked = new();
        private int _count;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Enqueue(request);
            if (before is not null) await before(Interlocked.Increment(ref _count), ct);
            return answer(request.RequestUri!);
        }
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    [Fact(DisplayName = "A picture is downloaded once; a redirect to the network, an SVG, a page or too large a file is not served")]
    public async Task IconDownloads()
    {
        static HttpResponseMessage Ok(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        static HttpResponseMessage To(string url) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(url) } };
        var site = new Site(u => u.AbsolutePath switch
        {
            "/ok" => Ok(Png),
            "/moved" => To("https://other.example.com/ok"),
            "/inside" => To("https://192.168.1.1/ok"),
            "/plain" => To("http://other.example.com/ok"),
            "/svg" => Ok("<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray()),
            "/large" => Ok([.. Png, .. new byte[UnraidIcons.MaxBytes]]),
            _ => new(HttpStatusCode.NotFound),
        });
        using var icons = new UnraidIcons(site);
        Task<(byte[] Data, string Type)?> Get(string path) => icons.GetAsync("https://icons.example.com" + path, () => true, CancellationToken.None, CancellationToken.None);
        Assert.Equal("image/png", (await Get("/ok"))!.Value.Type);
        Assert.Equal(Png, (await Get("/ok"))!.Value.Data);
        Assert.Single(site.Asked);
        Assert.NotNull(await Get("/moved"));
        foreach (var bad in new[] { "/inside", "/plain", "/svg", "/large", "/none" }) Assert.Null(await Get(bad));
        Assert.DoesNotContain(site.Asked, r => r.RequestUri!.Host == "192.168.1.1" || r.RequestUri.Scheme == "http");
        var asked = site.Asked.Count;
        Assert.Null(await Get("/none")); // a failure is not asked again at once
        Assert.Equal(asked, site.Asked.Count);
        Assert.Null(await icons.GetAsync("https://icons.example.com/late", () => false, CancellationToken.None, CancellationToken.None)); // no longer shown
        Assert.Equal(asked, site.Asked.Count);
    }

    [Fact(DisplayName = "A download stops when its server is no longer read: no further redirect, and neither a picture nor a failure is kept")]
    public async Task IconDownloadsEndWithTheirView()
    {
        const string Url = "https://icons.example.com/moved";
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        static HttpResponseMessage Answer(Uri u) => u.AbsolutePath == "/moved"
            ? new(HttpStatusCode.Found) { Headers = { Location = new Uri("https://other.example.com/ok") } }
            : new(HttpStatusCode.OK) { Content = new ByteArrayContent(Png) };

        // the reading ends while the site has not answered yet
        var site = new Site(Answer, (n, ct) => { if (n > 1) return Task.CompletedTask; reached.TrySetResult(); return Task.Delay(Timeout.Infinite, ct); });
        using (var icons = new UnraidIcons(site))
        using (var life = new CancellationTokenSource())
        {
            var get = icons.GetAsync(Url, () => true, life.Token, CancellationToken.None);
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(5));
            life.Cancel();
            Assert.Null(await get.WaitAsync(TimeSpan.FromSeconds(3))); // at once, not at the six-second limit
            Assert.Single(site.Asked);
            Assert.NotNull(await icons.GetAsync(Url, () => true, CancellationToken.None, CancellationToken.None)); // not remembered as a failure
        }

        // turned off in the settings, before the monitor has ended the reading: the redirect is not followed
        reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var wanted = true;
        site = new Site(Answer, (_, _) => { reached.TrySetResult(); return go.Task; });
        using (var icons = new UnraidIcons(site))
        {
            var get = icons.GetAsync(Url, () => Volatile.Read(ref wanted), CancellationToken.None, CancellationToken.None);
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Volatile.Write(ref wanted, false);
            go.SetResult();
            Assert.Null(await get);
            Assert.Single(site.Asked);
        }

        // cleared meanwhile: a late picture does not come back into the emptied cache
        reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        go = new(TaskCreationOptions.RunContinuationsAsynchronously);
        site = new Site(Answer, (_, _) => { reached.TrySetResult(); return go.Task; });
        using (var icons = new UnraidIcons(site))
        {
            var get = icons.GetAsync("https://icons.example.com/ok", () => true, CancellationToken.None, CancellationToken.None);
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(5));
            icons.Clear();
            go.SetResult();
            Assert.Null(await get);
            Assert.NotNull(await icons.GetAsync("https://icons.example.com/ok", () => true, CancellationToken.None, CancellationToken.None));
            Assert.Equal(2, site.Asked.Count);
        }
    }

    [Fact(DisplayName = "Two downloads of one picture at once: the one that fails does not take away the other's picture")]
    public async Task IconFailureKeepsThePicture()
    {
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fail = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var site = new Site(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Png) }, async (n, _) =>
        {
            if (n == 2) both.SetResult();
            await both.Task;
            if (n == 1) return;
            await fail.Task;
            throw new HttpRequestException("reset");
        });
        using var icons = new UnraidIcons(site);
        Task<(byte[] Data, string Type)?> Get() => icons.GetAsync("https://icons.example.com/a", () => true, CancellationToken.None, CancellationToken.None);
        Task<(byte[] Data, string Type)?> first = Get(), second = Get();
        Assert.NotNull(await first);
        fail.SetResult();
        Assert.NotNull(await second); // the picture the other one brought
        Assert.NotNull(await Get());
        Assert.Equal(2, site.Asked.Count);
    }

    [Fact(DisplayName = "A server's address changed: its old containers' pictures are not served, even before its reading is replaced")]
    public async Task IconsOfAChangedServer()
    {
        await using var nas = await FakeUnraid.StartAsync();
        var store = new ConfigStore(_configPath);
        string Config(string host) => $$"""
            { "trueNas": { "enabled": true, "servers": [ { "name": "Tower", "type": "unraid", "host": "{{host}}", "port": {{nas.Port}}, "apiKey": "{{FakeUnraid.Key}}", "fingerprint": "{{nas.Fingerprint}}" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ { "type": "truenas", "x": 0, "y": 0, "w": 4, "h": 3, "options": { "show": "docker" } } ] } ] }
            """;
        Assert.Null(store.Save(Config("127.0.0.1")));
        var site = new Site(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Png) });
        // the settings are looked at once, so the old reading stays for the whole test
        var monitor = new UnraidMonitor(store, NullLogger<UnraidMonitor>.Instance) { ConfigCheck = TimeSpan.FromHours(1), Icons = new UnraidIcons(site) };
        UnraidServerStatus Tower() => monitor.Status(store.Get().TrueNas, store.Get().TrueNas.Servers[0]);
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            await Until(() => Tower() is { State: "connected", Docker.Count: 21 });
            var id = Tower().Docker![0].Icon;
            Assert.NotNull(await monitor.Icon(id, CancellationToken.None));
            Assert.Null(store.Save(Config("127.0.0.2")));
            Assert.Null(Tower().Docker);
            Assert.Null(await monitor.Icon(id, CancellationToken.None));
        }
        finally { await monitor.StopAsync(CancellationToken.None); }
    }

    [Fact(DisplayName = "A picture's answer lets the browser take it for nothing but a picture")]
    public void IconHeaders()
    {
        foreach (var picture in new (byte[], string)?[] { (Png, "image/png"), null })
        {
            var res = new DefaultHttpContext().Response;
            var result = UnraidIcons.Answer(picture, res);
            Assert.Equal("nosniff", res.Headers.XContentTypeOptions.ToString());
            Assert.Equal("default-src 'none'", res.Headers.ContentSecurityPolicy.ToString());
            Assert.Equal("no-store", res.Headers.CacheControl.ToString());
            Assert.Equal(picture is null ? 404 : null, (result as IStatusCodeHttpResult)?.StatusCode);
        }
    }

    [Theory(DisplayName = "The Docker view's pictures come through the agent, by id only; an API without them still gives the containers")]
    [InlineData(false, "docker")]
    [InlineData(false, "overview")]
    [InlineData(true, "docker")]
    public async Task IconsOfAServer(bool old, string show)
    {
        await using var nas = await FakeUnraid.StartAsync();
        nas.NoIconField = old;
        var store = new ConfigStore(_configPath);
        string Config(bool on) => $$"""
            { "trueNas": { "enabled": {{(on ? "true" : "false")}}, "servers": [ { "name": "Tower", "type": "unraid", "host": "127.0.0.1", "port": {{nas.Port}}, "apiKey": "{{FakeUnraid.Key}}", "fingerprint": "{{nas.Fingerprint}}" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ { "type": "truenas", "x": 0, "y": 0, "w": 4, "h": 3, "options": { "show": "{{show}}" } } ] } ] }
            """;
        Assert.Null(store.Save(Config(true)));
        var site = new Site(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Png) });
        var monitor = new UnraidMonitor(store, NullLogger<UnraidMonitor>.Instance)
        {
            PollEvery = TimeSpan.FromMilliseconds(200), ConfigCheck = TimeSpan.FromMilliseconds(50), FirstRetry = TimeSpan.FromMilliseconds(100),
            Icons = new UnraidIcons(site),
        };
        UnraidServerStatus Tower() => monitor.Status(store.Get().TrueNas, store.Get().TrueNas.Servers[0]);
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            await Until(() => Tower() is { State: "connected", Docker.Count: 21 } && nas.Queries.Count > 3, () => JsonSerializer.Serialize(Tower()));
            Assert.Null(await monitor.Icon("0123456789abcdef", CancellationToken.None));
            Assert.Null(await monitor.Icon(null, CancellationToken.None));
            if (old)
            {
                Assert.All(Tower().Docker!, c => Assert.Null(c.Icon));
                Assert.Single(nas.Queries, q => q.Contains("iconUrl")); // refused once, then left out
                return;
            }
            Assert.Empty(site.Asked); // reading the containers downloads nothing
            var id = Tower().Docker![0].Icon;
            Assert.Equal(Png, (await monitor.Icon(id, CancellationToken.None))!.Value.Data);
            Assert.All(site.Asked, r => Assert.False(r.Headers.Contains("x-api-key"))); // the key goes to the server only
            Assert.Null(store.Save(Config(false)));
            Assert.Null(await monitor.Icon(id, CancellationToken.None)); // turned off: nothing more is served
        }
        finally { await monitor.StopAsync(CancellationToken.None); }
    }

    [Fact(DisplayName = "One odd answer does not take the containers' pictures away: only a refused query does")]
    public async Task IconsAfterAnOddAnswer()
    {
        await using var nas = await FakeUnraid.StartAsync();
        nas.OddAnswers = 1;
        var store = new ConfigStore(_configPath);
        Assert.Null(store.Save($$"""
            { "trueNas": { "enabled": true, "servers": [ { "name": "Tower", "type": "unraid", "host": "127.0.0.1", "port": {{nas.Port}}, "apiKey": "{{FakeUnraid.Key}}", "fingerprint": "{{nas.Fingerprint}}" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ { "type": "truenas", "x": 0, "y": 0, "w": 4, "h": 3, "options": { "show": "docker" } } ] } ] }
            """));
        var monitor = new UnraidMonitor(store, NullLogger<UnraidMonitor>.Instance)
        {
            PollEvery = TimeSpan.FromMilliseconds(200), ConfigCheck = TimeSpan.FromMilliseconds(50), FirstRetry = TimeSpan.FromMilliseconds(100),
        };
        UnraidServerStatus Tower() => monitor.Status(store.Get().TrueNas, store.Get().TrueNas.Servers[0]);
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            await Until(() => Tower() is { State: "connected", Docker.Count: 21 } && nas.Queries.Count > 2, () => JsonSerializer.Serialize(Tower()));
            Assert.All(Tower().Docker!, c => Assert.NotNull(c.Icon));
            Assert.All(nas.Queries, q => Assert.Contains("iconUrl", q));
        }
        finally { await monitor.StopAsync(CancellationToken.None); }
    }

    [Fact(DisplayName = "Bad values are left out, not guessed")]
    public void BadValues()
    {
        var (array, pools, disks) = UnraidReport.Storage(Json("""
            { "state": 4, "parityCheckStatus": "x", "parities": "none", "disks": [
              { "name": "disk1", "status": "DISK_OK", "temp": "*", "numErrors": -1, "size": "big", "fsSize": 1e30, "fsUsed": null, "isSpinning": "yes" },
              { "status": "DISK_OK" }, null, 5 ], "caches": [ { "name": "", "status": "DISK_OK" } ] }
            """));
        Assert.Equal((null, 1, 0, (UnraidCheck?)null), (array!.State, array.Disks, array.Parities, array.Check));
        Assert.Null(array.Size);
        Assert.Empty(pools);
        var d = disks.Single();
        Assert.Equal(new UnraidDisk("disk1", "data", null, "DISK_OK", true, null, null, null, null, null), d);
        Assert.Equal((UnraidArray?)null, UnraidReport.Storage(Json("null")).Array);
    }

    [Fact(DisplayName = "A disk with errors is in trouble even without a status; with neither, its health and its pool's are unknown")]
    public void ErrorsWithoutAStatus()
    {
        var (_, pools, disks) = UnraidReport.Storage(Json("""
            { "state": "STARTED", "disks": [ { "name": "disk1", "numErrors": 3 }, { "name": "disk2" } ],
              "caches": [ { "name": "cache", "status": "DISK_OK" }, { "name": "cache2", "numErrors": 2 },
                          { "name": "fast", "status": "DISK_OK" }, { "name": "fast2" } ] }
            """));
        Assert.Equal(new bool?[] { false, null, true, false, true, null }, disks.Select(d => d.Healthy));
        Assert.Equal(new bool?[] { false, null }, pools.Select(p => p.Healthy));
    }

    [Fact(DisplayName = "An Unraid server: no user, its own default name; a myunraid.net address is Strict mode; http:// is refused")]
    public void Settings()
    {
        var c = TrueNasConfig.Normalized(new TrueNasConfig
        {
            Servers =
            [
                new() { Type = "Unraid", Host = "192.168.1.50", Username = "root", ApiKey = "abc_DEF-123" },
                new() { Type = "unraid", Host = "192.168.1.51" },
                new() { Host = "192.168.1.52", Username = "pb" },
                new() { Type = "unraid", Host = "http://192.168.1.53" },
            ],
        });
        Assert.Equal(["Unraid", "Unraid 2", "TrueNAS"], c.Servers.Select(s => s.Name));
        Assert.Equal(["unraid", "unraid", "truenas"], c.Servers.Select(s => s.Type));
        Assert.Null(c.Servers[0].Username); // an Unraid key needs no user
        Assert.Equal("pb", c.Servers[2].Username);
        Assert.True(TrueNasConfig.IsMyUnraid("192-168-1-50.0123456789abcdef.myunraid.net"));
        Assert.True(TrueNasConfig.IsMyUnraid("192-168-1-50.0123456789abcdef.MyUnraid.net."));
        Assert.False(TrueNasConfig.IsMyUnraid("myunraid.net.example"));
        Assert.False(TrueNasConfig.IsMyUnraid(null));

        // a key saved for an Unraid server never goes to a TrueNAS server at the same address
        var stored = TrueNasConfig.Normalized(new TrueNasConfig { Servers = [new() { Name = "NAS", Type = "unraid", Host = "192.168.1.50", ApiKey = "abc", Fingerprint = new string('a', 64) }] });
        var proposed = new AgentConfig { TrueNas = new TrueNasConfig { Servers = [new() { Name = "NAS", Type = "truenas", Host = "192.168.1.50" }] } };
        Assert.False(TrueNasConfig.KeepApiKeys(proposed, stored));
        Assert.Null(TrueNasConfig.ForTest(new TrueNasServer { Name = "NAS", Type = "truenas", Host = "192.168.1.50" }, stored)!.ApiKey);
        Assert.Equal("abc", TrueNasConfig.ForTest(new TrueNasServer { Name = "NAS", Type = "unraid", Host = "192.168.1.50" }, stored)!.ApiKey);
    }

    [Fact(DisplayName = "Each reader reads its own type; Docker shows for Unraid only, a TrueNAS server's Docker is its overview")]
    public void WhatIsShown()
    {
        AgentConfig Config(params string[] widgets) => JsonSerializer.Deserialize<AgentConfig>($$"""
            { "trueNas": { "enabled": true, "servers": [ { "name": "Main", "host": "192.168.1.85" }, { "name": "Tower", "type": "unraid", "host": "192.168.1.86" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ {{string.Join(",", widgets)}} ] } ] }
            """, ConfigStore.ReadOpts)!;
        var c = Config("""{ "type": "truenas", "options": { "server": "tower", "show": "docker" } }""", """{ "type": "truenas", "options": { "server": "Tower", "show": "pools" } }""",
            """{ "type": "truenas", "options": { "show": "docker" } }""");
        var unraid = TrueNasMonitor.Shown(c, TrueNasConfig.UnraidType);
        Assert.Equal(["Tower"], unraid.Keys);
        Assert.Equal(TrueNasMonitor.Views.Docker | TrueNasMonitor.Views.Pools, unraid["Tower"].Views);
        var truenas = TrueNasMonitor.Shown(c);
        Assert.Equal(["Main"], truenas.Keys);
        Assert.Equal(TrueNasMonitor.Views.Overview, truenas["Main"].Views);
    }

    [Fact(DisplayName = "Test: a myunraid.net address is answered without a connection; an address off the local network is refused")]
    public async Task TestWithoutAConnection()
    {
        var strict = await TrueNasMonitor.TestTypedAsync(new TrueNasServer { Type = "unraid", Host = "192-168-1-50.0123456789abcdef.myunraid.net", ApiKey = "k" },
            new TrueNasConfig(), CancellationToken.None);
        Assert.Equal("strict", strict.ErrorKind);
        Assert.Equal("notLocal", (await TrueNasMonitor.TestTypedAsync(new TrueNasServer { Type = "unraid", Host = "8.8.8.8", ApiKey = "k" }, new TrueNasConfig(), CancellationToken.None)).ErrorKind);
        var r = await UnraidMonitor.TestAsync(new TrueNasServer { Type = "unraid", Host = "tower.example", Port = 1, ApiKey = "k" }, CancellationToken.None,
            (_, _) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") }));
        Assert.Equal("notLocal", r.ErrorKind);
    }

    [Fact(DisplayName = "The first Test only reads the certificate; the next sends the key to that certificate only; another one is refused before it")]
    public async Task TestPinsThenReads()
    {
        await using var nas = await FakeUnraid.StartAsync();
        var server = new TrueNasServer { Type = "unraid", Host = "127.0.0.1", Port = nas.Port, ApiKey = FakeUnraid.Key };
        var first = await TrueNasMonitor.TestTypedAsync(server, new TrueNasConfig(), CancellationToken.None);
        Assert.Equal(("unpinned", nas.Fingerprint), (first.ErrorKind, first.Fingerprint));
        Assert.Empty(nas.Queries); // a handshake only: no request, no key

        server.Fingerprint = first.Fingerprint;
        var ok = await TrueNasMonitor.TestTypedAsync(server, new TrueNasConfig(), CancellationToken.None);
        Assert.True(ok.Ok, ok.ErrorKind);
        Assert.Equal(("Tower", "7.4.1", nas.Fingerprint), (ok.Hostname, ok.Version, ok.Fingerprint));
        Assert.Equal([FakeUnraid.Key], nas.Keys);

        var other = await UnraidMonitor.TestAsync(new TrueNasServer { Type = "unraid", Host = "127.0.0.1", Port = nas.Port, ApiKey = FakeUnraid.Key, Fingerprint = new string('b', 64) }, CancellationToken.None);
        Assert.Equal(("pinChanged", nas.Fingerprint), (other.ErrorKind, other.Fingerprint));
        Assert.Single(nas.Queries); // nothing more was sent

        Assert.Equal("auth", (await UnraidMonitor.TestAsync(new TrueNasServer { Type = "unraid", Host = "127.0.0.1", Port = nas.Port, ApiKey = "wrong", Fingerprint = nas.Fingerprint }, CancellationToken.None)).ErrorKind);
        Assert.Equal("config", (await UnraidMonitor.TestAsync(new TrueNasServer { Type = "unraid", Host = "127.0.0.1", Port = nas.Port, Fingerprint = nas.Fingerprint }, CancellationToken.None)).ErrorKind);
        nas.Forbidden = true;
        Assert.Equal("role", (await UnraidMonitor.TestAsync(new TrueNasServer { Type = "unraid", Host = "127.0.0.1", Port = nas.Port, ApiKey = FakeUnraid.Key, Fingerprint = nas.Fingerprint }, CancellationToken.None)).ErrorKind);
        nas.Forbidden = false;
        // the name and version answered but the array failed: the widget could not read this server, so Test does not pass
        nas.FailArray = true;
        Assert.Equal("notUnraid", (await UnraidMonitor.TestAsync(new TrueNasServer { Type = "unraid", Host = "127.0.0.1", Port = nas.Port, ApiKey = FakeUnraid.Key, Fingerprint = nas.Fingerprint }, CancellationToken.None)).ErrorKind);
        nas.FailArray = false;
        nas.RedirectTo = "https://192-168-1-50.0123456789abcdef.myunraid.net/graphql";
        Assert.Equal("strict", (await UnraidMonitor.TestAsync(new TrueNasServer { Type = "unraid", Host = "127.0.0.1", Port = nas.Port, ApiKey = FakeUnraid.Key, Fingerprint = nas.Fingerprint }, CancellationToken.None)).ErrorKind);
        nas.RedirectTo = "https://127.0.0.1/login";
        Assert.Equal("notUnraid", (await UnraidMonitor.TestAsync(new TrueNasServer { Type = "unraid", Host = "127.0.0.1", Port = nas.Port, ApiKey = FakeUnraid.Key, Fingerprint = nas.Fingerprint }, CancellationToken.None)).ErrorKind);
        Assert.All(nas.Requests, r => Assert.Equal("POST /graphql", r));
    }

    [Fact(DisplayName = "A server that stops in the middle of an answer is a timeout: the deadline covers the body, not only the headers; a cancel during the body stays a cancel")]
    public async Task StalledAnswer()
    {
        await using var nas = await FakeUnraid.StartAsync();
        nas.Stall = true;
        var server = new TrueNasServer { Type = "unraid", Host = "127.0.0.1", Port = nas.Port, ApiKey = FakeUnraid.Key, Fingerprint = nas.Fingerprint };
        using (var api = new UnraidApi(server, Dns.GetHostAddressesAsync, new TrueNasRpc.Trust(), TimeSpan.FromSeconds(1)))
        {
            var watch = Stopwatch.StartNew();
            var failure = await Assert.ThrowsAsync<TrueNasFailure>(() => api.QueryAsync("{ array { state } }", CancellationToken.None));
            Assert.Equal("timeout", failure.Kind);
            Assert.InRange(watch.Elapsed, TimeSpan.FromSeconds(0.9), TimeSpan.FromSeconds(10));
            Assert.True(nas.HeadersSent.IsCompleted); // the answer had begun: the headers were out, then nothing
        }

        // the caller cancels once the headers are out, with the deadline minutes away: the body's read ends as a cancel
        nas.ResetHeadersSent();
        using var slow = new UnraidApi(server, Dns.GetHostAddressesAsync, new TrueNasRpc.Trust(), TimeSpan.FromMinutes(5));
        using var cancel = new CancellationTokenSource();
        var query = slow.QueryAsync("{ array { state } }", cancel.Token);
        await nas.HeadersSent.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(500); // time for the headers to reach the client, which then waits on the body
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => query);
    }

    [Fact(DisplayName = "A server is read only while a widget shows it, only for its views' parts; the phone gets no address, key or pin")]
    public async Task ReadsOnlyWhileShown()
    {
        await using var nas = await FakeUnraid.StartAsync();
        var store = new ConfigStore(_configPath);
        string Config(params string[] shows) => $$"""
            { "trueNas": { "enabled": true, "servers": [
                { "name": "NAS", "host": "192.168.1.85", "username": "pb", "apiKey": "1-key", "fingerprint": "{{new string('c', 64)}}" },
                { "name": "Tower", "type": "unraid", "host": "127.0.0.1", "port": {{nas.Port}}, "apiKey": "{{FakeUnraid.Key}}", "fingerprint": "{{nas.Fingerprint}}" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ {{string.Join(",", shows.Select((s, i) => s == "clock"
                  ? $$"""{ "type": "clock", "x": {{i * 4}}, "y": 0, "w": 4, "h": 3 }"""
                  : $$"""{ "type": "truenas", "x": {{i * 4}}, "y": 0, "w": 4, "h": 3, "options": { "server": "Tower", "show": "{{s}}" } }"""))}} ] } ] }
            """;
        Assert.Null(store.Save(Config("clock")));
        var truenas = new TrueNasMonitor(store, NullLogger<TrueNasMonitor>.Instance);
        var monitor = new UnraidMonitor(store, NullLogger<UnraidMonitor>.Instance)
        {
            PollEvery = TimeSpan.FromMilliseconds(200), ConfigCheck = TimeSpan.FromMilliseconds(50), FirstRetry = TimeSpan.FromMilliseconds(100),
        };
        UnraidServerStatus Tower() => monitor.Status(store.Get().TrueNas, store.Get().TrueNas.Servers[1]);
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            await Task.Delay(400);
            Assert.Empty(nas.Queries); // no widget: nothing is asked
            Assert.Equal("off", Tower().State);

            // the pools: the server and the storage, nothing else
            Assert.Null(store.Save(Config("pools")));
            await Until(() => Tower() is { State: "connected", Pools.Count: 2 }, () => JsonSerializer.Serialize(Tower()));
            Assert.All(nas.Queries, q => Assert.Equal(UnraidReport.Query(TrueNasMonitor.Views.Pools), q));
            Assert.Equal(("Tower", 0), (Tower().Info!.Hostname, Tower().Array!.Disks));
            Assert.Null(Tower().Notices);
            Assert.Null(Tower().Docker);

            // an overview and the containers: their parts come in
            Assert.Null(store.Save(Config("overview", "docker")));
            await Until(() => Tower() is { Notices: not null, Docker.Count: 21 });
            Assert.Contains(nas.Queries, q => q.Contains("notifications") && q.Contains("docker"));

            var phone = JsonSerializer.Serialize(new { enabled = true, servers = TrueNasMonitor.Snapshot(store.Get().TrueNas, truenas, monitor) }, JsonSerializerOptions.Web);
            Assert.Contains("\"type\":\"truenas\"", phone);
            Assert.Contains("\"type\":\"unraid\"", phone);
            Assert.Contains("\"upSec\":172800", phone); // how long each container has been up, as Docker counted it
            Assert.True(phone.IndexOf("\"name\":\"NAS\"", StringComparison.Ordinal) < phone.IndexOf("\"name\":\"Tower\"", StringComparison.Ordinal)); // the settings' order
            Assert.Contains("\"docker\":[", phone);
            foreach (var secret in new[] { "127.0.0.1", "192.168.1.85", FakeUnraid.Key, "1-key", nas.Fingerprint, new string('c', 64), "\"pb\"" })
                Assert.DoesNotContain(secret, phone);
            Assert.All(nas.Requests, r => Assert.Equal("POST /graphql", r));
            Assert.DoesNotContain(nas.Queries, q => q.Contains("mutation"));

            // Docker fails (its service is off): the rest still shows; the notifications fail and take the answer with
            // them: asked again without them
            nas.FailDocker = nas.FailNotifications = true;
            var before = nas.Queries.Count;
            await Until(() => Tower() is { State: "connected", Docker: null, Notices: null, Pools.Count: 2 } && nas.Queries.Count > before + 1);
            Assert.Contains(nas.Queries.Skip(before), q => !q.Contains("notifications"));
            // the phone is told which parts did not answer and why, so it names the role only when it is the cause
            static string Why(UnraidServerStatus s) => string.Join(" ", (s.Unanswered ?? new Dictionary<string, string>()).OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}"));
            Assert.Equal("docker=other notifications=other", Why(Tower()));
            nas.FailDocker = false;
            nas.NotificationsCode = "FORBIDDEN";
            await Until(() => Why(Tower()) == "notifications=role", () => Why(Tower()));
            nas.FailNotifications = false;
            await Until(() => Tower() is { Unanswered: null, Notices: not null, Docker.Count: 21 });

            // the widgets go away: nothing more is asked
            Assert.Null(store.Save(Config("clock")));
            await Until(() => Tower().State == "off");
            await Task.Delay(300);
            var count = nas.Queries.Count;
            await Task.Delay(500);
            Assert.Equal(count, nas.Queries.Count);
        }
        finally { await monitor.StopAsync(CancellationToken.None); }
    }

    [Fact(DisplayName = "A wrong key shows as auth and a changed certificate as pinChanged, the key not sent to it; Strict mode says so")]
    public async Task ErrorsOnTheWidget()
    {
        await using var nas = await FakeUnraid.StartAsync();
        var store = new ConfigStore(_configPath);
        string Config(string host, string key, string pin) => $$"""
            { "trueNas": { "enabled": true, "servers": [ { "name": "Tower", "type": "unraid", "host": "{{host}}", "port": {{nas.Port}}, "apiKey": "{{key}}", "fingerprint": "{{pin}}" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ { "type": "truenas", "x": 0, "y": 0, "w": 4, "h": 3, "options": { "show": "disks" } } ] } ] }
            """;
        Assert.Null(store.Save(Config("127.0.0.1", "wrong", nas.Fingerprint)));
        var monitor = new UnraidMonitor(store, NullLogger<UnraidMonitor>.Instance)
        {
            PollEvery = TimeSpan.FromMilliseconds(200), ConfigCheck = TimeSpan.FromMilliseconds(50), FirstRetry = TimeSpan.FromMilliseconds(100),
        };
        UnraidServerStatus Tower() => monitor.Status(store.Get().TrueNas, store.Get().TrueNas.Servers[0]);
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            await Until(() => Tower() is { State: "error", ErrorKind: "auth" });
            var asked = nas.Queries.Count;
            await Task.Delay(500);
            Assert.Equal(asked, nas.Queries.Count); // a refused key waits long before it is tried again

            Assert.Null(store.Save(Config("127.0.0.1", FakeUnraid.Key, new string('e', 64))));
            await Until(() => Tower() is { State: "error", ErrorKind: "pinChanged" });
            Assert.DoesNotContain(FakeUnraid.Key, nas.Keys); // the key never went to the other certificate

            Assert.Null(store.Save(Config("192-168-1-50.0123456789abcdef.myunraid.net", FakeUnraid.Key, nas.Fingerprint)));
            await Until(() => Tower() is { State: "error", ErrorKind: "strict" });
            Assert.DoesNotContain(FakeUnraid.Key, nas.Keys);
        }
        finally { await monitor.StopAsync(CancellationToken.None); }
    }

    [Fact(DisplayName = "The key of an Unraid server never reaches the settings page or the phone's settings")]
    public void KeyIsWriteOnly()
    {
        var store = new ConfigStore(_configPath);
        Assert.Null(store.Save("""{ "trueNas": { "enabled": true, "servers": [ { "name": "Tower", "type": "unraid", "host": "192.168.1.50", "apiKey": "unraid-secret-key" } ] } }"""));
        Assert.Equal("unraid-secret-key", store.Get().TrueNas.Servers.Single().ApiKey);
        Assert.DoesNotContain("unraid-secret-key", JsonSerializer.Serialize(store.Get().ToPublic()));
        var page = JsonNode.Parse(JsonSerializer.Serialize(store.Get(), ConfigStore.WriteOpts))!.AsObject();
        TrueNasConfig.Redact(page);
        Assert.DoesNotContain("unraid-secret-key", page.ToJsonString());
        Assert.True(page["trueNas"]!["servers"]![0]!["apiKeySet"]!.GetValue<bool>());
    }

    private static async Task Until(Func<bool> condition, Func<string>? why = null)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(50);
        Assert.True(condition(), why?.Invoke());
    }

    /// <summary>
    /// An Unraid API on loopback: HTTPS with a self-signed certificate, GraphQL on POST /graphql, answering each part of a
    /// query from the recorded fixture. It keeps every request, query and key it gets.
    /// </summary>
    private sealed class FakeUnraid : IAsyncDisposable
    {
        public const string Key = "phonebox-test-key-0123456789";
        private WebApplication _app = null!;
        private readonly ConcurrentQueue<string> _requests = new(), _queries = new(), _keys = new();
        public int Port { get; private set; }
        public string Fingerprint { get; private set; } = "";
        public List<string> Requests => [.. _requests];
        public List<string> Queries => [.. _queries];
        public List<string> Keys => [.. _keys];
        public volatile bool Forbidden, FailDocker, FailNotifications, FailArray, Stall, NoIconField;
        /// <summary>How many of the next answers are an empty object: neither data nor errors.</summary>
        public int OddAnswers;
        public volatile string NotificationsCode = "INTERNAL_SERVER_ERROR";
        private volatile TaskCompletionSource _headersSent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Done once a stalled answer's headers and first bytes are out.</summary>
        public Task HeadersSent => _headersSent.Task;
        public void ResetHeadersSent() => _headersSent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public volatile string? RedirectTo;

        public static async Task<FakeUnraid> StartAsync()
        {
            var nas = new FakeUnraid();
            var cert = Certificate();
            nas.Fingerprint = Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())).ToLowerInvariant();
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, l => l.UseHttps(cert)));
            nas._app = builder.Build();
            nas._app.Run(nas.ServeAsync);
            await nas._app.StartAsync();
            nas.Port = new Uri(nas._app.Urls.First()).Port;
            return nas;
        }

        private async Task ServeAsync(HttpContext ctx)
        {
            _requests.Enqueue($"{ctx.Request.Method} {ctx.Request.Path}");
            _keys.Enqueue(ctx.Request.Headers["x-api-key"].ToString());
            if (RedirectTo is { } to) { ctx.Response.StatusCode = 302; ctx.Response.Headers.Location = to; return; }
            if (Stall)
            {
                // the headers and the start of an answer, then nothing until the client goes
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("{\"data\":{");
                await ctx.Response.Body.FlushAsync();
                _headersSent.TrySetResult();
                try { await Task.Delay(Timeout.Infinite, ctx.RequestAborted); } catch (OperationCanceledException) { }
                return;
            }
            var query = JsonNode.Parse(await new StreamReader(ctx.Request.Body).ReadToEndAsync())!["query"]!.GetValue<string>();
            _queries.Enqueue(query);
            var recorded = Fixture()["recorded"]!;
            JsonObject answer;
            if (ctx.Request.Headers["x-api-key"] != Key)
                answer = Error("API key validation failed", "UNAUTHENTICATED", "info", data: false);
            else if (Interlocked.Decrement(ref OddAnswers) >= 0)
                answer = [];
            else if (NoIconField && query.Contains("iconUrl"))
            {
                ctx.Response.StatusCode = 400;
                answer = new JsonObject { ["errors"] = new JsonArray(new JsonObject { ["message"] = "Cannot query field", ["extensions"] = new JsonObject { ["code"] = "GRAPHQL_VALIDATION_FAILED" } }) };
            }
            else if (Forbidden)
                answer = Error("Forbidden resource", "FORBIDDEN", "array", data: false);
            else if (FailNotifications && query.Contains("notifications {"))
                answer = Error("Notifications failed", NotificationsCode, "notifications", data: false);
            else
            {
                var data = new JsonObject();
                foreach (var part in new[] { "info", "array", "notifications", "docker" })
                    if (query.Contains(part + " {")) data[part] = recorded[part]!["data"]![part]!.DeepClone();
                if (query.Contains("iconUrl"))
                    foreach (var c in data["docker"]!["containers"]!.AsArray()) c!["iconUrl"] = "https://icons.example.com" + c["names"]![0]!.GetValue<string>() + ".png";
                answer = new JsonObject { ["data"] = data };
                if (FailArray && data.ContainsKey("array"))
                {
                    data["array"] = null;
                    answer["errors"] = new JsonArray(new JsonObject { ["message"] = "array failed", ["path"] = new JsonArray("array"), ["extensions"] = new JsonObject { ["code"] = "INTERNAL_SERVER_ERROR" } });
                }
                if (FailDocker && data.ContainsKey("docker"))
                {
                    data["docker"] = null;
                    answer["errors"] = new JsonArray(new JsonObject { ["message"] = "connect ENOENT /var/run/docker.sock", ["path"] = new JsonArray("docker", "containers"), ["extensions"] = new JsonObject { ["code"] = "INTERNAL_SERVER_ERROR" } });
                }
            }
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync(answer.ToJsonString());
        }

        private static JsonObject Error(string message, string code, string path, bool data) => new()
        {
            ["errors"] = new JsonArray(new JsonObject { ["message"] = message, ["path"] = new JsonArray(path), ["extensions"] = new JsonObject { ["code"] = code } }),
            ["data"] = data ? new JsonObject() : null,
        };

        private static X509Certificate2 Certificate()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var req = new CertificateRequest("CN=Tower.local, O=Self-signed, OU=Unraid", key, HashAlgorithmName.SHA256);
            req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
            using var made = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
            // Windows' TLS wants the key in the user's store, not an ephemeral one (as in BambuCameraTests)
            return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
        }

        public async ValueTask DisposeAsync() => await _app.DisposeAsync();
    }
}
