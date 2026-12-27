using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace PhoneBox.Agent.Tests;

public sealed class LinuxSilenceSinkTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pb-silence-sink-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch { }
    }

    private string RecoveryFile => Path.Combine(_dir, "listen-silence-recovery.json");

    [Fact]
    public void ParsesDefaultSinkIdAndNameAndFirstNonVirtualSink()
    {
        const string wpctlSample = """
            id 57, type PipeWire:Interface:Node
                node.name = "alsa_output.pci-0000_00_1b.0.hdmi-stereo"
            """;
        Assert.Equal(57, LinuxSilenceSink.ParseDefaultSinkId(wpctlSample));
        Assert.Null(LinuxSilenceSink.ParseDefaultSinkId(""));

        const string pactlInfo = """
            Server Name: PulseAudio (on PipeWire 1.0.5)
            Default Sink: alsa_output.pci-0000_00_1b.0.hdmi-stereo
            Default Source: alsa_input.usb
            """;
        Assert.Equal("alsa_output.pci-0000_00_1b.0.hdmi-stereo", LinuxSilenceSink.ParseDefaultSinkName(pactlInfo));
        Assert.Null(LinuxSilenceSink.ParseDefaultSinkName("Default Sink: (null)"));

        const string dump = """
            [
              { "id": 72, "info": { "props": { "media.class": "Audio/Sink", "node.name": "phonebox-phone-audio" } } },
              { "id": 57, "info": { "props": { "media.class": "Audio/Sink", "node.name": "alsa_output.hdmi" } } }
            ]
            """;
        Assert.Equal(72, LinuxSilenceSink.ParseSinkNodeId(dump, LinuxSilenceSink.SinkNodeName));
        Assert.Equal(57, LinuxSilenceSink.ParseFirstNonVirtualSinkId(dump, LinuxSilenceSink.SinkNodeName));
    }

    [Fact]
    public void FilterSinkInputsOnSinkMovesOnlyStreamsOnDefaultSink()
    {
        const string sinksShort = """
            57	alsa_output.speakers	PipeWire	s32le 2ch 48000Hz	RUNNING
            63	alsa_output.headphones	PipeWire	s32le 2ch 48000Hz	RUNNING
            """;
        const string inputsShort = """
            84	57	72	PipeWire	float32le 2ch 48000Hz
            91	63	73	PipeWire	float32le 2ch 48000Hz
            95	57	74	PipeWire	s16le 2ch 44100Hz
            """;

        // Stream 91 was explicitly routed to headphones (sink 63) and must NOT be touched.
        Assert.Equal([84, 95], LinuxSilenceSink.FilterSinkInputsOnSink(sinksShort, inputsShort, "alsa_output.speakers"));
        Assert.Equal([91], LinuxSilenceSink.FilterSinkInputsOnSink(sinksShort, inputsShort, "alsa_output.headphones"));
        Assert.Empty(LinuxSilenceSink.FilterSinkInputsOnSink(sinksShort, inputsShort, "missing.sink"));
    }

    [Fact]
    public void SilenceSpeakersWantedRequiresLinuxOptInAndBothWidgetOptions()
    {
        static JsonElement BoolOpt(bool value) => JsonDocument.Parse(value ? "true" : "false").RootElement.Clone();

        var widget = new WidgetConfig { Id = "m", Type = "media", Options = new() };
        var cfg = new AgentConfig
        {
            Pages =
            [
                new PageConfig
                {
                    Id = "home",
                    Enabled = true,
                    Widgets = [widget],
                },
            ],
        };

        // Desktop opt-in off -> false even with widget options on
        widget.Options["listen"] = BoolOpt(true);
        widget.Options["silenceSpeakers"] = BoolOpt(true);
        Assert.False(ControlDeck.SilenceSpeakersWanted(cfg, null, "home/m"));

        cfg.Controls.LinuxListening = true;
        Assert.Equal(OperatingSystem.IsLinux(), ControlDeck.SilenceSpeakersWanted(cfg, null, "home/m"));

        // silenceSpeakers off -> false
        widget.Options["silenceSpeakers"] = BoolOpt(false);
        Assert.False(ControlDeck.SilenceSpeakersWanted(cfg, null, "home/m"));

        // listen off while silenceSpeakers on -> false
        widget.Options["listen"] = BoolOpt(false);
        widget.Options["silenceSpeakers"] = BoolOpt(true);
        Assert.False(ControlDeck.SilenceSpeakersWanted(cfg, null, "home/m"));

        // Wrong widget key -> false
        widget.Options["listen"] = BoolOpt(true);
        Assert.False(ControlDeck.SilenceSpeakersWanted(cfg, null, "home/other"));
    }

    [Fact]
    public async Task RefCountedLeasesShareVirtualSinkAndRestoreOnlyMovedStreamsOnLastRelease()
    {
        var fake = new FakeSystem();
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        var lease1 = await sink.AcquireAsync(CancellationToken.None);
        var lease2 = await sink.AcquireAsync(CancellationToken.None);

        // Only one virtual sink was started and recovery file exists.
        Assert.Equal(1, fake.StartCount);
        Assert.True(File.Exists(RecoveryFile));
        Assert.Contains("pactl move-sink-input 84 phonebox-phone-audio", fake.Commands);
        Assert.DoesNotContain("pactl move-sink-input 91 phonebox-phone-audio", fake.Commands);

        // Releasing the first lease keeps the sink alive for the second phone.
        await lease1.DisposeAsync();
        Assert.Equal(0, fake.KillCount);
        Assert.True(File.Exists(RecoveryFile));

        // Releasing the last lease restores default sink, moves only stream 84 back, kills pw-cat, deletes recovery file.
        await lease2.DisposeAsync();
        Assert.Equal(1, fake.KillCount);
        Assert.Contains("wpctl set-default 57", fake.Commands);
        Assert.Contains("pactl move-sink-input 84 alsa_output.speakers", fake.Commands);
        Assert.DoesNotContain("pactl move-sink-input 91 alsa_output.speakers", fake.Commands);
        Assert.False(File.Exists(RecoveryFile));
    }

    [Fact]
    public async Task FailsClosedWhenSetDefaultFails()
    {
        var fake = new FakeSystem { FailSetDefault = true };
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        await Assert.ThrowsAsync<ListenDeviceUnavailableException>(() => sink.AcquireAsync(CancellationToken.None));
        Assert.Equal(1, fake.KillCount);
        Assert.False(File.Exists(RecoveryFile));
    }

    [Fact]
    public async Task StartupRecoveryRestoresSavedSinkAndKillsOrphanProcess()
    {
        Directory.CreateDirectory(_dir);
        var saved = new LinuxSilenceSink.RecoveryState(4242, 99999, 57, "alsa_output.speakers", [84]);
        await File.WriteAllTextAsync(RecoveryFile, JsonSerializer.Serialize(saved));

        var fake = new FakeSystem { AlivePids = { 4242 } };
        fake.InputSinks[84] = 72; // stream 84 is still attached to the orphaned virtual sink
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        await sink.RecoverOnStartupAsync();

        Assert.Contains("wpctl set-default 57", fake.Commands);
        Assert.Contains("pactl move-sink-input 84 alsa_output.speakers", fake.Commands);
        Assert.Equal(1, fake.KillCount);
        Assert.False(File.Exists(RecoveryFile));
    }

    [Fact]
    public void DisposeIsIdempotent()
    {
        var fake = new FakeSystem();
        var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);
        sink.Dispose();
        sink.Dispose();
    }

    [Fact]
    public async Task RejectsAcquireWhenPreviousDefaultCannotBeIdentified()
    {
        var fake = new FakeSystem { FailReadDefault = true };
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        await Assert.ThrowsAsync<ListenDeviceUnavailableException>(() => sink.AcquireAsync(CancellationToken.None));
        Assert.Equal(0, fake.StartCount);
        Assert.DoesNotContain(fake.Commands, c => c.StartsWith("wpctl set-default", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RejectsAcquireWhenRecoveryWriteFailsWithoutChangingDefault()
    {
        Directory.CreateDirectory(_dir);
        var blocker = Path.Combine(_dir, "not-a-dir");
        await File.WriteAllTextAsync(blocker, "x");
        var badRecoveryPath = Path.Combine(blocker, "listen-silence-recovery.json");

        var fake = new FakeSystem();
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, badRecoveryPath, pollDelayMs: 1);

        await Assert.ThrowsAsync<ListenDeviceUnavailableException>(() => sink.AcquireAsync(CancellationToken.None));
        Assert.Equal(1, fake.KillCount);
        Assert.DoesNotContain(fake.Commands, c => c.StartsWith("wpctl set-default", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReleasePreservesPerAppRouteChangedDuringLease()
    {
        var fake = new FakeSystem();
        fake.InputSinks[85] = 57; // second stream also on speakers initially
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        var lease = await sink.AcquireAsync(CancellationToken.None);
        Assert.Equal(72, fake.InputSinks[84]);
        Assert.Equal(72, fake.InputSinks[85]);

        // While listening, user explicitly routes stream 84 to headphones (63); stream 85 stays on virtual sink (72).
        fake.InputSinks[84] = 63;

        await lease.DisposeAsync();
        Assert.Equal(63, fake.InputSinks[84]); // preserved!
        Assert.Equal(57, fake.InputSinks[85]); // restored!
        Assert.DoesNotContain("pactl move-sink-input 84 alsa_output.speakers", fake.Commands);
        Assert.Contains("pactl move-sink-input 85 alsa_output.speakers", fake.Commands);
    }

    [Fact]
    public async Task ReleaseKeepsRecoveryStateWhenRestoreFailsAndRetriesOnNextAcquire()
    {
        var fake = new FakeSystem();
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        var lease = await sink.AcquireAsync(CancellationToken.None);

        // Simulate transient failure restoring default sink (both wpctl and pactl fail).
        fake.FailRestoreDefault = true;
        await lease.DisposeAsync();

        // Recovery file must remain on disk and orphan must not be silently forgotten.
        Assert.True(File.Exists(RecoveryFile));
        Assert.Equal(0, fake.KillCount);

        // Still failing -> new Acquire refuses to overwrite recovery state.
        await Assert.ThrowsAsync<ListenDeviceUnavailableException>(() => sink.AcquireAsync(CancellationToken.None));
        Assert.True(File.Exists(RecoveryFile));

        // Once PipeWire recovers, next Acquire finishes prior restoration first and then acquires cleanly.
        fake.FailRestoreDefault = false;
        await using var lease2 = await sink.AcquireAsync(CancellationToken.None);
        Assert.Equal(1, fake.KillCount); // previous orphan killed during retry
        Assert.Equal(2, fake.StartCount); // new sink started cleanly
    }

    [Fact]
    public async Task FailsClosedWhenSetDefaultFailsStillRestoresDefaultOnRollback()
    {
        var fake = new FakeSystem { FailSetDefault = true };
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        await Assert.ThrowsAsync<ListenDeviceUnavailableException>(() => sink.AcquireAsync(CancellationToken.None));
        Assert.Contains("wpctl set-default 57", fake.Commands);
        Assert.Equal(1, fake.KillCount);
        Assert.False(File.Exists(RecoveryFile));
    }

    [Fact]
    public async Task FailsClosedWhenPactlListFailsAndRestoresDefault()
    {
        var fake = new FakeSystem { FailPactlListInputs = true };
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        await Assert.ThrowsAsync<ListenDeviceUnavailableException>(() => sink.AcquireAsync(CancellationToken.None));
        Assert.Contains("wpctl set-default 57", fake.Commands);
        Assert.Equal(1, fake.KillCount);
        Assert.False(File.Exists(RecoveryFile));
    }

    [Fact]
    public async Task FailsClosedWhenMoveFailsForStreamStillOnSpeakers()
    {
        var fake = new FakeSystem();
        fake.InputSinks[85] = 57;
        fake.FailMoveInputs.Add(85); // 84 succeeds, 85 fails and remains on speakers
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        await Assert.ThrowsAsync<ListenDeviceUnavailableException>(() => sink.AcquireAsync(CancellationToken.None));
        Assert.Contains("wpctl set-default 57", fake.Commands);
        Assert.Equal(57, fake.InputSinks[84]); // already-moved stream rolled back
        Assert.Equal(1, fake.KillCount);
        Assert.False(File.Exists(RecoveryFile));
    }

    [Fact]
    public async Task SucceedsWhenFailedMoveWasStreamThatEndedBeforeMove()
    {
        var fake = new FakeSystem();
        fake.InputSinks[85] = 57;
        fake.VanishOnMoveInputs.Add(85); // stream 85 ends before move completes
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        await using var lease = await sink.AcquireAsync(CancellationToken.None);
        Assert.Equal(72, fake.InputSinks[84]);
        Assert.False(fake.InputSinks.ContainsKey(85));
    }

    [Fact]
    public async Task FailsClosedWhenPulseDefaultDoesNotSwitch()
    {
        var fake = new FakeSystem { NeverSwitchPulseDefault = true };
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        await Assert.ThrowsAsync<ListenDeviceUnavailableException>(() => sink.AcquireAsync(CancellationToken.None));
        Assert.Contains("wpctl set-default 57", fake.Commands);
        Assert.Equal(57, fake.InputSinks[84]);
        Assert.Equal(1, fake.KillCount);
        Assert.False(File.Exists(RecoveryFile));
    }

    [Theory]
    [InlineData(false, "pulseaudio-utils")]
    [InlineData(true, "pw-metadata or pactl")]
    public async Task ListenWithoutRequiredToolsReturns503WithoutChangingSink(bool canCapture, string expectedMessage)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows()) return;
        if (canCapture && !OperatingSystem.IsLinux()) return;
        Directory.CreateDirectory(_dir);
        var cfgPath = Path.Combine(_dir, "config.json");
        await File.WriteAllTextAsync(cfgPath, """
            {
              "controls": { "allowListening": true, "linuxListening": true },
              "pages": [{
                "id": "home",
                "enabled": true,
                "widgets": [{ "id": "m", "type": "media", "options": { "listen": true, "silenceSpeakers": true } }]
              }]
            }
            """);

        var fake = new FakeSystem { HasPactl = false };
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);
        using IDeckNative native = canCapture ? new EmptyListenNative() : new UnavailableListenNative();
        using var deck = new ControlDeck(new ConfigStore(cfgPath), native, NullLogger<ControlDeck>.Instance, silenceSink: sink);

        var ctx = new DefaultHttpContext();
        var body = new MemoryStream();
        ctx.Response.Body = body;

        await deck.Listen(null, "home/m", ctx.Response, CancellationToken.None);

        Assert.Equal(503, ctx.Response.StatusCode);
        Assert.Contains(expectedMessage, System.Text.Encoding.UTF8.GetString(body.ToArray()));
        Assert.Equal(57, fake.CurrentDefaultId);
        Assert.Equal(0, fake.StartCount);
        Assert.Empty(fake.Commands);
        Assert.False(File.Exists(RecoveryFile));
    }

#if !WINDOWS
    [Fact]
    public async Task PortableDeckNativePrefersNativePipeWireAndUsesArgumentListFlags()
    {
        if (!OperatingSystem.IsLinux()) return;
        var sound = new byte[PortableDeckNative.ListenRate / 25 * 4];
        for (var i = 0; i < sound.Length; i += 2) sound[i + 1] = 0x10;
        var pwArgs = new List<string>();
        var pulseArgs = new List<string>();
        using var media = new MediaMonitor(NullLogger<MediaMonitor>.Instance);
        using var native = new PortableDeckNative(
            new AudioControl(), media, _ => null, pulse: null,
            captureStarter: a => { pulseArgs.Add(string.Join(' ', a)); return null; },
            pipeWireDefaultSink: () => "alsa_output.speakers",
            pipeWireCaptureStarter: a => { pwArgs.AddRange(a); return new(new MemoryStream(sound), () => { }); })
        { ListenClock = () => 0 }; // a standing clock: on a busy machine the sound must not age out while the test reads it

        Assert.Null(native.ListenUnavailableReason());
        var packets = await LinuxListenTests.Heard(native);

        Assert.Single(packets);
        Assert.Contains("--record", pwArgs);
        Assert.Contains("--raw", pwArgs);
        Assert.Contains("--target=alsa_output.speakers", pwArgs);
        Assert.Contains(pwArgs, a => a.Contains("stream.capture.sink=true", StringComparison.Ordinal)
            && a.Contains("node.dont-reconnect=true", StringComparison.Ordinal)
            && a.Contains("node.dont-fallback=true", StringComparison.Ordinal));
        Assert.Empty(pulseArgs);
    }

    [Fact]
    public void PortableDeckNativeReportsUnavailableWhenNoCaptureTargetResolves()
    {
        using var media = new MediaMonitor(NullLogger<MediaMonitor>.Instance);
        using var native = new PortableDeckNative(
            new AudioControl(), media, _ => null, pulse: null,
            pipeWireDefaultSink: () => null,
            pipeWireCaptureStarter: _ => null);
        var reason = native.ListenUnavailableReason();
        Assert.NotNull(reason);
        if (OperatingSystem.IsLinux()) Assert.Contains("PipeWire", reason);
    }
    [Fact]
    public async Task PortableDeckNativeFallsBackToParecWhenPwCatFailsOrExitsEmpty()
    {
        if (!OperatingSystem.IsLinux()) return;
        var sound = new byte[PortableDeckNative.ListenRate / 25 * 4];
        for (var i = 0; i < sound.Length; i += 2) sound[i + 1] = 0x10;
        const string sink = "alsa_output.speakers";
        Func<IReadOnlyList<string>, string?> pactl = args => string.Join(' ', args) switch
        {
            "info" => $"Server Name: PulseAudio (on PipeWire 1.6.2)\nDefault Sink: {sink}\nDefault Source: mic\n",
            "list sources" => $"Source #2\n\tName: speakers-monitor\n\tMonitor of Sink: {sink}\n",
            _ => "",
        };

        // Case 1: pw-cat cannot start (returns null) -> falls back to parec.
        var pulseArgs1 = new List<string>();
        using var media1 = new MediaMonitor(NullLogger<MediaMonitor>.Instance);
        using var native1 = new PortableDeckNative(
            new AudioControl(), media1, _ => null, new PulseDeckAudio(pactl),
            captureStarter: a => { pulseArgs1.Add(string.Join(' ', a)); return new(new MemoryStream(sound), () => { }); },
            pipeWireDefaultSink: () => sink,
            pipeWireCaptureStarter: _ => null)
        { ListenClock = () => 0 };
        var packets1 = new List<DeckAudioPacket>();
        packets1.AddRange(await LinuxListenTests.Heard(native1));
        Assert.Single(packets1);
        Assert.Contains("--device=speakers-monitor", Assert.Single(pulseArgs1));

        // Case 2: pw-cat starts but exits immediately with 0 bytes -> falls back to parec.
        var pulseArgs2 = new List<string>();
        using var media2 = new MediaMonitor(NullLogger<MediaMonitor>.Instance);
        using var native2 = new PortableDeckNative(
            new AudioControl(), media2, _ => null, new PulseDeckAudio(pactl),
            captureStarter: a => { pulseArgs2.Add(string.Join(' ', a)); return new(new MemoryStream(sound), () => { }); },
            pipeWireDefaultSink: () => sink,
            pipeWireCaptureStarter: _ => new(new MemoryStream([]), () => { }))
        { ListenClock = () => 0 };
        var packets2 = new List<DeckAudioPacket>();
        packets2.AddRange(await LinuxListenTests.Heard(native2));
        Assert.Single(packets2);
        Assert.Contains("--device=speakers-monitor", Assert.Single(pulseArgs2));
    }

    [Fact]
    public async Task PortableDeckNativeReportsDistinctMonitorMessageAndCachesProbeUntilInvalidated()
    {
        if (!OperatingSystem.IsLinux()) return;
        // Tools exist (delegates injected), but no default output monitor resolves -> distinct message.
        using var media1 = new MediaMonitor(NullLogger<MediaMonitor>.Instance);
        using var noMonitor = new PortableDeckNative(
            new AudioControl(), media1, _ => null, pulse: null,
            pipeWireDefaultSink: () => null,
            pipeWireCaptureStarter: _ => null);
        var reason = await noMonitor.ListenUnavailableReasonAsync(CancellationToken.None);
        Assert.NotNull(reason);
        Assert.Contains("default PipeWire output monitor", reason);
        Assert.DoesNotContain("pulseaudio-utils", reason);

        // When the default sink resolves, preflight + Listen reuse the cached probe until invalidated.
        var probeCount = 0;
        var sound = new byte[PortableDeckNative.ListenRate / 25 * 4];
        for (var i = 0; i < sound.Length; i += 2) sound[i + 1] = 0x10;
        using var media2 = new MediaMonitor(NullLogger<MediaMonitor>.Instance);
        using var cached = new PortableDeckNative(
            new AudioControl(), media2, _ => null, pulse: null,
            pipeWireDefaultSink: () => { probeCount++; return "alsa_output.speakers"; },
            pipeWireCaptureStarter: _ => new(new MemoryStream(sound), () => { }));

        Assert.Null(await cached.ListenUnavailableReasonAsync(CancellationToken.None));
        await LinuxListenTests.Heard(cached);
        Assert.Equal(1, probeCount);

        cached.InvalidateListenTarget();
        Assert.Null(await cached.ListenUnavailableReasonAsync(CancellationToken.None));
        Assert.Equal(2, probeCount);
    }

    [Fact]
    public async Task LastSilenceLeaseInvalidatesCachedListenTarget()
    {
        if (!OperatingSystem.IsLinux()) return;
        var fake = new FakeSystem();
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);
        using var media = new MediaMonitor(NullLogger<MediaMonitor>.Instance);
        var captures = new List<string>();
        using var native = new PortableDeckNative(
            new AudioControl(), media, _ => null, pulse: null,
            pipeWireDefaultSink: () => fake.CurrentDefaultId == 72 ? LinuxSilenceSink.SinkNodeName : "alsa_output.speakers",
            pipeWireCaptureStarter: args =>
            {
                captures.Add(Assert.Single(args, a => a.StartsWith("--target=", StringComparison.Ordinal)));
                return null;
            });

        var first = await sink.AcquireAsync(CancellationToken.None, native.InvalidateListenTarget);
        var last = await sink.AcquireAsync(CancellationToken.None, native.InvalidateListenTarget);
        Assert.Null(await native.ListenUnavailableReasonAsync(CancellationToken.None));
        await first.DisposeAsync();
        await LinuxListenTests.Heard(native);
        await last.DisposeAsync();
        await LinuxListenTests.Heard(native);

        Assert.Equal(["--target=phonebox-phone-audio", "--target=alsa_output.speakers"], captures);
    }

    [Fact]
    public async Task CancelledPipeWireProbeDoesNotStartCapture()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var ct = new CancellationTokenSource();
        using var media = new MediaMonitor(NullLogger<MediaMonitor>.Instance);
        using var native = new PortableDeckNative(
            new AudioControl(), media, _ => null, pulse: null,
            pipeWireDefaultSink: () => { ct.Cancel(); return "alsa_output.speakers"; },
            pipeWireCaptureStarter: _ => throw new InvalidOperationException("Cancelled capture started."));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in native.Listen(ct.Token)) { }
        });
    }

    [Fact]
    public async Task ProbeThatKeepsOverlappingInvalidationsNamesNoSinkAndIsNotCached()
    {
        if (!OperatingSystem.IsLinux()) return;
        // Every probe finishes after the target was invalidated, so what it saw may be a sink that is already gone.
        var probes = 0;
        using var media = new MediaMonitor(NullLogger<MediaMonitor>.Instance);
        PortableDeckNative? native = null;
        native = new PortableDeckNative(
            new AudioControl(), media, _ => null, pulse: null,
            pipeWireDefaultSink: () => { probes++; native!.InvalidateListenTarget(); return "removed-virtual-sink"; },
            pipeWireCaptureStarter: _ => throw new InvalidOperationException("Capture must not start on a removed sink."));
        using var _native = native;

        var reason = await native.ListenUnavailableReasonAsync(CancellationToken.None);

        // the retry budget (4 attempts) is spent, and no sink is named: the capture cannot be pointed at the removed one
        Assert.Equal(4, probes);
        Assert.Contains("default PipeWire output monitor", reason);
        // nothing was cached from the invalidated probes, so the next request probes again
        await native.ListenUnavailableReasonAsync(CancellationToken.None);
        Assert.Equal(8, probes);
    }

    [Fact]
    public async Task FailedSilenceAcquisitionStillInvalidatesTheListenTarget()
    {
        if (!OperatingSystem.IsLinux()) return;
        Directory.CreateDirectory(_dir);
        var cfgPath = Path.Combine(_dir, "config.json");
        await File.WriteAllTextAsync(cfgPath, """
            {
              "controls": { "allowListening": true, "linuxListening": true },
              "pages": [{
                "id": "home",
                "enabled": true,
                "widgets": [{ "id": "m", "type": "media", "options": { "listen": true, "silenceSpeakers": true } }]
              }]
            }
            """);

        // acquiring throws (the default never switches to the virtual sink): no lease exists, yet recovery inside the
        // acquisition may already have restored the speakers and removed the virtual sink
        var fake = new FakeSystem { NeverSwitchPulseDefault = true };
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);
        using var native = new EmptyListenNative();
        using var deck = new ControlDeck(new ConfigStore(cfgPath), native, NullLogger<ControlDeck>.Instance, silenceSink: sink);

        var ctx = new DefaultHttpContext();
        ctx.Response.Body = new MemoryStream();
        await deck.Listen(null, "home/m", ctx.Response, CancellationToken.None);

        Assert.Equal(503, ctx.Response.StatusCode);
        Assert.True(native.Invalidations >= 1, "the cached listen target must be dropped when acquisition fails");
    }
