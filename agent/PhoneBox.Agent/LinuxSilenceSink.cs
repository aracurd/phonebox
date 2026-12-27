using System.Diagnostics;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>OS tool abstraction for <see cref="LinuxSilenceSink"/> so unit tests run without a sound server.</summary>
internal interface ISilenceSinkSystem
{
    bool IsLinux { get; }
    bool Has(string tool);
    Task<string?> RunAsync(string tool, CancellationToken ct, params string[] args);
    /// <summary>Starts the silent virtual sink process and returns (pid, startTime), or null on failure.</summary>
    (int Pid, long? StartTime)? StartVirtualSink(string nodeName, string description);
    bool IsOurSinkProcess(int pid, string nodeName, long? startTime);
    void Kill(int pid);
}

internal sealed class RealSilenceSinkSystem : ISilenceSinkSystem
{
#if WINDOWS
    // Linux only: Sh lives in Unix/, which the Windows build leaves out.
    public bool IsLinux => false;
    public bool Has(string tool) => false;
    public Task<string?> RunAsync(string tool, CancellationToken ct, params string[] args) => Task.FromResult<string?>(null);
    public (int Pid, long? StartTime)? StartVirtualSink(string nodeName, string description) => null;
    public bool IsOurSinkProcess(int pid, string nodeName, long? startTime) => false;
    public void Kill(int pid) { }
#else
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, Process> _children = new();

    public bool IsLinux => OperatingSystem.IsLinux();
    public bool Has(string tool) => Sh.Which(tool) is not null;

    public async Task<string?> RunAsync(string tool, CancellationToken ct, params string[] args)
    {
        if (Sh.Which(tool) is not { } path) return null;
        try
        {
            var psi = new ProcessStartInfo(path)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = AppPaths.NeutralCwd,
            };
            psi.Environment["LC_ALL"] = "C";
            foreach (var a in args) psi.ArgumentList.Add(a);
            var result = await ToolProcess.RunAsync(psi, TimeSpan.FromMilliseconds(3000), ct);
            return result.ExitCode == 0 ? result.Output : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return null; }
    }

    public (int Pid, long? StartTime)? StartVirtualSink(string nodeName, string description)
    {
        if (Sh.Which("pw-cat") is not { } path) return null;
        Process? proc = null;
        var pid = 0;
        try
        {
            var psi = new ProcessStartInfo(path)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = AppPaths.NeutralCwd,
            };
            psi.ArgumentList.Add("--record");
            psi.ArgumentList.Add("--raw");
            psi.ArgumentList.Add("--format=s16");
            psi.ArgumentList.Add("--rate=48000");
            psi.ArgumentList.Add("--channels=2");
            psi.ArgumentList.Add("--latency=40ms");
            psi.ArgumentList.Add("-P");
            psi.ArgumentList.Add($"{{ media.class=Audio/Sink node.name=\"{nodeName}\" node.description=\"{description}\" }}");
            psi.ArgumentList.Add("-");
            proc = Process.Start(psi);
            if (proc is null) return null;
            pid = proc.Id;
            _children[pid] = proc;
            // Drain both pipes so pw-cat never stalls on a full pipe buffer; capture runs via parec on its monitor.
            _ = proc.StandardOutput.BaseStream.CopyToAsync(Stream.Null).ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
            _ = proc.StandardError.BaseStream.CopyToAsync(Stream.Null).ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
            var id = pid;
            proc.Exited += (_, _) => { if (_children.TryRemove(id, out var done)) done.Dispose(); };
            proc.EnableRaisingEvents = true;
            try { if (proc.HasExited) { if (_children.TryRemove(id, out var done)) done.Dispose(); return null; } }
            catch (InvalidOperationException) { return null; }
            return (pid, ReadStartTime(pid));
        }
        catch
        {
            try { proc?.Kill(entireProcessTree: true); } catch { }
            if (proc is not null) { _children.TryRemove(pid, out _); try { proc.Dispose(); } catch { } }
            return null;
        }
    }

    public bool IsOurSinkProcess(int pid, string nodeName, long? startTime)
    {
        try
        {
            var cmd = File.ReadAllText($"/proc/{pid}/cmdline");
            if (!cmd.Contains("pw-cat", StringComparison.Ordinal) || !cmd.Contains(nodeName, StringComparison.Ordinal)) return false;
            return startTime is not { } wanted || ReadStartTime(pid) == wanted;
        }
        catch { return false; }
    }

    public void Kill(int pid)
    {
        try
        {
            if (_children.TryRemove(pid, out var child))
            {
                try { if (!child.HasExited) child.Kill(entireProcessTree: true); } catch { }
                try { child.Dispose(); } catch { }
                return;
            }
            using var p = Process.GetProcessById(pid);
            p.Kill(entireProcessTree: true);
        }
        catch { }
    }

    private static long? ReadStartTime(int pid)
    {
        try
        {
            var stat = File.ReadAllText($"/proc/{pid}/stat");
            var close = stat.LastIndexOf(')');
            if (close < 0 || close + 2 >= stat.Length) return null;
            var fields = stat[(close + 2)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return fields.Length > 19 && long.TryParse(fields[19], out var ticks) ? ticks : null;
        }
        catch { return null; }
    }
#endif
}

/// <summary>
/// Manages a temporary PipeWire virtual sink on Linux while one or more phones listen to PC audio with
/// "Silence the computer's speakers while listening" enabled. Moves only playback streams that were on the
/// previous default sink (leaving streams explicitly routed elsewhere via Application routing untouched),
/// restores each moved stream and the previous default sink on release, and persists recovery metadata so a
/// crash or SIGKILL is cleaned up on the next agent startup.
/// </summary>
internal sealed class LinuxSilenceSink : IDisposable
{
    public const string SinkNodeName = "phonebox-phone-audio";
    private const string SinkDescription = "PhoneBox (Phone)";

