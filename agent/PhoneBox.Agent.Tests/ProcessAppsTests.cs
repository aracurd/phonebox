using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

public sealed class ProcessAppsTests
{
    private const string Chrome = "/Applications/Google Chrome.app/Contents";
    private const string Framework = Chrome + "/Frameworks/Google Chrome Framework.framework/Versions/130.0/Helpers";

    [Theory]
    [InlineData(Chrome + "/MacOS/Google Chrome", "Google Chrome")]
    [InlineData(Framework + "/Google Chrome Helper (Renderer).app/Contents/MacOS/Google Chrome Helper (Renderer)", "Google Chrome")]
    [InlineData(Framework + "/Google Chrome Helper.app/Contents/MacOS/Google Chrome Helper", "Google Chrome")]
    [InlineData("/System/Applications/Safari.app/Contents/MacOS/Safari", "Safari")]
    [InlineData("/Users/me/Applications/My Tool.APP/Contents/MacOS/tool", "My Tool")]
    [InlineData("/usr/sbin/cfprefsd", null)]
    [InlineData("/opt/homebrew/bin/node", null)]
    [InlineData("/Volumes/x/.app/tool", null)] // ".app" alone is not a bundle name
    [InlineData("", null)]
    [InlineData(null, null)]
    public void MacOsAppIsTheOutermostBundle(string? path, string? expected) =>
        Assert.Equal(expected, ProcessApps.MacApp(path));

