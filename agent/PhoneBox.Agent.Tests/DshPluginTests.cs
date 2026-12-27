using System.Diagnostics;
using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

public sealed class DshPluginTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "phonebox-dsh-plugin-" + Guid.NewGuid().ToString("N"));

    public DshPluginTests() => Directory.CreateDirectory(_dir);

    public void Dispose() { try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch (IOException) { } }

    private static string ProfileJson(bool installed)
    {
        var dependency = installed ? "\"dsh-phonebox-bridge\":\"link:D:/phonebox/dsh-plugin\"" : "";
        var bundles = installed ? "\"dsh-phonebox-bridge\"" : "";
        return "{\"name\":\"dsh-profile-work\",\"dependencies\":{" + dependency + "},\"dsh\":{\"profile\":{\"bundles\":[" + bundles + "]}}}";
    }

    private string WriteProfile(string home, string name, bool installed = false)
    {
        var dir = Path.Combine(home, "profiles", name);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "package.json"), ProfileJson(installed));
        return dir;
    }

    [Fact]
    public void HomeFollowsSettingThenEnvironmentThenUserProfile()
    {
        Assert.Equal(@"C:\custom", DshPlugin.ResolveHome(@"C:\custom", @"C:\env", @"C:\Users\me"));
        Assert.Equal(@"C:\env", DshPlugin.ResolveHome(null, @"C:\env", @"C:\Users\me"));
        Assert.Equal(Path.Combine(@"C:\Users\me", ".dsh"), DshPlugin.ResolveHome("  ", "", @"C:\Users\me"));
        Assert.Equal(Path.Combine(@"C:\Users\me", "dsh-home"), DshPlugin.ResolveHome("~/dsh-home", null, @"C:\Users\me"));
    }

    [Fact]
    public void DesktopProfileIsManagedByDesktopCliAndOtherProfilesPreferNpmCli()
    {
        var home = Path.Combine(_dir, "home");
        var desktop = WriteProfile(home, "desktop");
        var web = WriteProfile(home, "web", installed: true);
        Directory.CreateDirectory(Path.Combine(home, "profiles", "empty"));
        Directory.CreateDirectory(Path.Combine(home, "profiles", ".hidden"));
        Directory.CreateDirectory(Path.Combine(home, "profiles", "node_modules"));
        File.WriteAllText(Path.Combine(home, "profiles", ".hidden", "package.json"), ProfileJson(false));

        var targets = DshPlugin.DiscoverTargets(home, @"C:\DSH\dsh.cmd", "/usr/local/bin/dsh");

        Assert.Equal(["desktop", "web"], targets.Select(t => t.Profile));
        Assert.Equal(("desktop", "C:\\DSH\\dsh.cmd", "desktop", false), (targets[0].Kind, targets[0].Cli, targets[0].Profile, targets[0].Installed));
        Assert.Equal(("web", "/usr/local/bin/dsh", "cli", true, web), (targets[1].Profile, targets[1].Cli, targets[1].Kind, targets[1].Installed, targets[1].Dir));
        Assert.Equal(desktop, targets[0].Dir);
    }

    [Fact]
    public void WithoutNpmCliOtherProfilesUseDesktopCliAndWithoutDesktopCliDesktopIsSkipped()
    {
        var home = Path.Combine(_dir, "home");
        WriteProfile(home, "desktop");
        WriteProfile(home, "web", installed: true);

        var fallback = DshPlugin.DiscoverTargets(home, @"C:\DSH\dsh.cmd", null);
        Assert.Equal(["desktop", "web"], fallback.Select(t => t.Profile));
        Assert.All(fallback, t => Assert.Equal("desktop", t.Kind));
        Assert.All(fallback, t => Assert.Equal(@"C:\DSH\dsh.cmd", t.Cli));

        var npmOnly = DshPlugin.DiscoverTargets(home, null, "/usr/local/bin/dsh");
        var only = Assert.Single(npmOnly);
        Assert.Equal("web", only.Profile);
        Assert.Equal("cli", only.Kind);

        Assert.Empty(DshPlugin.DiscoverTargets(home, null, null));
        Assert.Empty(DshPlugin.DiscoverTargets(Path.Combine(_dir, "missing"), @"C:\DSH\dsh.cmd", "/usr/local/bin/dsh"));
    }

    [Fact]
    public void InstalledNeedsBothDependencyAndBundleSelection()
    {
        var dir = WriteProfile(Path.Combine(_dir, "home"), "work", installed: true);
        Assert.True(DshPlugin.Installed(dir));

        var onlyDep = Path.Combine(_dir, "only-dep");
        Directory.CreateDirectory(onlyDep);
        File.WriteAllText(Path.Combine(onlyDep, "package.json"), "{\"dependencies\":{\"dsh-phonebox-bridge\":\"link:x\"},\"dsh\":{\"profile\":{\"bundles\":[]}}}");
        Assert.False(DshPlugin.Installed(onlyDep));

        var onlyBundle = Path.Combine(_dir, "only-bundle");
        Directory.CreateDirectory(onlyBundle);
        File.WriteAllText(Path.Combine(onlyBundle, "package.json"), "{\"dependencies\":{},\"dsh\":{\"profile\":{\"bundles\":[\"dsh-phonebox-bridge\"]}}}");
        Assert.False(DshPlugin.Installed(onlyBundle));

        var malformed = Path.Combine(_dir, "malformed");
        Directory.CreateDirectory(malformed);
        File.WriteAllText(Path.Combine(malformed, "package.json"), "{not json");
        Assert.False(DshPlugin.Installed(malformed));
        Assert.False(DshPlugin.Installed(Path.Combine(_dir, "absent")));
    }

    [Fact]
    public void BundleSpecIsALinkToTheForwardSlashDirectory()
    {
        var dir = Path.Combine(_dir, "PhoneBox", "dsh-plugin");
        var spec = DshPlugin.BundleSpec(dir);
        Assert.StartsWith("link:", spec);
        Assert.DoesNotContain('\\', spec);
        Assert.EndsWith("/PhoneBox/dsh-plugin", spec);
        Assert.Equal("link:/home/u/data\\archive/PhoneBox/dsh-plugin",
            DshPlugin.LinkSpecFor("/home/u/data\\archive/PhoneBox/dsh-plugin", '/'));
        Assert.Equal("link:C:/Users/me/PhoneBox/dsh-plugin",
            DshPlugin.LinkSpecFor(@"C:\Users\me\PhoneBox\dsh-plugin", '\\'));
    }

    [Fact]
    public void DshFilesArePreparedOnlyForAnEnabledSwitchOrAnExistingBundleFolder()
    {
        var bundle = Path.Combine(_dir, "not-yet-installed");
        Assert.False(DshPlugin.ShouldEnsureFiles(false, bundle));
        Assert.True(DshPlugin.ShouldEnsureFiles(true, bundle));
        Directory.CreateDirectory(bundle);
        Assert.True(DshPlugin.ShouldEnsureFiles(false, bundle));
    }

    [Fact]
    public void ExtractBundleWritesTheEmbeddedPluginFiles()
    {
        var dir = Path.Combine(_dir, "extracted");
        DshPlugin.ExtractBundle(dir);

        foreach (var file in new[] { "package.json", "index.js", "cordis.patch.yml", "icon.svg", "locale/en.json", "locale/zh.json", "docs/DETAIL.md" })
            Assert.True(File.Exists(Path.Combine(dir, file)), "missing embedded plugin file " + file);
        Assert.Contains("\"name\": \"dsh-phonebox-bridge\"", File.ReadAllText(Path.Combine(dir, "package.json")));
        Assert.True(new FileInfo(Path.Combine(dir, "index.js")).Length > 1000);

        // A second install after a PhoneBox update replaces the files instead of failing.
        DshPlugin.ExtractBundle(dir);
        Assert.True(File.Exists(Path.Combine(dir, "package.json")));
        Assert.Empty(Directory.EnumerateFiles(dir, "*.tmp", SearchOption.AllDirectories));
    }

    private sealed class FailingReadStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("simulated failed read");
        public override int Read(Span<byte> buffer) => throw new IOException("simulated failed read");
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void FailedAtomicCopyLeavesTheExistingFileIntact()
    {
        var dir = Path.Combine(_dir, "atomic");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "index.js");
        File.WriteAllText(path, "old bundle");

        using var source = new FailingReadStream();
        Assert.Throws<IOException>(() => DshPlugin.WriteFileAtomically(path, source));

        Assert.Equal("old bundle", File.ReadAllText(path));
        Assert.Empty(Directory.EnumerateFiles(dir, "*.tmp"));
    }

    [Fact]
    public void ProfileNamesWithCmdMetacharactersAreNotInstallTargets()
    {
        var home = Path.Combine(_dir, "home");
        WriteProfile(home, "web");
        WriteProfile(home, "x&calc");
        WriteProfile(home, "x y");
        WriteProfile(home, "x%PATH%");
        WriteProfile(home, "web_2-test.ok");

        var names = DshPlugin.DiscoverTargets(home, @"C:\DSH\dsh.cmd", "/usr/local/bin/dsh")
            .Select(t => t.Profile).ToArray();

        Assert.Equal(["web", "web_2-test.ok"], names);
        Assert.False(DshPlugin.IsSafeProfileName("x&calc"));
        Assert.False(DshPlugin.IsSafeProfileName("x y"));
        Assert.True(DshPlugin.IsSafeProfileName("web_2-test.ok"));
    }

    [Fact]
    public void UncHomesAndLaunchPathsAreRejected()
    {
        Assert.True(DshSourceDiscovery.IsUncPath(@"\\server\share\dsh"));
        Assert.True(DshSourceDiscovery.IsUncPath("//server/share/dsh"));
        Assert.DoesNotContain(DshSourceDiscovery.Homes(@"\\server\share\home"),
            h => h.Contains("server", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(DshPlugin.DiscoverTargets(@"\\server\share\home", @"C:\DSH\dsh.cmd", "/usr/local/bin/dsh"));
        if (OperatingSystem.IsWindows())
        {
            Assert.False(DshPlugin.IsSafeLaunchPath(@"C:\Users\A&B\dsh.cmd"));
            Assert.False(DshPlugin.IsSafeLaunchPath(@"C:\Users\A^B\dsh.cmd"));
            Assert.False(DshPlugin.IsSafeLaunchPath(@"C:\Users\A%B\dsh.cmd"));
            Assert.False(DshPlugin.IsSafeLaunchPath(@"C:\foo(bar)\dsh.cmd"));
        }
        Assert.True(DshPlugin.IsSafeLaunchPath(
            @"D:\Program Files (x86)\DeepSeek Harness\resources\runtime\cli\bin\dsh.cmd"));
        Assert.True(DshPlugin.IsSafeLaunchPath(Path.Combine(_dir, "safe", "dsh")));
    }

    [Fact]
    public void RelativePathEntriesAreNotCliSearchDirectories()
    {
        var native = Path.GetFullPath(_dir);
        var dirs = DshPlugin.SearchDirectories("relative/bin" + Path.PathSeparator + "\"" + native + "\""
            + Path.PathSeparator);
        Assert.Equal([native], dirs);
    }

    [Fact]
    public async Task UnsafeProfileAndLaunchPathsAreRejectedBeforeRunning()
    {
        var home = Path.Combine(_dir, "home");
        var profileDir = WriteProfile(home, "work");
        var bundleDir = Path.Combine(_dir, "bundle");
        var snapshot = new DshPlugin.Snapshot(home, [new DshPlugin.Target("work", "cli", "/opt/dsh", false, profileDir)]);
        var calls = 0;

        async Task<ToolProcess.Result> Run(ProcessStartInfo start, CancellationToken ct)
        {
            calls++;
            await Task.CompletedTask;
            return new ToolProcess.Result(0, "", "");
        }

        Assert.Equal("not-found", await DshPlugin.ChangeCoreAsync(snapshot, "x&calc", true, bundleDir,
            () => { }, Run, CancellationToken.None));
        var unc = new DshPlugin.Snapshot(@"\\server\share\home",
            [new DshPlugin.Target("work", "cli", "/opt/dsh", false, profileDir)]);
        Assert.Equal("failed", await DshPlugin.ChangeCoreAsync(unc, "work", true, bundleDir,
            () => { }, Run, CancellationToken.None));
        if (OperatingSystem.IsWindows())
            Assert.Equal("failed", await DshPlugin.ChangeCoreAsync(snapshot, "work", true, Path.Combine(_dir, "b&d"),
                () => { }, Run, CancellationToken.None));
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task HomeMatchingFollowsPlatformCaseRules()
    {
        var requested = Path.Combine(_dir, "HOMEA");
        var snapshot = new DshPlugin.Snapshot(Path.Combine(_dir, "HomeA"),
        [
            new DshPlugin.Target("work", "cli", "/opt/dsh", false, Path.Combine(_dir, "profileA"),
                Path.Combine(_dir, "HomeA")),
            new DshPlugin.Target("work", "cli", "/opt/dsh", false, Path.Combine(_dir, "profileB"),
                Path.Combine(_dir, "homea")),
        ]);
        async Task<ToolProcess.Result> Run(ProcessStartInfo start, CancellationToken ct)
        {
            await Task.CompletedTask;
            return new ToolProcess.Result(1, "", "");
        }

        var result = await DshPlugin.ChangeCoreAsync(snapshot, "work", true, Path.Combine(_dir, "bundle"),
            () => { }, Run, CancellationToken.None, home: requested);

        Assert.Equal(OperatingSystem.IsWindows() ? "failed" : "not-found", result);
    }

    [Fact]
    public async Task InstallRunsDshPluginAddInTheSelectedProfileAndVerifiesTheResult()
    {
        var home = Path.Combine(_dir, "home");
        var profileDir = WriteProfile(home, "work");
        var bundleDir = Path.Combine(_dir, "bundle");
        var snapshot = new DshPlugin.Snapshot(home, [new DshPlugin.Target("work", "cli", "/opt/dsh", false, profileDir)]);
        var extracted = 0;
        ProcessStartInfo? seen = null;

        async Task<ToolProcess.Result> Run(ProcessStartInfo start, CancellationToken ct)
        {
            seen = start;
            File.WriteAllText(Path.Combine(profileDir, "package.json"), ProfileJson(true));
            await Task.CompletedTask;
            return new ToolProcess.Result(0, "", "");
        }

        var result = await DshPlugin.ChangeCoreAsync(snapshot, "work", true, bundleDir, () => extracted++, Run, CancellationToken.None);

        Assert.Equal("installed", result);
        Assert.Equal(1, extracted);
        Assert.NotNull(seen);
        Assert.Equal("/opt/dsh", seen!.FileName);
        Assert.Equal(["plugin", "--profile", "work", "add", DshPlugin.BundleSpec(bundleDir)], seen.ArgumentList);
        Assert.Equal(home, seen.Environment["DSH_HOME"]);
        Assert.True(DshPlugin.Installed(profileDir));
    }

    [Fact]
    public async Task FailedInstallDoesNotClaimSuccessAndUnknownProfileIsRefusedBeforeRunning()
    {
        var home = Path.Combine(_dir, "home");
        var profileDir = WriteProfile(home, "work");
        var snapshot = new DshPlugin.Snapshot(home, [new DshPlugin.Target("work", "cli", "/opt/dsh", false, profileDir)]);
        var calls = 0;

        async Task<ToolProcess.Result> Fails(ProcessStartInfo start, CancellationToken ct)
        {
            calls++;
            await Task.CompletedTask;
            return new ToolProcess.Result(1, "pnpm failed", "");
        }

        Assert.Equal("failed", await DshPlugin.ChangeCoreAsync(snapshot, "work", true, _dir, () => { }, Fails, CancellationToken.None));
        Assert.Equal(1, calls);

        // Exit code zero without the dependency and bundle selection in place is not an installation.
        async Task<ToolProcess.Result> NoChange(ProcessStartInfo start, CancellationToken ct)
        {
            calls++;
            await Task.CompletedTask;
            return new ToolProcess.Result(0, "", "");
        }
        Assert.Equal("failed", await DshPlugin.ChangeCoreAsync(snapshot, "work", true, _dir, () => { }, NoChange, CancellationToken.None));
        Assert.Equal(2, calls);

        Assert.Equal("not-found", await DshPlugin.ChangeCoreAsync(snapshot, "other", true, _dir, () => { }, NoChange, CancellationToken.None));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task RemoveRunsDshPluginRemoveAndChecksTheProfile()
    {
        var home = Path.Combine(_dir, "home");
        var profileDir = WriteProfile(home, "work", installed: true);
        var snapshot = new DshPlugin.Snapshot(home, [new DshPlugin.Target("work", "cli", "/opt/dsh", true, profileDir)]);
        ProcessStartInfo? seen = null;
        var extracted = 0;

        async Task<ToolProcess.Result> Run(ProcessStartInfo start, CancellationToken ct)
        {
            seen = start;
            File.WriteAllText(Path.Combine(profileDir, "package.json"), ProfileJson(false));
            await Task.CompletedTask;
            return new ToolProcess.Result(0, "", "");
        }

        var result = await DshPlugin.ChangeCoreAsync(snapshot, "work", false, Path.Combine(_dir, "bundle"), () => extracted++, Run, CancellationToken.None);

        Assert.Equal("absent", result);
        Assert.Equal(0, extracted);
        Assert.NotNull(seen);
        Assert.Equal(["plugin", "--profile", "work", "remove", "dsh-phonebox-bridge"], seen!.ArgumentList);
    }

    [Theory]
    [InlineData("{\"dependencies\":{\"dsh-phonebox-bridge\":\"link:x\"},\"dsh\":{\"profile\":{\"bundles\":[]}}}")]
    [InlineData("{\"dependencies\":{},\"dsh\":{\"profile\":{\"bundles\":[\"dsh-phonebox-bridge\"]}}}")]
    [InlineData("{not json")]
    [InlineData("[]")]
    public async Task RemovalIsFailedWhenManifestIsIncompleteOrUnreadable(string manifest)
    {
        var home = Path.Combine(_dir, "home");
        var profileDir = WriteProfile(home, "work", installed: true);
        var snapshot = new DshPlugin.Snapshot(home, [new DshPlugin.Target("work", "cli", "/opt/dsh", true, profileDir)]);

        async Task<ToolProcess.Result> Run(ProcessStartInfo start, CancellationToken ct)
        {
            File.WriteAllText(Path.Combine(profileDir, "package.json"), manifest);
            await Task.CompletedTask;
            return new ToolProcess.Result(0, "", "");
        }

        var result = await DshPlugin.ChangeCoreAsync(snapshot, "work", false, Path.Combine(_dir, "bundle"),
            () => { }, Run, CancellationToken.None);

        Assert.Equal("failed", result);
    }

    [Fact]
    public async Task RemovalIsAbsentWhenOptionalManifestSectionsAreMissing()
    {
        var home = Path.Combine(_dir, "home");
        var profileDir = WriteProfile(home, "work", installed: true);
        var snapshot = new DshPlugin.Snapshot(home, [new DshPlugin.Target("work", "cli", "/opt/dsh", true, profileDir)]);

        async Task<ToolProcess.Result> Run(ProcessStartInfo start, CancellationToken ct)
        {
            File.WriteAllText(Path.Combine(profileDir, "package.json"), "{\"name\":\"a clean profile\"}");
            await Task.CompletedTask;
            return new ToolProcess.Result(0, "", "");
        }

        var result = await DshPlugin.ChangeCoreAsync(snapshot, "work", false, Path.Combine(_dir, "bundle"),
            () => { }, Run, CancellationToken.None);

        Assert.Equal("absent", result);
    }

    [Fact]
    public void DoubleQuotesAreRefusedInWindowsLaunchPaths()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.True(DshPlugin.IsSafeLaunchPath(@"C:\Program Files (x86)\DeepSeek Harness\dsh.cmd"));
        Assert.False(DshPlugin.IsSafeLaunchPath("C:\\Program Files\\a\" (calc)\\dsh.cmd"));
    }
}