    private readonly ISilenceSinkSystem _sys;
    private readonly ILogger _log;
    private readonly string _recoveryPath;
    private readonly int _pollDelayMs;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private int _refCount;
    private int? _sinkPid;
    private long? _sinkStartTime;
    private int? _previousSinkId;
    private string? _previousSinkName;
    private List<int> _movedInputs = [];
    private List<TrackedStream> _movedStreams = [];
    private bool _usedPwMetadata;
    private bool _disposed;
    private int _disposeStarted;

    /// <summary>Identity and prior routing of a PipeWire playback stream moved during a silence lease.</summary>
    internal sealed record TrackedStream(int NodeId, long? Serial, string? NodeName, string? PreviousTarget, string? PreviousTargetType, long? SilenceTargetSerial = null);

    internal sealed record RecoveryState(
        int Pid,
        long? StartTime,
        int? PreviousSinkId,
        string? PreviousSinkName,
        List<int> MovedInputs,
        bool UsedPwMetadata = false,
        List<TrackedStream>? MovedStreams = null);

    public LinuxSilenceSink(ILogger log)
        : this(new RealSilenceSinkSystem(), log, Path.Combine(AppPaths.LocalDir, "listen-silence-recovery.json"), pollDelayMs: 100) { }

    internal LinuxSilenceSink(ISilenceSinkSystem sys, ILogger log, string recoveryPath, int pollDelayMs = 10)
    {
        _sys = sys;
        _log = log;
        _recoveryPath = recoveryPath;
        _pollDelayMs = pollDelayMs;
    }

    public bool Supported => _sys.IsLinux && _sys.Has("pw-cat") && _sys.Has("wpctl") && _sys.Has("pw-dump");