#endif

    [Fact]
    public void ParsesDefaultSinkNameFromWpctlAndRejectsMicrophones()
    {
        const string validSink = """
            id 57, type PipeWire:Interface:Node
              * media.class = "Audio/Sink"
              * node.name = "alsa_output.pci-0000_00_1b.0.hdmi-stereo"
              * object.serial = "57"
            """;
        Assert.Equal("alsa_output.pci-0000_00_1b.0.hdmi-stereo", LinuxSilenceSink.ParseDefaultSinkNameFromWpctl(validSink));

        const string microphone = """
            id 58, type PipeWire:Interface:Node
              * media.class = "Audio/Source"
              * node.name = "alsa_input.usb-mic"
            """;
        Assert.Null(LinuxSilenceSink.ParseDefaultSinkNameFromWpctl(microphone));
        Assert.Null(LinuxSilenceSink.ParseDefaultSinkNameFromWpctl("id 57\n media.class = \"Audio/Sink\"\n node.name = \"--bad-flag\""));
    }

    [Fact]
    public async Task NativePipeWireWithoutPactlMovesAndRestoresOnlyStreamsOnDefaultSink()
    {
        var fake = new FakeSystem { HasPwMetadata = true, HasPactl = false };
        fake.InputSinks[85] = 57; // second stream on speakers; 91 is on headphones (63)
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        var lease = await sink.AcquireAsync(CancellationToken.None);
        Assert.Equal(72, fake.InputSinks[84]);
        Assert.Equal(72, fake.InputSinks[85]);
        Assert.Equal(63, fake.InputSinks[91]); // headphones untouched
        Assert.Contains("pw-metadata 84 target.object 7200", fake.Commands);
        Assert.Contains("pw-metadata 85 target.object 7200", fake.Commands);
        Assert.DoesNotContain(fake.Commands, c => c.StartsWith("pactl", StringComparison.Ordinal));

        // The user routes stream 84 to headphones before WirePlumber updates its link.
        fake.StreamTargets[84] = ("6300", null);

        await lease.DisposeAsync();
        Assert.Equal(("6300", (string?)null), fake.StreamTargets[84]);
        Assert.Equal(57, fake.InputSinks[85]); // restored via pw-metadata -d!
        Assert.DoesNotContain("pw-metadata -d 84 target.object", fake.Commands);
        Assert.Contains("pw-metadata -d 85 target.object", fake.Commands);
        Assert.False(File.Exists(RecoveryFile));
    }

    [Fact]
    public async Task RecoveryPersistsCandidateStreamsBeforeMoveRuns()
    {
        List<int>? persistedAtMoveTime = null;
        var fake = new FakeSystem { HasPwMetadata = true, HasPactl = false };
        fake.OnMoveAttempt = _ =>
        {
            if (File.Exists(RecoveryFile))
            {
                var state = JsonSerializer.Deserialize<LinuxSilenceSink.RecoveryState>(File.ReadAllText(RecoveryFile));
                persistedAtMoveTime = state?.MovedInputs;
            }
        };
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        await using var lease = await sink.AcquireAsync(CancellationToken.None);
        Assert.NotNull(persistedAtMoveTime);
        Assert.Contains(84, persistedAtMoveTime);
    }

    [Fact]
    public async Task AcquireLeavesReplacementStreamWithReusedIdAlone()
    {
        var fake = new FakeSystem { HasPwMetadata = true, HasPactl = false };
        var dumpCount = 0;
        fake.OnDump = () =>
        {
            if (++dumpCount != 3) return;
            fake.StreamSerials[84] = 99999;
            fake.StreamNames[84] = "replacement";
            fake.StreamTargets[84] = ("5700", null);
        };
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        await Assert.ThrowsAsync<ListenDeviceUnavailableException>(() => sink.AcquireAsync(CancellationToken.None));

        Assert.DoesNotContain(fake.Commands, c => c.StartsWith("pw-metadata", StringComparison.Ordinal));
        Assert.Equal(("5700", (string?)null), fake.StreamTargets[84]);
        Assert.Equal(57, fake.CurrentDefaultId);
        Assert.False(File.Exists(RecoveryFile));
    }

    [Fact]
    public async Task RestoreResolvesPipeWireNameBeforeSetDefaultWhenSavedNumericIdIsStale()
    {
        var fake = new FakeSystem { HasPwMetadata = true, HasPactl = false };
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        var lease = await sink.AcquireAsync(CancellationToken.None);

        // Simulate PipeWire restarting / reassigning node IDs: old ID 57 now belongs to another sink,
        // while alsa_output.speakers is now node 61.
        fake.StaleNumericId57 = true;
        fake.SpeakersNodeId = 61;

        await lease.DisposeAsync();
        Assert.DoesNotContain("wpctl set-default 57", fake.Commands);
        Assert.Contains("wpctl set-default 61", fake.Commands);
        Assert.Equal(61, fake.CurrentDefaultId);
        Assert.False(File.Exists(RecoveryFile));
    }

    [Fact]
    public async Task RestorePollsWhenWirePlumberAppliesSetDefaultLate()
    {
        var fake = new FakeSystem { HasPwMetadata = true, HasPactl = false };
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        var lease = await sink.AcquireAsync(CancellationToken.None);

        // WirePlumber applies wpctl set-default asynchronously: first 3 inspect polls still report the old sink.
        fake.LateSetDefaultPolls = 3;
        await lease.DisposeAsync();

        Assert.Equal(57, fake.CurrentDefaultId);
        Assert.Equal(1, fake.KillCount);
        Assert.False(File.Exists(RecoveryFile));
    }

    [Fact]
    public async Task StartupRecoverySkipsReusedStreamNodeIdWithDifferentIdentity()
    {
        Directory.CreateDirectory(_dir);
        var saved = new LinuxSilenceSink.RecoveryState(
            4242, 99999, 57, "alsa_output.speakers", [84],
            UsedPwMetadata: true,
            MovedStreams: [new LinuxSilenceSink.TrackedStream(84, 84000, "firefox", null, null)]);
        await File.WriteAllTextAsync(RecoveryFile, JsonSerializer.Serialize(saved));

        var fake = new FakeSystem { HasPwMetadata = true, HasPactl = false, AlivePids = { 4242 } };
        fake.InputSinks[84] = 72;
        fake.StreamSerials[84] = 99999;
        fake.StreamNames[84] = "discord";
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        await sink.RecoverOnStartupAsync();

        Assert.DoesNotContain(fake.Commands, c => c.StartsWith("pw-metadata", StringComparison.Ordinal));
        Assert.Equal(1, fake.KillCount);
        Assert.False(File.Exists(RecoveryFile));
    }

    [Fact]
    public async Task StartupRecoveryRestoresSavedTargetWhenVirtualSinkIsAlreadyGone()
    {
        Directory.CreateDirectory(_dir);
        var saved = new LinuxSilenceSink.RecoveryState(
            4242, 99999, 57, "alsa_output.speakers", [84], UsedPwMetadata: true,
            MovedStreams: [new LinuxSilenceSink.TrackedStream(84, 84000, "app-84", "5700", null, SilenceTargetSerial: 7200)]);
        await File.WriteAllTextAsync(RecoveryFile, JsonSerializer.Serialize(saved));
        var fake = new FakeSystem { HasPwMetadata = true, HasPactl = false };
        fake.StreamTargets[84] = ("7200", null);
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        await sink.RecoverOnStartupAsync();

        Assert.Equal(("5700", (string?)null), fake.StreamTargets[84]);
        Assert.False(File.Exists(RecoveryFile));
    }

    [Fact]
    public async Task RestorePutsPreviousTargetObjectBackInsteadOfDeleting()
    {
        var fake = new FakeSystem { HasPwMetadata = true, HasPactl = false };
        fake.InputSinks[85] = 57;
        fake.StreamTargets[84] = ("5700", "Spa:String:JSON");
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        var lease = await sink.AcquireAsync(CancellationToken.None);
        Assert.Equal(72, fake.InputSinks[84]);
        Assert.Equal(72, fake.InputSinks[85]);

        await lease.DisposeAsync();
        Assert.Contains("pw-metadata 84 target.object 5700 Spa:String:JSON", fake.Commands);
        Assert.DoesNotContain("pw-metadata -d 84 target.object", fake.Commands);
        Assert.Contains("pw-metadata -d 85 target.object", fake.Commands);
        Assert.Equal(("5700", "Spa:String:JSON"), fake.StreamTargets[84]);
        Assert.False(fake.StreamTargets.ContainsKey(85));
        Assert.False(File.Exists(RecoveryFile));
    }

    [Fact]
    public async Task AcquireFailsClosedWhenWirePlumberRefusesToMoveStreamOffSpeakers()
    {
        var fake = new FakeSystem { HasPwMetadata = true, HasPactl = false, RefuseMoveStreams = true };
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        await Assert.ThrowsAsync<ListenDeviceUnavailableException>(() => sink.AcquireAsync(CancellationToken.None));
        Assert.Equal(57, fake.CurrentDefaultId);
        Assert.Contains("pw-metadata -d 84 target.object", fake.Commands);
        Assert.Equal(1, fake.KillCount);
        Assert.False(File.Exists(RecoveryFile));
    }

    [Fact]
    public async Task UnfinishedStartupRecoveryIsCarriedIntoNextAcquire()
    {
        Directory.CreateDirectory(_dir);
        var saved = new LinuxSilenceSink.RecoveryState(
            4242, 99999, 57, "alsa_output.speakers", [84],
            UsedPwMetadata: true,
            MovedStreams: [new LinuxSilenceSink.TrackedStream(84, 84000, "app-84", null, null)]);
        await File.WriteAllTextAsync(RecoveryFile, JsonSerializer.Serialize(saved));

        var fake = new FakeSystem { HasPwMetadata = true, HasPactl = false, AlivePids = { 4242 }, FailPwDump = true };
        fake.InputSinks[84] = 72;
        fake.StreamTargets[84] = ("7200", null);
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        // Startup recovery fails because pw-dump is unavailable.
        await sink.RecoverOnStartupAsync();
        Assert.True(File.Exists(RecoveryFile));
        Assert.Equal(0, fake.KillCount);

        // While pw-dump is still failing, Acquire refuses to overwrite recovery state.
        await Assert.ThrowsAsync<ListenDeviceUnavailableException>(() => sink.AcquireAsync(CancellationToken.None));
        Assert.True(File.Exists(RecoveryFile));
        Assert.Equal(0, fake.StartCount);

        // Once PipeWire recovers, next Acquire finishes restoring the orphan before starting a fresh lease.
        fake.FailPwDump = false;
        await using var lease = await sink.AcquireAsync(CancellationToken.None);
        Assert.Equal(1, fake.KillCount);
        Assert.Equal(1, fake.StartCount);
        Assert.Contains("pw-metadata -d 84 target.object", fake.Commands);
    }

    [Fact]
    public async Task RestoreRetainsPendingStreamsWhenPwMetadataIsMissing()
    {
        var fake = new FakeSystem { HasPwMetadata = true, HasPactl = false };
        using var sink = new LinuxSilenceSink(fake, NullLogger.Instance, RecoveryFile, pollDelayMs: 1);

        var lease = await sink.AcquireAsync(CancellationToken.None);
        fake.HasPwMetadata = false; // tool disappears before release
        await lease.DisposeAsync();

        Assert.True(File.Exists(RecoveryFile));
        Assert.Equal(0, fake.KillCount);
        var state = JsonSerializer.Deserialize<LinuxSilenceSink.RecoveryState>(await File.ReadAllTextAsync(RecoveryFile));
        Assert.NotNull(state);
        Assert.NotNull(state.MovedStreams);
        Assert.Contains(state.MovedStreams, s => s.NodeId == 84);
    }

    [Fact]
    public async Task ControlDeckListenReturns503WhenCaptureYieldsNoPackets()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(_dir);
        var cfgPath = Path.Combine(_dir, "config.json");
        await File.WriteAllTextAsync(cfgPath, """
            {
              "controls": { "allowListening": true, "linuxListening": true },
              "pages": [{
                "id": "home",
                "enabled": true,
                "widgets": [{ "id": "m", "type": "media", "options": { "listen": true } }]
              }]
            }
            """);

        using var native = new EmptyListenNative();
        using var deck = new ControlDeck(new ConfigStore(cfgPath), native, NullLogger<ControlDeck>.Instance);
        var ctx = new DefaultHttpContext();
        var body = new MemoryStream();
        ctx.Response.Body = body;

        await deck.Listen(null, "home/m", ctx.Response, CancellationToken.None);

        Assert.Equal(503, ctx.Response.StatusCode);
        Assert.Contains("could not start", System.Text.Encoding.UTF8.GetString(body.ToArray()));
    }

    private sealed class UnavailableListenNative : IDeckNative
    {
        public string? ListenUnavailableReason() =>
            "Listen to PC audio on Linux requires PipeWire with pulseaudio-utils (pactl and parec). Install pulseaudio-utils and try again.";
        public async IAsyncEnumerable<DeckAudioPacket> Listen([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            await Task.CompletedTask;
            yield break;
        }
        public DeckAudio Audio() => new(true, null, [], [], null);
        public bool Device(string id, int? volume, bool? muted, int? channel = null) => true;
        public bool Session(string id, int? volume, bool? muted) => true;
        public bool DefaultDevice(string id, int? role = null) => true;
        public IReadOnlyList<DeckMonitor> Monitors() => [];
        public bool Brightness(string id, int value) => true;
        public IReadOnlyList<DeckItem> PowerPlans() => [];
        public Task<bool> PlatformAction(string kind, string target, string? argument, int value, CancellationToken ct) => Task.FromResult(true);
        public Task<IReadOnlyList<DeckMedia>> Media(CancellationToken ct) => Task.FromResult<IReadOnlyList<DeckMedia>>([]);
        public Task<bool> MediaAction(string id, string action, long value, CancellationToken ct) => Task.FromResult(true);
        public void Play(string id, string file, string? device, int volume) { }
        public void StopSound(string? id) { }
        public IReadOnlyList<DeckItem> MidiPorts() => [];
        public void Midi(int port, string message, int value) { }
        public void Dispose() { }
    }

    private sealed class EmptyListenNative : IDeckNative
    {
        public int Invalidations { get; private set; }
        public void InvalidateListenTarget() => Invalidations++;
        public async IAsyncEnumerable<DeckAudioPacket> Listen([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            await Task.CompletedTask;
            yield break;
        }
        public DeckAudio Audio() => new(true, null, [], [], null);
        public bool Device(string id, int? volume, bool? muted, int? channel = null) => true;
        public bool Session(string id, int? volume, bool? muted) => true;
        public bool DefaultDevice(string id, int? role = null) => true;
        public IReadOnlyList<DeckMonitor> Monitors() => [];
        public bool Brightness(string id, int value) => true;
        public IReadOnlyList<DeckItem> PowerPlans() => [];
        public Task<bool> PlatformAction(string kind, string target, string? argument, int value, CancellationToken ct) => Task.FromResult(true);
        public Task<IReadOnlyList<DeckMedia>> Media(CancellationToken ct) => Task.FromResult<IReadOnlyList<DeckMedia>>([]);
        public Task<bool> MediaAction(string id, string action, long value, CancellationToken ct) => Task.FromResult(true);
        public void Play(string id, string file, string? device, int volume) { }
        public void StopSound(string? id) { }
        public IReadOnlyList<DeckItem> MidiPorts() => [];
        public void Midi(int port, string message, int value) { }
        public void Dispose() { }
    }

    private sealed class FakeSystem : ISilenceSinkSystem
    {
        public bool IsLinux => true;
        public bool HasPwMetadata { get; set; }
        public bool HasPactl { get; set; } = true;
        public bool FailSetDefault { get; init; }
        public bool FailReadDefault { get; init; }
        public bool FailRestoreDefault { get; set; }
        public bool FailPactlListInputs { get; init; }
        public bool FailPwDump { get; set; }
        public bool RefuseMoveStreams { get; set; }
        public bool NeverSwitchPulseDefault { get; init; }
        public bool StaleNumericId57 { get; set; }
        public int LateSetDefaultPolls { get; set; }
        private int _pendingDefaultId;
        private int _remainingDelayPolls;
        public int SpeakersNodeId { get; set; } = 57;
        public int CurrentDefaultId { get; private set; } = 57;
        public Action<int>? OnMoveAttempt { get; set; }
        public Action? OnDump { get; set; }
        public HashSet<int> FailMoveInputs { get; } = [];
        public HashSet<int> VanishOnMoveInputs { get; } = [];
        public int StartCount { get; private set; }
        public int KillCount { get; private set; }
        public HashSet<int> AlivePids { get; } = [];
        public List<string> Commands { get; } = [];
        public Dictionary<int, int> InputSinks { get; } = new() { [84] = 57, [91] = 63 };
        public Dictionary<int, long> StreamSerials { get; } = new() { [84] = 84000, [85] = 85000, [91] = 91000 };
        public Dictionary<int, string> StreamNames { get; } = new() { [84] = "app-84", [85] = "app-85", [91] = "app-91" };
        public Dictionary<int, (string Value, string? Type)> StreamTargets { get; } = new();

        public bool Has(string tool) => tool switch
        {
            "pw-metadata" => HasPwMetadata,
            "pactl" => HasPactl,
            _ => true,
        };

        private string CurrentDefaultName() => CurrentDefaultId switch
        {
            72 => LinuxSilenceSink.SinkNodeName,
            57 when StaleNumericId57 => "alsa_output.wrong_hdmi",
            var id when id == SpeakersNodeId => "alsa_output.speakers",
            63 => "alsa_output.headphones",
            _ => "alsa_output.speakers",
        };

        public Task<string?> RunAsync(string tool, CancellationToken ct, params string[] args)
        {
            var cmd = $"{tool} {string.Join(' ', args)}".Trim();
            Commands.Add(cmd);

            if (tool == "wpctl" && args is ["inspect", "@DEFAULT_AUDIO_SINK@"])
            {
                if (FailReadDefault) return Task.FromResult<string?>(null);
                if (_remainingDelayPolls > 0)
                {
                    if (--_remainingDelayPolls == 0) CurrentDefaultId = _pendingDefaultId;
                }
                return Task.FromResult<string?>(
                    $"id {CurrentDefaultId}, type PipeWire:Interface:Node\n  * media.class = \"Audio/Sink\"\n  * node.name = \"{CurrentDefaultName()}\"");
            }

            if (tool == "wpctl" && args is ["set-default", var target] && int.TryParse(target, out var targetId))
            {
                if (targetId == 72 && FailSetDefault) return Task.FromResult<string?>(null);
                if (targetId != 72 && FailRestoreDefault) return Task.FromResult<string?>(null);
                if (LateSetDefaultPolls > 0)
                {
                    _pendingDefaultId = targetId;
                    _remainingDelayPolls = LateSetDefaultPolls;
                }
                else
                {
                    CurrentDefaultId = targetId;
                }
                return Task.FromResult<string?>("");
            }

            if (tool == "pw-metadata" && args.Length is 3 or 4 && args[1] == "target.object" && int.TryParse(args[0], out var pwStreamId))
            {
                var serialStr = args[2];
                var targetType = args.Length == 4 ? args[3] : null;
                OnMoveAttempt?.Invoke(pwStreamId);
                if (VanishOnMoveInputs.Contains(pwStreamId))
                {
                    InputSinks.Remove(pwStreamId);
                    StreamTargets.Remove(pwStreamId);
                    return Task.FromResult<string?>(null);
                }
                if (FailMoveInputs.Contains(pwStreamId))
                    return Task.FromResult<string?>(null);
                StreamTargets[pwStreamId] = (serialStr, targetType);
                if (!RefuseMoveStreams)
                {
                    if (serialStr == "7200") InputSinks[pwStreamId] = 72;
                    else if (serialStr == (SpeakersNodeId * 100).ToString()) InputSinks[pwStreamId] = SpeakersNodeId;
                    else if (serialStr == "6300") InputSinks[pwStreamId] = 63;
                }
                return Task.FromResult<string?>("");
            }

            if (tool == "pw-metadata" && args is ["-d", var delIdStr, "target.object"] && int.TryParse(delIdStr, out var restoreStreamId))
            {
                StreamTargets.Remove(restoreStreamId);
                if (!RefuseMoveStreams) InputSinks[restoreStreamId] = CurrentDefaultId;
                return Task.FromResult<string?>("");
            }

            if (tool == "pactl" && args is ["set-default-sink", var sinkName])
            {
                if (FailRestoreDefault) return Task.FromResult<string?>(null);
                CurrentDefaultId = sinkName == LinuxSilenceSink.SinkNodeName ? 72 : SpeakersNodeId;
                return Task.FromResult<string?>("");
            }

            if (tool == "pactl" && args is ["move-sink-input", var inputStr, var destSink])
            {
                if (int.TryParse(inputStr, out var inputId))
                {
                    OnMoveAttempt?.Invoke(inputId);
                    if (destSink == LinuxSilenceSink.SinkNodeName && VanishOnMoveInputs.Contains(inputId))
                    {
                        InputSinks.Remove(inputId);
                        return Task.FromResult<string?>(null);
                    }
                    if (destSink == LinuxSilenceSink.SinkNodeName && FailMoveInputs.Contains(inputId))
                        return Task.FromResult<string?>(null);

                    InputSinks[inputId] = destSink switch
                    {
                        LinuxSilenceSink.SinkNodeName => 72,
                        "alsa_output.speakers" => SpeakersNodeId,
                        "alsa_output.headphones" => 63,
                        _ => InputSinks.GetValueOrDefault(inputId, SpeakersNodeId),
                    };
                }
                return Task.FromResult<string?>("");
            }

            if (tool == "pw-dump")
            {
                OnDump?.Invoke();
                if (FailPwDump) return Task.FromResult<string?>(null);
                var nodes = new List<object>
                {
                    new { id = SpeakersNodeId, type = "PipeWire:Interface:Node", info = new { props = new Dictionary<string, object> { ["media.class"] = "Audio/Sink", ["node.name"] = "alsa_output.speakers", ["object.serial"] = SpeakersNodeId * 100 } } },
                    new { id = 63, type = "PipeWire:Interface:Node", info = new { props = new Dictionary<string, object> { ["media.class"] = "Audio/Sink", ["node.name"] = "alsa_output.headphones", ["object.serial"] = 6300 } } },
                };
                if (StaleNumericId57)
                    nodes.Add(new { id = 57, type = "PipeWire:Interface:Node", info = new { props = new Dictionary<string, object> { ["media.class"] = "Audio/Sink", ["node.name"] = "alsa_output.wrong_hdmi", ["object.serial"] = 5700 } } });
                if (AlivePids.Count > 0)
                    nodes.Add(new { id = 72, type = "PipeWire:Interface:Node", info = new { props = new Dictionary<string, object> { ["media.class"] = "Audio/Sink", ["node.name"] = LinuxSilenceSink.SinkNodeName, ["object.serial"] = 7200 } } });
                foreach (var kv in InputSinks)
                {
                    var serial = StreamSerials.TryGetValue(kv.Key, out var s) ? s : kv.Key * 1000L;
                    var name = StreamNames.TryGetValue(kv.Key, out var n) ? n : $"app-{kv.Key}";
                    nodes.Add(new { id = kv.Key, type = "PipeWire:Interface:Node", info = new { props = new Dictionary<string, object> { ["media.class"] = "Stream/Output/Audio", ["node.name"] = name, ["object.serial"] = serial } } });
                    nodes.Add(new Dictionary<string, object>
                    {
                        ["id"] = 900 + kv.Key,
                        ["type"] = "PipeWire:Interface:Link",
                        ["info"] = new Dictionary<string, object> { ["output-node-id"] = kv.Key, ["input-node-id"] = kv.Value },
                    });
                }
                if (StreamTargets.Count > 0)
                {
                    var metaEntries = StreamTargets.Select(kv =>
                    {
                        var d = new Dictionary<string, object>
                        {
                            ["subject"] = kv.Key,
                            ["key"] = "target.object",
                            ["value"] = kv.Value.Value,
                        };
                        if (!string.IsNullOrEmpty(kv.Value.Type)) d["type"] = kv.Value.Type!;
                        return (object)d;
                    }).ToList();
                    nodes.Add(new Dictionary<string, object>
                    {
                        ["id"] = 10,
                        ["type"] = "PipeWire:Interface:Metadata",
                        ["props"] = new Dictionary<string, object> { ["metadata.name"] = "default" },
                        ["metadata"] = metaEntries,
                    });
                }
                return Task.FromResult<string?>(JsonSerializer.Serialize(nodes));
            }

            if (tool == "pactl" && args is ["info"])
            {
                if (FailReadDefault) return Task.FromResult<string?>(null);
                return Task.FromResult<string?>(CurrentDefaultId == 72 && !NeverSwitchPulseDefault
                    ? "Server Name: PulseAudio (on PipeWire 1.0)\nDefault Sink: phonebox-phone-audio\n"
                    : "Server Name: PulseAudio (on PipeWire 1.0)\nDefault Sink: alsa_output.speakers\n");
            }

            if (tool == "pactl" && args is ["list", "short", "sinks"])
            {
                var lines = $"{SpeakersNodeId}\talsa_output.speakers\tPipeWire\n63\talsa_output.headphones\tPipeWire\n";
                if (AlivePids.Count > 0) lines += "72\tphonebox-phone-audio\tPipeWire\n";
                return Task.FromResult<string?>(lines);
            }

            if (tool == "pactl" && args is ["list", "short", "sink-inputs"])
            {
                if (FailPactlListInputs) return Task.FromResult<string?>(null);
                return Task.FromResult<string?>(string.Join('\n', InputSinks.Select(kv => $"{kv.Key}\t{kv.Value}\t1\tPipeWire")) + "\n");
            }

            return Task.FromResult<string?>("");
        }

        public (int Pid, long? StartTime)? StartVirtualSink(string nodeName, string description)
        {
            StartCount++;
            var pid = 1000 + StartCount;
            AlivePids.Add(pid);
            return (pid, 12345L);
        }

        public bool IsOurSinkProcess(int pid, string nodeName, long? startTime) => AlivePids.Contains(pid);

        public void Kill(int pid)
        {
            if (AlivePids.Remove(pid)) KillCount++;
        }
    }
}
