using System.Diagnostics;
using System.Text.Json;
using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
#if WINDOWS
using Microsoft.Win32;
#endif

namespace PhoneBox.Agent;

/// <summary>
/// Installs PhoneBox's DeepSeek Harness phone-bridge bundle into one of the computer's DSH profiles. DSH has no hook
/// file to edit: the bundle is a normal profile plugin, installed through the DSH CLI's own package command (which also
/// selects it in the profile's bundle list) from the copy of the bundle embedded in the agent.
/// </summary>
internal static class DshPlugin
{
    internal const string PluginName = "dsh-phonebox-bridge";
    internal const string BundleFolderName = "dsh-plugin";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    // pnpm may retry slow registry/tarball downloads for minutes before the DSH CLI returns.
    private static readonly TimeSpan CliTimeout = TimeSpan.FromSeconds(300);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(8);

    /// <summary>One DSH profile the agent can install the phone-bridge into.</summary>
    internal sealed record Target(string Profile, string Kind, string Cli, bool Installed, string Dir,
        string Home = "", string Version = "");

    /// <summary>All install targets for one DSH home.</summary>
    internal sealed record Snapshot(string Home, Target[] Targets);

    // CLI paths and PATH entries are case-insensitive only on Windows. Unix directories may differ by case.
    private static StringComparer CliPathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static StringComparison CliPathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>Where the agent writes its embedded copy of the phone-bridge bundle before installing it by path.</summary>
    internal static string BundleDir => Path.Combine(AppPaths.LocalDir, BundleFolderName);

    /// <summary>
    /// The DSH home whose profiles are managed: the configured folder, else <c>$DSH_HOME</c>, else <c>~/.dsh</c>.
    /// A leading <c>~</c> is expanded to the user's profile; other text is kept as entered.
    /// </summary>
    internal static string ResolveHome(string? configuredHome, string? envHome = null, string? userProfile = null)
    {
        var profile = userProfile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var home = configuredHome?.Trim();
        if (string.IsNullOrEmpty(home)) home = (envHome ?? Environment.GetEnvironmentVariable("DSH_HOME"))?.Trim();
        if (string.IsNullOrEmpty(home)) home = Path.Combine(profile, ".dsh");
        if (home == "~") return profile;
        if (home.StartsWith("~/", StringComparison.Ordinal) || home.StartsWith("~\\", StringComparison.Ordinal))
            return Path.Combine(profile, home[2..]);
        return home;
    }

    /// <summary>Current target list with each profile's installation state.</summary>
    public static async Task<Snapshot> SnapshotAsync(string? configuredHome, CancellationToken ct = default,
        bool probeVersions = false)
    {
        var homes = DshSourceDiscovery.Homes(configuredHome);
        var home = homes.FirstOrDefault() ?? DshSourceDiscovery.NormalizeHome(ResolveHome(configuredHome)) ?? "";
        var desktopCli = FindDesktopCli();
        var npmCli = await FindNpmCliAsync(desktopCli, ct);
        var targets = homes.SelectMany(h => DiscoverTargets(h, desktopCli, npmCli)).ToArray();
        if (probeVersions)
        {
            var versions = new Dictionary<string, string>(CliPathComparer);
            foreach (var cli in targets.Select(t => t.Cli).Distinct(CliPathComparer))
                if (await VersionOfAsync(cli, ct) is { Length: > 0 } version) versions[cli] = version;
            targets = targets.Select(t => versions.TryGetValue(t.Cli, out var version) ? t with { Version = version } : t).ToArray();
        }
        return new Snapshot(home, targets);
    }

    private static readonly ConcurrentDictionary<string, (DateTimeOffset At, string Version)> CliVersions = new(CliPathComparer);

    private static async Task<string?> VersionOfAsync(string cli, CancellationToken ct)
    {
        if (!IsSafeLaunchPath(cli)) return null;
        if (CliVersions.TryGetValue(cli, out var cached) && DateTimeOffset.UtcNow - cached.At < TimeSpan.FromMinutes(10))
            return cached.Version;
        try
        {
            var start = new ProcessStartInfo(cli);
            start.ArgumentList.Add("--version");
            var result = await ToolProcess.RunAsync(start, ProbeTimeout, ct, "");
            var version = result.ExitCode == 0
                ? result.Output.Trim().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim()
                : null;
            if (string.IsNullOrEmpty(version) || version.Length > 80) return null;
            CliVersions[cli] = (DateTimeOffset.UtcNow, version);
            return version;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception
            or UnauthorizedAccessException or TimeoutException or OperationCanceledException) { return null; }
    }