    /// <summary>
    /// Ref-counted lease on the silent virtual sink. Reuses the active sink when a second phone starts listening
    /// concurrently; tears down and restores the computer's speakers only when the last lease ends.
    /// </summary>
    public async Task<IAsyncDisposable> AcquireAsync(CancellationToken ct, Action? onLastRelease = null)
    {
        if (!Supported)
            throw new ListenDeviceUnavailableException(new InvalidOperationException("Silencing speakers requires PipeWire (pw-cat, wpctl, pw-dump) on Linux."));

        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeStarted) != 0, this);
        await _gate.WaitAsync(ct);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_refCount > 0)
            {
                _refCount++;
                return new Lease(this, onLastRelease);
            }

            // If a prior release or startup recovery failed to restore, retry before starting a new lease so recovery
            // state is never overwritten.
            if (!HasPendingRestoreState() && LoadRecovery() is { } diskSaved)
                SetPendingRestoreState(diskSaved.Pid, diskSaved.StartTime, diskSaved.PreviousSinkId, diskSaved.PreviousSinkName,
                    [.. (diskSaved.MovedInputs ?? [])], [.. (diskSaved.MovedStreams ?? [])], diskSaved.UsedPwMetadata);

            if (HasPendingRestoreState())
            {
                var cleaned = await RestoreAndCleanupLockedAsync(_sinkPid, _sinkStartTime, _previousSinkId, _previousSinkName, _movedInputs, _movedStreams, _usedPwMetadata, restoreDefault: true);
                if (!cleaned)
                    throw new ListenDeviceUnavailableException(new InvalidOperationException("Previous audio output restoration is still pending."));
                ClearInMemoryState();
            }

            var hasPwMetadata = _sys.Has("pw-metadata");
            if (!hasPwMetadata && !_sys.Has("pactl"))
                throw new ListenDeviceUnavailableException(clientMessage: "Silencing speakers requires pw-metadata or pactl to move active playback streams.");

            var (origId, origName) = await ReadDefaultSinkAsync(ct);
            if ((origId is null && string.IsNullOrEmpty(origName))
                || (!hasPwMetadata && string.IsNullOrEmpty(origName)))
                throw new ListenDeviceUnavailableException(new InvalidOperationException("Cannot identify the current default PipeWire sink."));

            var started = _sys.StartVirtualSink(SinkNodeName, SinkDescription)
                ?? throw new ListenDeviceUnavailableException(new InvalidOperationException("Failed to start PipeWire virtual sink."));

            var pid = started.Pid;
            var startTime = started.StartTime;
            var moved = new List<int>();
            var movedStreams = new List<TrackedStream>();
            var usedPwMetadata = false;
            var defaultChanged = false;
            var recoveryWritten = false;
            try
            {
                var virtualNode = await WaitForSinkNodeAsync(SinkNodeName, ct)
                    ?? throw new ListenDeviceUnavailableException(new InvalidOperationException("PipeWire virtual sink did not appear."));
                var (virtualId, virtualSerial) = virtualNode;

                // Persist recovery state before modifying the system default so even an immediate SIGKILL can recover.
                SaveRecoveryOrThrow(new RecoveryState(pid, startTime, origId, origName, moved, usedPwMetadata, movedStreams));
                recoveryWritten = true;

                // Mark before running so cancellation/timeout after PipeWire applies the change still restores the old default.
                defaultChanged = true;
                if (await _sys.RunAsync("wpctl", ct, "set-default", virtualId.ToString()) is null)
                    throw new ListenDeviceUnavailableException(new InvalidOperationException("Failed to set PipeWire virtual sink as default."));

                await _sys.RunAsync("wpctl", ct, "set-mute", virtualId.ToString(), "0");
                await _sys.RunAsync("wpctl", ct, "set-volume", virtualId.ToString(), "1.0");

                // Move only streams that were on the old default sink, preserving per-app routes to other outputs.
                // Prefer native PipeWire (pw-dump + pw-metadata); fall back to pactl when pw-metadata is absent.
                if (hasPwMetadata)
                {
                    usedPwMetadata = true;
                    var dump = await _sys.RunAsync("pw-dump", ct)
                        ?? throw new ListenDeviceUnavailableException(new InvalidOperationException("Failed to inspect PipeWire graph."));
                    var origNodeId = origId ?? (!string.IsNullOrEmpty(origName) ? ParseAudioSinkNode(dump, origName)?.Id : null);
                    if (origNodeId is { } oid)
                    {
                        foreach (var stream in FilterPipeWireStreamsOnSink(dump, oid))
                        {
                            ct.ThrowIfCancellationRequested();
                            var liveDump = await _sys.RunAsync("pw-dump", ct)
                                ?? throw new ListenDeviceUnavailableException(new InvalidOperationException("Failed to recheck the PipeWire playback stream."));
                            var live = FilterPipeWireStreamsOnSink(liveDump, oid)
                                .FirstOrDefault(candidate => candidate.NodeId == stream.NodeId
                                    && MatchesStreamIdentity(stream, (candidate.Serial, candidate.NodeName)));
                            if (live is null) continue;

                            // Save the current route before each write so interrupted acquisition can restore it.
                            movedStreams.Add(live with { SilenceTargetSerial = virtualSerial });
                            moved.Add(live.NodeId);
                            SaveRecoveryOrThrow(new RecoveryState(pid, startTime, origId, origName, moved, UsedPwMetadata: true, MovedStreams: movedStreams));
                            await _sys.RunAsync("pw-metadata", ct, live.NodeId.ToString(), "target.object", virtualSerial.ToString());
                        }

                        // WirePlumber may relink asynchronously or refuse to move a stream.
                        if (!await WaitForPipeWireStreamsOffSinkAsync(oid, ct))
                            throw new ListenDeviceUnavailableException(new InvalidOperationException("Failed to move active playback stream off the computer speakers."));
                    }
                    if (!await WaitForWpctlDefaultAsync(SinkNodeName, ct))
                        throw new ListenDeviceUnavailableException(new InvalidOperationException("PipeWire default sink did not switch to the virtual sink."));
                }
                else
                {
                    var sinksShort = await _sys.RunAsync("pactl", ct, "list", "short", "sinks")
                        ?? throw new ListenDeviceUnavailableException(new InvalidOperationException("Failed to list PipeWire sinks."));
                    var inputsShort = await _sys.RunAsync("pactl", ct, "list", "short", "sink-inputs")
                        ?? throw new ListenDeviceUnavailableException(new InvalidOperationException("Failed to list PipeWire playback streams."));
                    var candidates = FilterSinkInputsOnSink(sinksShort, inputsShort, origName);
                    if (candidates.Count > 0)
                    {
                        // Persist candidate intentions before moving so SIGKILL or cancellation mid-loop still recovers them.
                        moved.AddRange(candidates);
                        SaveRecoveryOrThrow(new RecoveryState(pid, startTime, origId, origName, moved, UsedPwMetadata: false));
                    }
                    var failedMoves = new List<int>();
                    foreach (var inputId in candidates)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (await _sys.RunAsync("pactl", ct, "move-sink-input", inputId.ToString(), SinkNodeName) is null)
                            failedMoves.Add(inputId);
                    }
                    if (failedMoves.Count > 0)
                    {
                        var recheckSinks = await _sys.RunAsync("pactl", ct, "list", "short", "sinks")
                            ?? throw new ListenDeviceUnavailableException(new InvalidOperationException("Failed to verify PipeWire sinks after moving streams."));
                        var recheckInputs = await _sys.RunAsync("pactl", ct, "list", "short", "sink-inputs")
                            ?? throw new ListenDeviceUnavailableException(new InvalidOperationException("Failed to verify PipeWire streams after moving streams."));
                        var stillOnOrig = new HashSet<int>(FilterSinkInputsOnSink(recheckSinks, recheckInputs, origName));
                        if (failedMoves.Any(stillOnOrig.Contains))
                            throw new ListenDeviceUnavailableException(new InvalidOperationException("Failed to move active playback stream off the computer speakers."));
                    }
                    if (!await WaitForPulseDefaultAsync(SinkNodeName, ct))
                        throw new ListenDeviceUnavailableException(new InvalidOperationException("PipeWire PulseAudio default sink did not switch to the virtual sink."));
                }

                SetPendingRestoreState(pid, startTime, origId, origName, moved, movedStreams, usedPwMetadata);
                _refCount = 1;
                _log.LogInformation("listen silence sink active (node {SinkId}, previous {PrevId}/{PrevName}, moved {Count} stream(s), backend {Backend})",
                    virtualId, origId, origName, usedPwMetadata ? movedStreams.Count : moved.Count, usedPwMetadata ? "pw-metadata" : "pactl");
                return new Lease(this, onLastRelease);
            }
            catch
            {
                var restored = await RestoreAndCleanupLockedAsync(pid, startTime, origId, origName, moved, movedStreams, usedPwMetadata,
                    restoreDefault: defaultChanged, deleteRecovery: recoveryWritten);
                if (!restored && defaultChanged)
                    SetPendingRestoreState(pid, startTime, origId, origName, moved, movedStreams, usedPwMetadata);
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ReleaseAsync(Action? onLastRelease)
    {
        if (Volatile.Read(ref _disposeStarted) != 0) return;
        try { await _gate.WaitAsync(CancellationToken.None); }
        catch (ObjectDisposedException) { return; }
        try
        {
            if (_disposed || _refCount <= 0) return;
            if (--_refCount > 0) return;
            var restored = await RestoreAndCleanupLockedAsync(_sinkPid, _sinkStartTime, _previousSinkId, _previousSinkName, _movedInputs, _movedStreams, _usedPwMetadata, restoreDefault: true);
            if (restored) ClearInMemoryState();
            onLastRelease?.Invoke();
        }
        finally
        {
            try { _gate.Release(); } catch (ObjectDisposedException) { }
        }
    }

    /// <summary>
    /// Cleans up a virtual sink left behind if the previous agent run was killed (SIGKILL) while listening:
    /// restores the saved default sink and moved streams, kills our orphaned pw-cat, and clears the recovery file.
    /// </summary>
    public async Task RecoverOnStartupAsync(CancellationToken ct = default)
    {
        if (!Supported || Volatile.Read(ref _disposeStarted) != 0) return;
        try { await _gate.WaitAsync(ct); }
        catch (ObjectDisposedException) { return; }
        try
        {
            if (_refCount > 0 || _disposed) return;
            var saved = LoadRecovery();
            if (saved is not null)
            {
                _log.LogWarning("recovering computer audio output after unclean shutdown (previous sink {Id}/{Name})",
                    saved.PreviousSinkId, saved.PreviousSinkName);
                var moved = new List<int>(saved.MovedInputs ?? []);
                var movedStreams = new List<TrackedStream>(saved.MovedStreams ?? []);
                var restored = await RestoreAndCleanupLockedAsync(saved.Pid, saved.StartTime, saved.PreviousSinkId, saved.PreviousSinkName, moved, movedStreams, saved.UsedPwMetadata, restoreDefault: true);
                if (!restored)
                    SetPendingRestoreState(saved.Pid, saved.StartTime, saved.PreviousSinkId, saved.PreviousSinkName, moved, movedStreams, saved.UsedPwMetadata);
                return;
            }

            // Even without a recovery file, if WirePlumber persisted our virtual sink as default, switch back to a real sink.
            var inspect = await _sys.RunAsync("wpctl", ct, "inspect", "@DEFAULT_AUDIO_SINK@");
            if (inspect is not null && inspect.Contains(SinkNodeName, StringComparison.Ordinal))
            {
                var dump = await _sys.RunAsync("pw-dump", ct);
                if (ParseFirstNonVirtualSinkId(dump, SinkNodeName) is { } fallbackId)
                {
                    await _sys.RunAsync("wpctl", ct, "set-default", fallbackId.ToString());
                    _log.LogWarning("recovered persisted default sink from {Virtual} to node {FallbackId}", SinkNodeName, fallbackId);
                }
            }
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "listen silence sink startup recovery failed");
        }
        finally
        {
            try { _gate.Release(); } catch (ObjectDisposedException) { }
        }
    }

    private bool HasPendingRestoreState() =>
        _sinkPid is not null || _previousSinkId is not null || !string.IsNullOrEmpty(_previousSinkName) || _movedInputs.Count > 0 || _movedStreams.Count > 0;

    private void SetPendingRestoreState(int? pid, long? startTime, int? prevId, string? prevName, List<int> moved, List<TrackedStream> movedStreams, bool usedPwMetadata)
    {
        _sinkPid = pid;
        _sinkStartTime = startTime;
        _previousSinkId = prevId;
        _previousSinkName = prevName;
        _movedInputs = moved;
        _movedStreams = movedStreams;
        _usedPwMetadata = usedPwMetadata;
    }

    private void ClearInMemoryState()
    {
        _sinkPid = null;
        _sinkStartTime = null;
        _previousSinkId = null;
        _previousSinkName = null;
        _movedInputs = [];
        _movedStreams = [];
        _usedPwMetadata = false;
    }

    private async Task<bool> RestoreDefaultSinkLockedAsync(int? prevId, string? prevName)
    {
        if (prevId is null && string.IsNullOrEmpty(prevName)) return true;

        // When the saved sink name is known, resolve it to its current Audio/Sink node ID first so a stale numeric ID
        // after a PipeWire restart never changes the default to an unrelated sink; poll wpctl inspect because
        // WirePlumber applies set-default asynchronously.
        if (!string.IsNullOrEmpty(prevName))
        {
            var dump = await _sys.RunAsync("pw-dump", CancellationToken.None);
            if (ParseAudioSinkNode(dump, prevName) is { } resolved
                && await _sys.RunAsync("wpctl", CancellationToken.None, "set-default", resolved.Id.ToString()) is not null
                && await WaitForWpctlDefaultAsync(prevName, CancellationToken.None))
                return true;

            if (_sys.Has("pactl") && await _sys.RunAsync("pactl", CancellationToken.None, "set-default-sink", prevName) is not null)
                return true;

            return false;
        }

        // Only when no saved sink name exists at all, fall back to the saved numeric node ID.
        return prevId is { } id && await _sys.RunAsync("wpctl", CancellationToken.None, "set-default", id.ToString()) is not null;
    }

    private async Task<bool> RestoreAndCleanupLockedAsync(
        int? pid,
        long? startTime,
        int? prevId,
        string? prevName,
        List<int> moved,
        List<TrackedStream> movedStreams,
        bool usedPwMetadata,
        bool restoreDefault = true,
        bool deleteRecovery = true)
    {
        var defaultOk = !restoreDefault || await RestoreDefaultSinkLockedAsync(prevId, prevName);

        // Move back only the specific streams we moved that are still routed to our virtual sink and still match their
        // saved identity, preserving any explicit per-app route changed during listening and never touching reused IDs.
        var streamsOk = true;
        var remainingMoved = new List<int>();
        var remainingStreams = new List<TrackedStream>();
        if (usedPwMetadata && (movedStreams.Count > 0 || moved.Count > 0))
        {
            if (!_sys.Has("pw-metadata"))
            {
                streamsOk = false;
                remainingStreams.AddRange(movedStreams);
                remainingMoved.AddRange(moved);
            }
            else if (movedStreams.Count > 0)
            {
                var dump = await _sys.RunAsync("pw-dump", CancellationToken.None);
                if (dump is null)
                {
                    streamsOk = false;
                    remainingStreams.AddRange(movedStreams);
                    remainingMoved.AddRange(movedStreams.Select(s => s.NodeId));
                }
                else
                {
                    var liveVirtualSerial = ParseAudioSinkNode(dump, SinkNodeName)?.Serial;
                    var liveStreams = ParsePipeWireStreams(dump);
                    var liveTargets = ParsePipeWireStreamTargets(dump);
                    foreach (var stream in movedStreams)
                    {
                        if (!liveStreams.TryGetValue(stream.NodeId, out var live) || !MatchesStreamIdentity(stream, live))
                            continue; // ended or node ID was reused by a different stream

                        var silenceSerial = stream.SilenceTargetSerial ?? liveVirtualSerial;
                        if (silenceSerial is null || !liveTargets.TryGetValue(stream.NodeId, out var currentTarget)
                            || !string.Equals(currentTarget.Value, silenceSerial.Value.ToString(), StringComparison.Ordinal))
                            continue;

                        string? res;
                        if (!string.IsNullOrEmpty(stream.PreviousTarget))
                        {
                            res = !string.IsNullOrEmpty(stream.PreviousTargetType)
                                ? await _sys.RunAsync("pw-metadata", CancellationToken.None, stream.NodeId.ToString(), "target.object", stream.PreviousTarget, stream.PreviousTargetType)
                                : await _sys.RunAsync("pw-metadata", CancellationToken.None, stream.NodeId.ToString(), "target.object", stream.PreviousTarget);
                        }
                        else
                        {
                            res = await _sys.RunAsync("pw-metadata", CancellationToken.None, "-d", stream.NodeId.ToString(), "target.object");
                        }

                        if (res is null)
                        {
                            streamsOk = false;
                            remainingStreams.Add(stream);
                            remainingMoved.Add(stream.NodeId);
                        }
                    }
                }
            }
        }
        else if (!usedPwMetadata && moved.Count > 0)
        {
            if (string.IsNullOrEmpty(prevName) || !_sys.Has("pactl"))
            {
                streamsOk = false;
                remainingMoved.AddRange(moved);
            }
            else
            {
                var sinksShort = await _sys.RunAsync("pactl", CancellationToken.None, "list", "short", "sinks");
                var inputsShort = await _sys.RunAsync("pactl", CancellationToken.None, "list", "short", "sink-inputs");
                if (sinksShort is null || inputsShort is null)
                {
                    streamsOk = false;
                    remainingMoved.AddRange(moved);
                }
                else
                {
                    var stillOnVirtual = new HashSet<int>(FilterSinkInputsOnSink(sinksShort, inputsShort, SinkNodeName));
                    foreach (var inputId in moved)
                    {
                        if (!stillOnVirtual.Contains(inputId)) continue;
                        if (await _sys.RunAsync("pactl", CancellationToken.None, "move-sink-input", inputId.ToString(), prevName) is null)
                        {
                            streamsOk = false;
                            remainingMoved.Add(inputId);
                        }
                    }
                }
            }
        }

        var allRestored = defaultOk && streamsOk;
        if (allRestored)
        {
            if (pid is { } p && _sys.IsOurSinkProcess(p, SinkNodeName, startTime))
                _sys.Kill(p);
            if (deleteRecovery) DeleteRecovery();
            if (restoreDefault && (prevId is not null || !string.IsNullOrEmpty(prevName)))
                _log.LogInformation("listen silence sink stopped; restored computer sink {PrevId}/{PrevName}", prevId, prevName);
            return true;
        }

        // Keep recovery state on disk and update remaining streams so a later retry or next startup can finish restoring.
        moved.Clear();
        moved.AddRange(remainingMoved);
        movedStreams.Clear();
        movedStreams.AddRange(remainingStreams);
        if (deleteRecovery && pid is { } activePid)
        {
            try { SaveRecovery(new RecoveryState(activePid, startTime, prevId, prevName, remainingMoved, usedPwMetadata, remainingStreams)); }
            catch (Exception ex) { _log.LogDebug(ex, "failed to update silence sink recovery file"); }
        }
        _log.LogWarning("listen silence sink restoration incomplete (defaultOk={DefaultOk}, streamsOk={StreamsOk}); retaining recovery state", defaultOk, streamsOk);
        return false;
    }

    private async Task<bool> WaitForPipeWireStreamsOffSinkAsync(int origSinkNodeId, CancellationToken ct)
    {
        for (var i = 0; i < 15 && !ct.IsCancellationRequested; i++)
        {
            var dump = await _sys.RunAsync("pw-dump", ct);
            if (dump is not null && FilterPipeWireStreamsOnSink(dump, origSinkNodeId).Count == 0)
                return true;
            await Task.Delay(_pollDelayMs, ct);
        }
        return false;
    }

    private static bool MatchesStreamIdentity(TrackedStream saved, (long? Serial, string? NodeName) live)
    {
        if (saved.Serial is { } savedSerial) return live.Serial == savedSerial;
        if (!string.IsNullOrEmpty(saved.NodeName)) return string.Equals(live.NodeName, saved.NodeName, StringComparison.Ordinal);
        return false;
    }

    private async Task<(int? Id, string? Name)> ReadDefaultSinkAsync(CancellationToken ct)
    {
        int? id = null;
        string? name = null;
        var inspect = await _sys.RunAsync("wpctl", ct, "inspect", "@DEFAULT_AUDIO_SINK@");
        if (inspect is not null && !inspect.Contains(SinkNodeName, StringComparison.Ordinal))
        {
            id = ParseDefaultSinkId(inspect);
            var wpctlName = ParseDefaultSinkNameFromWpctl(inspect);
            if (!string.IsNullOrEmpty(wpctlName) && !string.Equals(wpctlName, SinkNodeName, StringComparison.Ordinal))
                name = wpctlName;
        }

        if (string.IsNullOrEmpty(name) && _sys.Has("pactl"))
        {
            var info = await _sys.RunAsync("pactl", ct, "info");
            var def = ParseDefaultSinkName(info);
            if (!string.IsNullOrEmpty(def) && !string.Equals(def, SinkNodeName, StringComparison.Ordinal))
                name = def;
        }
        return (id, name);
    }

    private async Task<(int Id, long Serial)?> WaitForSinkNodeAsync(string nodeName, CancellationToken ct)
    {
        for (var i = 0; i < 20 && !ct.IsCancellationRequested; i++)
        {
            var dump = await _sys.RunAsync("pw-dump", ct);
            if (ParseSinkNode(dump, nodeName) is { } found) return found;
            await Task.Delay(_pollDelayMs, ct);
        }
        return null;
    }

    private async Task<bool> WaitForWpctlDefaultAsync(string sinkName, CancellationToken ct)
    {
        for (var i = 0; i < 15 && !ct.IsCancellationRequested; i++)
        {
            var inspect = await _sys.RunAsync("wpctl", ct, "inspect", "@DEFAULT_AUDIO_SINK@");
            if (string.Equals(ParseDefaultSinkNameFromWpctl(inspect), sinkName, StringComparison.Ordinal)) return true;
            await Task.Delay(_pollDelayMs, ct);
        }
        return false;
    }

    private async Task<bool> WaitForPulseDefaultAsync(string sinkName, CancellationToken ct)
    {
        for (var i = 0; i < 15 && !ct.IsCancellationRequested; i++)
        {
            var info = await _sys.RunAsync("pactl", ct, "info");
            if (string.Equals(ParseDefaultSinkName(info), sinkName, StringComparison.Ordinal)) return true;
            await Task.Delay(_pollDelayMs, ct);
        }
        return false;
    }

    private void SaveRecoveryOrThrow(RecoveryState state)
    {
        try { SaveRecovery(state); }
        catch (Exception ex)
        {
            throw new ListenDeviceUnavailableException(new InvalidOperationException("Failed to persist PipeWire recovery state.", ex));
        }
    }

    private void SaveRecovery(RecoveryState state)
    {
        var dir = Path.GetDirectoryName(_recoveryPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = _recoveryPath + ".tmp";
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(state));
            File.Move(tmp, _recoveryPath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }

    private RecoveryState? LoadRecovery()
    {
        try
        {
            if (!File.Exists(_recoveryPath)) return null;
            return JsonSerializer.Deserialize<RecoveryState>(File.ReadAllText(_recoveryPath));
        }
        catch { return null; }
    }

    private void DeleteRecovery()
    {
        try { if (File.Exists(_recoveryPath)) File.Delete(_recoveryPath); } catch { }
    }

    internal static int? ParseDefaultSinkId(string? wpctlInspectOutput)
    {
        if (string.IsNullOrWhiteSpace(wpctlInspectOutput)) return null;
        var first = wpctlInspectOutput.Split('\n', 2)[0].Trim();
        if (!first.StartsWith("id ", StringComparison.Ordinal)) return null;
        var rest = first[3..];
        var comma = rest.IndexOf(',');
        var num = comma > 0 ? rest[..comma].Trim() : rest.Trim();
        return int.TryParse(num, out var id) && id > 0 ? id : null;
    }

    internal static string? ParseDefaultSinkName(string? pactlInfoOutput)
    {
        if (string.IsNullOrWhiteSpace(pactlInfoOutput)) return null;
        foreach (var raw in pactlInfoOutput.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (!line.StartsWith("Default Sink:", StringComparison.Ordinal)) continue;
            var val = line["Default Sink:".Length..].Trim();
            return val.Length > 0 && val != "(null)" && val != "n/a" ? val : null;
        }
        return null;
    }

    /// <summary>
    /// Extracts <c>node.name</c> from <c>wpctl inspect @DEFAULT_AUDIO_SINK@</c>, requiring <c>media.class = "Audio/Sink"</c>
    /// so a microphone or non-sink node can never be targeted.
    /// </summary>
    internal static string? ParseDefaultSinkNameFromWpctl(string? wpctlInspectOutput)
    {
        if (string.IsNullOrWhiteSpace(wpctlInspectOutput)) return null;
        var isAudioSink = false;
        string? name = null;
        foreach (var raw in wpctlInspectOutput.Split('\n'))
        {
            var line = raw.Trim().TrimStart('*').Trim();
            if (line.StartsWith("media.class", StringComparison.Ordinal) && ExtractQuotedValue(line) is { } mc)
                isAudioSink = string.Equals(mc, "Audio/Sink", StringComparison.Ordinal);
            else if (line.StartsWith("node.name", StringComparison.Ordinal) && ExtractQuotedValue(line) is { } nn)
                name = nn;
        }
        if (!isAudioSink || string.IsNullOrWhiteSpace(name) || name.StartsWith('-')) return null;
        foreach (var ch in name) if (char.IsControl(ch)) return null;
        return name;
    }

    private static string? ExtractQuotedValue(string line)
    {
        var eq = line.IndexOf('=');
        if (eq < 0) return null;
        var val = line[(eq + 1)..].Trim();
        if (val.Length >= 2 && val[0] == '"' && val[^1] == '"') return val[1..^1].Trim();
        return val.Length > 0 ? val : null;
    }

    internal static int? ParseSinkNodeId(string? pwDumpJson, string nodeName) => ParseSinkNode(pwDumpJson, nodeName)?.Id;

    internal static (int Id, long Serial)? ParseAudioSinkNode(string? pwDumpJson, string nodeName) =>
        ParseSinkNode(pwDumpJson, nodeName, requireAudioSink: true);

    internal static (int Id, long Serial)? ParseSinkNode(string? pwDumpJson, string nodeName, bool requireAudioSink = false)
    {
        if (string.IsNullOrWhiteSpace(pwDumpJson) || string.IsNullOrWhiteSpace(nodeName)) return null;
        try
        {
            using var doc = JsonDocument.Parse(pwDumpJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (!item.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.Number) continue;
                if (!item.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Object) continue;
                if (!info.TryGetProperty("props", out var props) || props.ValueKind != JsonValueKind.Object) continue;
                if (requireAudioSink && (!props.TryGetProperty("media.class", out var cls) || cls.ValueKind != JsonValueKind.String
                    || !string.Equals(cls.GetString(), "Audio/Sink", StringComparison.Ordinal))) continue;
                if (!props.TryGetProperty("node.name", out var nameEl) || nameEl.ValueKind != JsonValueKind.String
                    || !string.Equals(nameEl.GetString(), nodeName, StringComparison.Ordinal)) continue;
                var id = idEl.GetInt32();
                long serial = id;
                if (props.TryGetProperty("object.serial", out var serialEl))
                {
                    if (serialEl.ValueKind == JsonValueKind.Number && serialEl.TryGetInt64(out var sNum) && sNum > 0) serial = sNum;
                    else if (serialEl.ValueKind == JsonValueKind.String && long.TryParse(serialEl.GetString(), out var sStr) && sStr > 0) serial = sStr;
                }
                return (id, serial);
            }
        }
        catch { }
        return null;
    }

    private static Dictionary<int, (long? Serial, string? NodeName)> ParsePipeWireStreams(string? pwDumpJson)
    {
        var result = new Dictionary<int, (long? Serial, string? NodeName)>();
        if (string.IsNullOrWhiteSpace(pwDumpJson)) return result;
        try
        {
            using var doc = JsonDocument.Parse(pwDumpJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return result;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (!item.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.Number) continue;
                if (!item.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Object) continue;
                if (!info.TryGetProperty("props", out var props) || props.ValueKind != JsonValueKind.Object) continue;
                if (!props.TryGetProperty("media.class", out var cls) || cls.ValueKind != JsonValueKind.String
                    || !string.Equals(cls.GetString(), "Stream/Output/Audio", StringComparison.Ordinal)) continue;
                var name = props.TryGetProperty("node.name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String ? nameEl.GetString() : null;
                if (string.Equals(name, SinkNodeName, StringComparison.Ordinal)) continue;
                long? serial = null;
                if (props.TryGetProperty("object.serial", out var serialEl))
                {
                    if (serialEl.ValueKind == JsonValueKind.Number && serialEl.TryGetInt64(out var sNum) && sNum > 0) serial = sNum;
                    else if (serialEl.ValueKind == JsonValueKind.String && long.TryParse(serialEl.GetString(), out var sStr) && sStr > 0) serial = sStr;
                }
                result[idEl.GetInt32()] = (serial, name);
            }
        }
        catch { }
        return result;
    }

    private static Dictionary<int, HashSet<int>> ParsePipeWireStreamLinks(string? pwDumpJson)
    {
        var links = new Dictionary<int, HashSet<int>>();
        if (string.IsNullOrWhiteSpace(pwDumpJson)) return links;
        try
        {
            using var doc = JsonDocument.Parse(pwDumpJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return links;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (!item.TryGetProperty("type", out var typeEl) || typeEl.ValueKind != JsonValueKind.String
                    || !string.Equals(typeEl.GetString(), "PipeWire:Interface:Link", StringComparison.Ordinal)) continue;
                if (!item.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Object) continue;
                if (!info.TryGetProperty("output-node-id", out var outEl) || outEl.ValueKind != JsonValueKind.Number) continue;
                if (!info.TryGetProperty("input-node-id", out var inEl) || inEl.ValueKind != JsonValueKind.Number) continue;
                var outId = outEl.GetInt32();
                if (!links.TryGetValue(outId, out var sinks)) links[outId] = sinks = [];
                sinks.Add(inEl.GetInt32());
            }
        }
        catch { }
        return links;
    }

    private static Dictionary<int, (string Value, string? Type)> ParsePipeWireStreamTargets(string? pwDumpJson)
    {
        var targets = new Dictionary<int, (string Value, string? Type)>();
        if (string.IsNullOrWhiteSpace(pwDumpJson)) return targets;
        try
        {
            using var doc = JsonDocument.Parse(pwDumpJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return targets;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (!item.TryGetProperty("type", out var typeEl) || typeEl.ValueKind != JsonValueKind.String
                    || !string.Equals(typeEl.GetString(), "PipeWire:Interface:Metadata", StringComparison.Ordinal)) continue;
                if (!item.TryGetProperty("props", out var props) || props.ValueKind != JsonValueKind.Object) continue;
                if (!props.TryGetProperty("metadata.name", out var mn) || mn.ValueKind != JsonValueKind.String
                    || !string.Equals(mn.GetString(), "default", StringComparison.Ordinal)) continue;
                if (!item.TryGetProperty("metadata", out var entries) || entries.ValueKind != JsonValueKind.Array) continue;
                foreach (var entry in entries.EnumerateArray())
                {
                    if (!entry.TryGetProperty("subject", out var subjEl) || subjEl.ValueKind != JsonValueKind.Number) continue;
                    if (!entry.TryGetProperty("key", out var keyEl) || keyEl.ValueKind != JsonValueKind.String
                        || !string.Equals(keyEl.GetString(), "target.object", StringComparison.Ordinal)) continue;
                    if (!entry.TryGetProperty("value", out var valEl) || valEl.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) continue;
                    var val = valEl.ValueKind == JsonValueKind.String ? valEl.GetString() : valEl.GetRawText();
                    if (string.IsNullOrWhiteSpace(val)) continue;
                    var valType = entry.TryGetProperty("type", out var vt) && vt.ValueKind == JsonValueKind.String ? vt.GetString() : null;
                    targets[subjEl.GetInt32()] = (val, string.IsNullOrWhiteSpace(valType) ? null : valType);
                }
            }
        }
        catch { }
        return targets;
    }

    /// <summary>
    /// Returns tracked <c>Stream/Output/Audio</c> nodes currently linked to <paramref name="sinkNodeId"/>, including their
    /// identity (<c>object.serial</c> / <c>node.name</c>) and any existing <c>target.object</c> metadata value.
    /// </summary>
    internal static IReadOnlyList<TrackedStream> FilterPipeWireStreamsOnSink(string? pwDumpJson, int sinkNodeId)
    {
        if (string.IsNullOrWhiteSpace(pwDumpJson) || sinkNodeId <= 0) return [];
        var streams = ParsePipeWireStreams(pwDumpJson);
        if (streams.Count == 0) return [];
        var links = ParsePipeWireStreamLinks(pwDumpJson);
        var targets = ParsePipeWireStreamTargets(pwDumpJson);
        var result = new List<TrackedStream>();
        foreach (var (nodeId, (serial, nodeName)) in streams)
        {
            if (!links.TryGetValue(nodeId, out var sinks) || !sinks.Contains(sinkNodeId)) continue;
            var hasTarget = targets.TryGetValue(nodeId, out var prev);
            result.Add(new TrackedStream(nodeId, serial, nodeName, hasTarget ? prev.Value : null, hasTarget ? prev.Type : null));
        }
        result.Sort((a, b) => a.NodeId.CompareTo(b.NodeId));
        return result;
    }

    /// <summary>Finds the first non-virtual Audio/Sink PipeWire node ID, used as a fallback if recovery state is missing.</summary>
    internal static int? ParseFirstNonVirtualSinkId(string? pwDumpJson, string excludedNodeName)
    {
        if (string.IsNullOrWhiteSpace(pwDumpJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(pwDumpJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (!item.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.Number) continue;
                if (!item.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Object) continue;
                if (!info.TryGetProperty("props", out var props) || props.ValueKind != JsonValueKind.Object) continue;
                if (!props.TryGetProperty("media.class", out var cls) || cls.ValueKind != JsonValueKind.String
                    || !string.Equals(cls.GetString(), "Audio/Sink", StringComparison.Ordinal)) continue;
                var name = props.TryGetProperty("node.name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String ? nameEl.GetString() : null;
                if (string.Equals(name, excludedNodeName, StringComparison.Ordinal)) continue;
                return idEl.GetInt32();
            }
        }
        catch { }
        return null;
    }

    /// <summary>
    /// Returns only the sink-input IDs currently attached to <paramref name="targetSinkName"/>, from
    /// <c>pactl list short sinks</c> and <c>pactl list short sink-inputs</c>, leaving streams routed to other outputs untouched.
    /// </summary>
    internal static IReadOnlyList<int> FilterSinkInputsOnSink(string? sinksShort, string? inputsShort, string? targetSinkName)
    {
        if (string.IsNullOrWhiteSpace(sinksShort) || string.IsNullOrWhiteSpace(inputsShort) || string.IsNullOrWhiteSpace(targetSinkName))
            return [];

        int? targetSinkIndex = null;
        foreach (var raw in sinksShort.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var cols = raw.Trim().Split('\t', StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length >= 2 && string.Equals(cols[1].Trim(), targetSinkName, StringComparison.Ordinal)
                && int.TryParse(cols[0].Trim(), out var idx))
            {
                targetSinkIndex = idx;
                break;
            }
        }
        if (targetSinkIndex is not { } wantedSink) return [];

        var ids = new List<int>();
        foreach (var raw in inputsShort.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var cols = raw.Trim().Split('\t', StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length >= 2
                && int.TryParse(cols[0].Trim(), out var inputId) && inputId > 0
                && int.TryParse(cols[1].Trim(), out var sinkIdx) && sinkIdx == wantedSink)
            {
                ids.Add(inputId);
            }
        }
        return ids;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeStarted, 1) != 0) return;
        _gate.Wait();
        try
        {
            _disposed = true;
            if (_refCount > 0 || HasPendingRestoreState())
            {
                _refCount = 0;
                var restored = RestoreAndCleanupLockedAsync(_sinkPid, _sinkStartTime, _previousSinkId, _previousSinkName, _movedInputs, _movedStreams, _usedPwMetadata, restoreDefault: true).GetAwaiter().GetResult();
                if (restored) ClearInMemoryState();
            }
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }

    private sealed class Lease(LinuxSilenceSink owner, Action? onLastRelease) : IAsyncDisposable
    {
        private int _released;
        public ValueTask DisposeAsync() =>
            Interlocked.Exchange(ref _released, 1) == 0 ? new ValueTask(owner.ReleaseAsync(onLastRelease)) : ValueTask.CompletedTask;
    }
}