    [Theory]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", "Google Chrome", "Google Chrome")]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", null, "Google")]
    [InlineData(@"C:\Program Files (x86)\Steam\steam.exe", " ", "Steam")]
    [InlineData(@"C:\Program Files\Steam\steamwebhelper.exe", "", "Steam")]
    [InlineData(@"C:\Users\me\AppData\Local\Discord\app-1.0.9\Discord.exe", null, "app-1.0.9")]
    [InlineData(@"C:\Users\me\AppData\Local\Discord\app-1.0.9\Discord.exe", "Discord", "Discord")]
    [InlineData(@"D:\Tools\Obs\bin\64bit\obs64.exe", null, "64bit")]
    [InlineData(@"C:\Windows\System32\svchost.exe", "Microsoft® Windows® Operating System", null)]
    [InlineData(@"C:\Windows\explorer.exe", "Microsoft® Windows® Operating System", null)]
    [InlineData(@"C:\tool.exe", null, null)]
    // Store apps: the package name up to the first '_', never the WindowsApps folder that holds every package
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.YourPhone_1.24102.106.0_x64__8wekyb3d8bbwe\PhoneExperienceHost.exe", null, "Microsoft.YourPhone")]
    [InlineData(@"C:\Program Files\WindowsApps\OpenAI.Codex_26.1.0.0_x64__2p2nqsd0c76g0\app\resources\codex.exe", "", "OpenAI.Codex")]
    [InlineData(@"C:\Program Files\WindowsApps\NoVersion\app.exe", null, "NoVersion")]
    [InlineData(@"C:\Program Files\WindowsApps\stray.exe", null, null)]
    // inbox apps all report the OS's product name: that name is no app, so each keeps its own package
    [InlineData(@"C:\Program Files\WindowsApps\MicrosoftWindows.Client.WebExperience_524.34401.20.0_x64__cw5n1h2txyewy\Dashboard\WidgetBoard.exe",
        "Microsoft® Windows® Operating System", "MicrosoftWindows.Client.WebExperience")]
    [InlineData(@"C:\Program Files\WindowsApps\MicrosoftWindows.CrossDevice_1.25.0.0_x64__cw5n1h2txyewy\CrossDeviceResume.exe",
        "Microsoft Windows Operating System", "MicrosoftWindows.CrossDevice")]
    [InlineData(@"D:\Tools\Probe\probe.exe", "Microsoft® Windows® Operating System", "Probe")]
    // shared components and a program directly in Program Files: no folder names an app
    [InlineData(@"C:\Program Files\Common Files\microsoft shared\ClickToRun\OfficeClickToRun.exe", null, null)]
    [InlineData(@"C:\Program Files (x86)\Common Files\Adobe\ARM\1.0\AdobeARM.exe", null, null)]
    [InlineData(@"C:\Program Files\tool.exe", null, null)]
    [InlineData(@"C:\Program Files (x86)\tool.exe", null, null)]
    public void WindowsAppIsTheProductNameOrTheProgramFolder(string path, string? product, string? expected) =>
        Assert.Equal(expected, ProcessApps.WindowsApp(path, product));

    [Theory]
    [InlineData("Microsoft® Windows® Operating System", true)]
    [InlineData("Microsoft Windows Operating System", true)]
    [InlineData("Microsoft (R) Windows (R) Operating System", true)]
    [InlineData("Google Chrome", false)]
    [InlineData("Microsoft Edge WebView2", false)]
    public void TheOperatingSystemsProductNameIsNoApp(string product, bool os) =>
        Assert.Equal(os, ProcessApps.IsOsProduct(product));

    [Fact]
    public void AnAppRowTakesTheIconOfItsMainProgramNotOfTheFirstHelperSeen()
    {
        const string Steam = @"C:\Program Files (x86)\Steam";
        // the program named like the app wins over a helper, whichever came first and whatever its length
        Assert.True(ProcessApps.BetterIconPath("Steam", Steam + @"\bin\cef\cef.win7x64\steamwebhelper.exe", Steam + @"\steam.exe"));
        Assert.False(ProcessApps.BetterIconPath("Steam", Steam + @"\steam.exe", Steam + @"\x.exe"));
        // one word of the app's name counts too: chrome.exe for Google Chrome
        Assert.True(ProcessApps.BetterIconPath("Google Chrome", @"C:\G\Chrome\Application\a.exe", @"C:\G\Chrome\Application\chrome.exe"));
        Assert.True(ProcessApps.BetterIconPath("Google Chrome", Framework + "/Google Chrome Helper.app/Contents/MacOS/Google Chrome Helper",
            Chrome + "/MacOS/Google Chrome"));
        // no program named like the app: the shorter path
        Assert.True(ProcessApps.BetterIconPath("Microsoft.YourPhone", @"C:\P\WindowsApps\Y_1\sub\helper.exe", @"C:\P\WindowsApps\Y_1\host.exe"));
        Assert.False(ProcessApps.BetterIconPath("Microsoft.YourPhone", @"C:\P\WindowsApps\Y_1\host.exe", @"C:\P\WindowsApps\Y_1\sub\helper.exe"));
        Assert.True(ProcessApps.BetterIconPath("Anything", null, "/x"));
    }

    [Fact]
    public void AppNameReadsThePathTheWayItsPlatformWritesIt()
    {
        Assert.Equal("Google Chrome", ProcessApps.AppName(Chrome + "/MacOS/Google Chrome", null));
        Assert.Equal("Steam", ProcessApps.AppName(@"C:\Program Files (x86)\Steam\steam.exe", null));
        Assert.Null(ProcessApps.AppName(null, "Anything"));
        Assert.Null(ProcessApps.AppName("/usr/bin/ssh", "Anything")); // Linux and other plain paths: no app
    }

    [Fact]
    public void AMockedListOfHelpersFoldsIntoOneRowPerApp()
    {
        (string Name, string? Path)[] processes =
        [
            ("Google Chrome", Chrome + "/MacOS/Google Chrome"),
            ("Google Chrome Helper (Renderer)", Framework + "/Google Chrome Helper (Renderer).app/Contents/MacOS/Google Chrome Helper (Renderer)"),
            ("Google Chrome Helper (Renderer)", Framework + "/Google Chrome Helper (Renderer).app/Contents/MacOS/Google Chrome Helper (Renderer)"),
            ("Google Chrome Helper (GPU)", Framework + "/Google Chrome Helper (GPU).app/Contents/MacOS/Google Chrome Helper (GPU)"),
            ("Slack", "/Applications/Slack.app/Contents/MacOS/Slack"),
            ("kernel_task", null),
            ("ssh", "/usr/bin/ssh"),
        ];
        var rows = processes.GroupBy(p => ProcessApps.AppName(p.Path, null) ?? p.Name)
            .ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(new Dictionary<string, int> { ["Google Chrome"] = 4, ["Slack"] = 1, ["kernel_task"] = 1, ["ssh"] = 1 }, rows);
    }

    [Fact]
    public void AnAppRowNameCannotBeTakenForAProcessName()
    {
        Assert.True(ProcessApps.IsApp(ProcessApps.Prefix + "Google Chrome"));
        Assert.False(ProcessApps.IsApp("Google Chrome"));
    }

    private static ProcessMonitor NewMonitor() =>
        new(NullLogger<ProcessMonitor>.Instance, new SessionMonitor(NullLogger<SessionMonitor>.Instance));

    [Fact]
    public void ProcessListByAppCoversTheSameProcessesAsTheListByName()
    {
        var mon = NewMonitor();
        mon.Snapshot(byApp: true); // the first ask turns the per-app sampling on
        mon.Sample();
        mon.Sample();
        var byName = mon.Snapshot();
        var byApp = mon.Snapshot(byApp: true);
        Assert.NotEmpty(byApp);
        Assert.Equal(byName.Sum(g => g.Count), byApp.Sum(g => g.Count));
        Assert.All(byApp, g => Assert.True(g.Count > 0 && (ProcessApps.IsApp(g.Name) || byName.Any(n => n.Name.Equals(g.Name, StringComparison.OrdinalIgnoreCase)))));
        if (OperatingSystem.IsLinux()) Assert.DoesNotContain(byApp, g => ProcessApps.IsApp(g.Name)); // unchanged at first
    }

    [Fact]
    public void AnAppRowListsItsProcessesWithTheirNamesAndCannotBeEndedAsAWhole()
    {
        var mon = NewMonitor();
        Assert.Equal("an app's processes are ended one at a time", mon.Kill(ProcessApps.Prefix + "Google Chrome").Error);
        mon.Snapshot(byApp: true);
        mon.Sample();
        mon.Sample();
        var row = mon.Snapshot(byApp: true).FirstOrDefault(g => ProcessApps.IsApp(g.Name));
        if (row is null) return; // Linux, or a machine without a running app
        var detail = mon.Detail(row.Name);
        Assert.Equal(row.Title, detail.Title);
        Assert.All(detail.Instances, i => Assert.False(string.IsNullOrEmpty(i.Name)));
    }

    [Fact]
    public void TheProcessNameIsSentOnlyForAnAppRow()
    {
        var plain = new ProcInstance(1, 0, 0, null, null, null, null, false);
        var inApp = plain with { Name = "Code Helper" };
        Assert.DoesNotContain("name", JsonSerializer.Serialize(plain, JsonSerializerOptions.Web));
        Assert.Contains("\"name\":\"Code Helper\"", JsonSerializer.Serialize(inApp, JsonSerializerOptions.Web));
    }
}