    /// <summary>Discover profiles under the DSH home and pick the CLI that may manage each one.</summary>
    internal static Target[] DiscoverTargets(string home, string? desktopCli, string? npmCli)
    {
        if (!IsSafeLaunchPath(home)) return [];
        var profilesRoot = Path.Combine(home, "profiles");
        if (!Directory.Exists(profilesRoot)) return [];
        var targets = new List<Target>();
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(profilesRoot))
            {
                var name = Path.GetFileName(dir);
                if (name.Length == 0 || name.StartsWith('.') || name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)) continue;
                if (!IsSafeProfileName(name)) continue;
                if (!File.Exists(Path.Combine(dir, "package.json"))) continue;
                string? cli;
                string kind;
                // The npm CLI refuses the desktop profile; the desktop installation's bundled CLI is the one that manages it.
                if (name.Equals("desktop", StringComparison.OrdinalIgnoreCase))
                {
                    cli = desktopCli;
                    kind = "desktop";
                }
                else if (npmCli is not null)
                {
                    cli = npmCli;
                    kind = "cli";
                }
                else
                {
                    cli = desktopCli;
                    kind = "desktop";
                }
                if (cli is null || !IsSafeLaunchPath(cli)) continue;
                targets.Add(new Target(name, kind, cli, Installed(dir), dir, home));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An inaccessible profile directory in one home must not hide the profiles other homes can read.
        }
        return targets.OrderBy(t => t.Profile.Equals("desktop", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(t => t.Profile, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal enum InstallState { Absent, Installed, Incomplete, Unreadable }

    /// <summary>How complete the phone-bridge entry is in a profile manifest; unreadable is never absent.</summary>
    internal static InstallState ReadState(string profileDir)
    {
        try
        {
            var path = Path.Combine(profileDir, "package.json");
            if (!File.Exists(path)) return InstallState.Absent;
            using var doc = JsonDocument.Parse(File.ReadAllText(path),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return InstallState.Unreadable;
            // Missing optional package.json sections are normal (a clean profile may have neither key). A section
            // that exists with the wrong shape is not evidence of absence, so it stays unreadable.
            var dependency = false;
            if (root.TryGetProperty("dependencies", out var deps))
            {
                if (deps.ValueKind != JsonValueKind.Object) return InstallState.Unreadable;
                dependency = deps.TryGetProperty(PluginName, out _);
            }
            var selected = false;
            if (root.TryGetProperty("dsh", out var dsh))
            {
                if (dsh.ValueKind != JsonValueKind.Object) return InstallState.Unreadable;
                if (dsh.TryGetProperty("profile", out var profile))
                {
                    if (profile.ValueKind != JsonValueKind.Object) return InstallState.Unreadable;
                    if (profile.TryGetProperty("bundles", out var bundles))
                    {
                        if (bundles.ValueKind != JsonValueKind.Array) return InstallState.Unreadable;
                        selected = bundles.EnumerateArray().Any(bundle =>
                            bundle.ValueKind == JsonValueKind.String && bundle.GetString() == PluginName);
                    }
                }
            }
            if (dependency && selected) return InstallState.Installed;
            if (!dependency && !selected) return InstallState.Absent;
            return InstallState.Incomplete;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return InstallState.Unreadable;
        }
    }

    /// <summary>Whether the profile declares the phone-bridge dependency and selects its bundle layer.</summary>
    internal static bool Installed(string profileDir) => ReadState(profileDir) == InstallState.Installed;

    /// <summary>Profile names become CLI arguments, so only a conservative ASCII filename set is accepted.</summary>
    internal static bool IsSafeProfileName(string? name)
    {
        if (name is not { Length: > 0 and <= 255 } || name is "." or "..") return false;
        foreach (var ch in name)
            if (!char.IsAsciiLetterOrDigit(ch) && ch is not ('.' or '_' or '-')) return false;
        return true;
    }

    // Parentheses are deliberately not rejected: the default desktop installation lives under
    // "Program Files (x86)", and a quoted path is not reparsed as a cmd grouping block.
    private static readonly char[] WindowsCmdMeta = ['&', '|', '<', '>', '^', '%', '!', ',', ';', '=', '"'];

    /// <summary>
    /// A path handed to a Windows .cmd shim is parsed by cmd.exe as well as the process API. Refuse UNC
    /// locations and any path that carries characters cmd.exe treats as operators rather than escaping for a shell.
    /// </summary>
    internal static bool IsSafeLaunchPath(string? path) =>
        !string.IsNullOrEmpty(path) && !path.Any(char.IsControl) && !DshSourceDiscovery.IsUncPath(path)
        && (!OperatingSystem.IsWindows() || IsWindowsCmdSafe(path));

    private static bool IsWindowsCmdSafe(string path) =>
        path.IndexOfAny(WindowsCmdMeta) < 0
        && (path.IndexOfAny(['(', ')']) < 0 || path.Any(char.IsWhiteSpace));

    /// <summary>The pnpm spec that links a profile to the agent's extracted bundle directory.</summary>
    internal static string BundleSpec(string bundleDir) => LinkSpecFor(Path.GetFullPath(bundleDir), Path.DirectorySeparatorChar);

    /// <summary>pnpm link specs use forward slashes; only the native separator is one, a literal backslash on Unix is not.</summary>
    internal static string LinkSpecFor(string fullPath, char separator) =>
        "link:" + (separator == '/' ? fullPath : fullPath.Replace(separator, '/'));

    /// <summary>Install or remove the phone-bridge in the named discovered profile.</summary>
    /// <returns>installed, absent, failed or not-found.</returns>
    public static async Task<string> ChangeAsync(string? configuredHome, string profile, bool install, CancellationToken ct,
        ILogger? logger = null, string? home = null)
    {
        var snapshot = await SnapshotAsync(configuredHome, ct);
        return await ChangeCoreAsync(snapshot, profile, install, BundleDir,
            () => ExtractBundle(BundleDir),
            (start, token) => ToolProcess.RunAsync(start, CliTimeout, token, null),
            ct, logger, home);
    }

    /// <summary>Testable core of <see cref="ChangeAsync"/>, with extraction and the CLI runner supplied by the caller.</summary>
    internal static async Task<string> ChangeCoreAsync(Snapshot snapshot, string profile, bool install, string bundleDir,
        Action extract, Func<ProcessStartInfo, CancellationToken, Task<ToolProcess.Result>> run, CancellationToken ct,
        ILogger? logger = null, string? home = null)
    {
        if (!IsSafeProfileName(profile)) return "not-found";
        var homeComparison = CliPathComparison;
        var target = snapshot.Targets.FirstOrDefault(t => t.Profile == profile
            && (string.IsNullOrEmpty(home) || string.Equals(t.Home, home, homeComparison)));
        if (target is null) return "not-found";
        var targetHome = string.IsNullOrEmpty(target.Home) ? snapshot.Home : target.Home;
        if (!IsSafeLaunchPath(target.Cli) || !IsSafeLaunchPath(targetHome) || !IsSafeLaunchPath(bundleDir))
        {
            logger?.LogWarning("DSH plugin {Action} refused for {Profile}: unsafe executable, home or bundle path",
                install ? "install" : "remove", target.Profile);
            return "failed";
        }
        await Gate.WaitAsync(ct);
        try
        {
            logger?.LogInformation("DSH plugin {Action}: profile {Profile} ({Kind}) in {Home} via {Cli}",
                install ? "install" : "remove", target.Profile, target.Kind, targetHome, target.Cli);
            if (install)
            {
                extract();
                var start = StartInfo(target, targetHome, "add", BundleSpec(bundleDir));
                var result = await run(start, ct);
                var state = ReadState(target.Dir);
                LogResult(logger, target, result);
                if (result.ExitCode != 0) return "failed";
                if (state == InstallState.Installed) return "installed";
                logger?.LogWarning("DSH plugin install exited 0 for {Profile} but manifest state is {State}, not Installed",
                    target.Profile, state);
                return "failed";
            }
            else
            {
                var start = StartInfo(target, targetHome, "remove", PluginName);
                var result = await run(start, ct);
                var state = ReadState(target.Dir);
                LogResult(logger, target, result);
                if (result.ExitCode != 0) return "failed";
                if (state == InstallState.Absent) return "absent";
                logger?.LogWarning("DSH plugin remove exited 0 for {Profile} but manifest state is {State}, not Absent",
                    target.Profile, state);
                return "failed";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
            or TimeoutException or InvalidOperationException)
        {
            logger?.LogWarning(ex, "DSH plugin {Action} failed for {Profile}", install ? "install" : "remove", profile);
            return "failed";
        }
        finally { Gate.Release(); }
    }

    private static void LogResult(ILogger? logger, Target target, ToolProcess.Result result)
    {
        if (logger is null) return;
        if (result.ExitCode == 0)
        {
            logger.LogInformation("DSH plugin CLI exited 0 for {Profile}", target.Profile);
            return;
        }
        var error = result.Error.Trim();
        var output = result.Output.Trim();
        var text = error.Length > 0 ? error : output.Length > 0 ? output : "(no output)";
        if (text.Length > 600) text = text[..600] + "…";
        logger.LogWarning("DSH plugin CLI exited {ExitCode} for {Profile} (stdout {OutLen} chars, stderr {ErrLen} chars): {Detail}",
            result.ExitCode, target.Profile, result.Output.Length, result.Error.Length, text);
    }

    private static ProcessStartInfo StartInfo(Target target, string home, string action, string spec)
    {
        var start = new ProcessStartInfo(target.Cli);
        start.ArgumentList.Add("plugin");
        start.ArgumentList.Add("--profile");
        start.ArgumentList.Add(target.Profile);
        start.ArgumentList.Add(action);
        start.ArgumentList.Add(spec);
        start.Environment["DSH_HOME"] = home;
        return start;
    }

    /// <summary>Write the embedded phone-bridge bundle into <paramref name="dir"/>, replacing older files of the same names.</summary>
    internal static void ExtractBundle(string dir)
    {
        Directory.CreateDirectory(dir);
        const string prefix = "dsh-plugin/";
        var assembly = typeof(DshPlugin).Assembly;
        var found = false;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
        {
            var relative = name[prefix.Length..].Replace('/', Path.DirectorySeparatorChar);
            var path = Path.Combine(dir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var source = assembly.GetManifestResourceStream(name)!;
            WriteFileAtomically(path, source);
            found = true;
        }
        if (!found || !File.Exists(Path.Combine(dir, "package.json")) || !File.Exists(Path.Combine(dir, "index.js")))
            throw new InvalidOperationException("The embedded DeepSeek Harness plugin bundle is missing");
    }

    /// <summary>Copy a resource through a sibling temp file and replace the target only after the copy closes.</summary>
    internal static void WriteFileAtomically(string path, Stream source)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var destination = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                source.CopyTo(destination);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Refresh the agent-owned extracted bundle when a new PhoneBox build starts. Installed profiles link to this folder,
    /// so this also updates their bridge files; a DSH process that is already running keeps its loaded copy until restart.
    /// </summary>
    public static void RefreshExtractedBundle()
    {
        try { ExtractBundle(BundleDir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { }
    }

    /// <summary>
    /// Whether a start should write the discovery file and refresh the extracted bundle. An existing extracted folder
    /// means a profile was installed before (even if its phone switch is currently off); otherwise only the switch on
    /// asks for the DSH files.
    /// </summary>
    internal static bool ShouldEnsureFiles(bool switchOn, string bundleDir) => switchOn || Directory.Exists(bundleDir);

    /// <summary>The desktop application's bundled DSH CLI, if that application is installed on this computer.</summary>
    internal static string? FindDesktopCli()
    {
        var isWindows = OperatingSystem.IsWindows();
        var relative = Path.Combine("resources", "runtime", "cli", "bin", isWindows ? "dsh.cmd" : "dsh");
        var seen = new HashSet<string>(CliPathComparer);

        string? Check(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var full = Path.GetFullPath(path);
            if (!seen.Add(full)) return null;
            var candidate = Path.Combine(full, relative);
            return File.Exists(candidate) && IsSafeLaunchPath(candidate) ? candidate : null;
        }

        // An environment path may point inside the installation (for example app.asar/dsh/node_modules/...), so walk up.
        string? Climb(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var dir = File.Exists(path) ? Path.GetDirectoryName(Path.GetFullPath(path)) : Path.GetFullPath(path);
            for (var i = 0; i < 12 && !string.IsNullOrEmpty(dir); i++)
            {
                if (Check(dir) is { } found) return found;
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }

        foreach (var env in new[] { "DSH_NODE_EXECUTABLE", "DSH_INSTALL_DIR" })
            if (Climb(Environment.GetEnvironmentVariable(env)) is { } envCli) return envCli;

        try
        {
            foreach (var process in Process.GetProcessesByName("DeepSeek Harness"))
            {
                using (process)
                {
                    try
                    {
                        if (Climb(process.MainModule?.FileName) is { } runningCli) return runningCli;
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception
                        or NotSupportedException or IOException or UnauthorizedAccessException) { }
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }

#if WINDOWS
        foreach (var location in RegistryInstallLocations())
            if (Climb(location) is { } registryCli) return registryCli;
#endif

        foreach (var programFiles in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
            if (Check(Path.Combine(programFiles, "DeepSeek Harness")) is { } pfCli) return pfCli;

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var root in new[] { Path.Combine(local, "Programs", "DeepSeek Harness"), Path.Combine(local, "DeepSeek Harness") })
            if (Check(root) is { } localCli) return localCli;

        return null;
    }

#if WINDOWS
    private static List<string> RegistryInstallLocations()
    {
        var found = new List<string>();
        foreach (var (hive, view) in new[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Registry64), (RegistryHive.CurrentUser, RegistryView.Registry32),
        })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) continue;
                foreach (var sub in uninstall.GetSubKeyNames())
                {
                    try
                    {
                        using var key = uninstall.OpenSubKey(sub);
                        if (key?.GetValue("DisplayName") is not string display
                            || !display.StartsWith("DeepSeek Harness", StringComparison.OrdinalIgnoreCase)) continue;
                        if (key.GetValue("InstallLocation") is string location && !string.IsNullOrWhiteSpace(location))
                            found.Add(location);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return found;
    }
#endif

    /// <summary>The <c>dsh</c> command on PATH, if it starts and answers --version (a package-manager shim with no version does not).</summary>
    private static async Task<string?> FindNpmCliAsync(string? desktopCli, CancellationToken ct)
    {
        var isWindows = OperatingSystem.IsWindows();
        var names = isWindows ? new[] { "dsh.exe", "dsh.cmd" } : ["dsh"];
        var dirs = new List<string>();
        dirs.AddRange(SearchDirectories(Environment.GetEnvironmentVariable("PATH")));
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (isWindows)
        {
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"));
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "pnpm"));
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Volta", "bin"));
            dirs.Add(Path.Combine(home, ".bun", "bin"));
            dirs.Add(Path.Combine(home, ".local", "share", "pnpm"));
        }
        else
        {
            dirs.Add("/opt/homebrew/bin");
            dirs.Add("/usr/local/bin");
        }
        var seen = new HashSet<string>(CliPathComparer);
        foreach (var dir in dirs)
        {
            if (!seen.Add(dir)) continue;
            foreach (var name in names)
            {
                var candidate = Path.Combine(dir, name);
                if (!File.Exists(candidate)) continue;
                var full = Path.GetFullPath(candidate);
                if (!IsSafeLaunchPath(full)) continue;
                if (desktopCli is not null && string.Equals(full, Path.GetFullPath(desktopCli), CliPathComparison)) continue;
                if (await ProbeAsync(full, ct)) return full;
            }
        }
        return null;
    }

    /// <summary>Only rooted PATH entries name CLI files; a relative entry depends on the agent's launch directory.</summary>
    internal static string[] SearchDirectories(string? pathEnv) =>
        (pathEnv ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(d => d.Trim().Trim('"'))
            .Where(d => d.Length > 0 && Path.IsPathFullyQualified(d))
            .ToArray();

    private static async Task<bool> ProbeAsync(string path, CancellationToken ct)
    {
        if (!IsSafeLaunchPath(path)) return false;
        try
        {
            var start = new ProcessStartInfo(path);
            start.ArgumentList.Add("--version");
            // ToolProcess bounds the run, closes its pipes and reaps a hung shim.
            var result = await ToolProcess.RunAsync(start, ProbeTimeout, ct);
            return result.ExitCode == 0 && !string.IsNullOrWhiteSpace(result.Output);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or InvalidOperationException
            or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
