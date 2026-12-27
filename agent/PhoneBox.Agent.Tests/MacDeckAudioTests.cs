using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>The macOS Control Deck audio backend, fed with a fake Core Audio device list.</summary>
public sealed class MacDeckAudioTests
{
    private sealed class FakeCoreAudio
    {
        public List<MacDeckAudio.Raw> Devices { get; } =
        [
            new(41, "BuiltInSpeakerDevice", "MacBook Pro Speakers", "output", true, 50, false, true),
            new(57, "00-1B-66-AA-BB-CC:output", "Wireless Stereo Headset", "output", false, 80, false, true),
            new(57, "00-1B-66-AA-BB-CC:output", "Wireless Stereo Headset", "input", false, 70, false, true),
            new(48, "BuiltInMicrophoneDevice", "MacBook Pro Microphone", "input", true, 60, false, true),
            new(90, "LG-HDMI-1", "LG ULTRAWIDE", "output", false, 100, false, false),
        ];
        public int Lists { get; private set; }
        public List<(string Direction, uint Device)> DefaultWrites { get; } = [];
        public List<(uint Device, string Direction, int? Volume, bool? Muted)> LevelWrites { get; } = [];
        public bool RefuseDefault { get; set; }
        public bool Fail { get; set; }
        public Exception? Throw { get; set; }

        public IReadOnlyList<MacDeckAudio.Raw>? List() { Lists++; return Fail ? null : [.. Devices]; }

        public bool SetDefault(string direction, uint device)
        {
            DefaultWrites.Add((direction, device));
            if (Throw is not null) throw Throw;
            if (RefuseDefault) return false;
            for (var i = 0; i < Devices.Count; i++)
                if (Devices[i].Direction == direction) Devices[i] = Devices[i] with { Default = Devices[i].Object == device };
            return true;
        }

        public bool SetLevel(uint device, string direction, int? volume, bool? muted)
        {
            LevelWrites.Add((device, direction, volume, muted));
            if (Throw is not null) throw Throw;
            return true;
        }
    }

    private static (MacDeckAudio Audio, FakeCoreAudio Fake, Action<long> Advance) Create()
    {
        var fake = new FakeCoreAudio();
        long now = 1_000;
        var audio = new MacDeckAudio(fake.List, fake.SetDefault, fake.SetLevel, () => now);
        return (audio, fake, ms => now += ms);
    }

    [Fact]
    public void Lists_each_direction_of_a_device_with_its_own_id()
    {
        var (audio, _, _) = Create();
        var listed = audio.Read()!;

        Assert.True(listed.Available);
        Assert.Equal(5, listed.Devices.Count);
        var headsetOut = Assert.Single(listed.Devices, d => d.Name == "Wireless Stereo Headset" && d.Direction == "output");
        var headsetIn = Assert.Single(listed.Devices, d => d.Name == "Wireless Stereo Headset" && d.Direction == "input");
        Assert.Equal("output:00-1B-66-AA-BB-CC:output", headsetOut.Id);
        Assert.Equal("input:00-1B-66-AA-BB-CC:output", headsetIn.Id);
        Assert.Empty(listed.Sessions);
    }

    [Fact]
    public void Reports_the_default_of_each_direction_for_every_role()
    {
        var (audio, _, _) = Create();
        var defaults = audio.Read()!.Defaults!;

        for (var role = 0; role < 3; role++)
        {
            Assert.Equal("output:BuiltInSpeakerDevice", defaults[$"output:{role}"]);
            Assert.Equal("input:BuiltInMicrophoneDevice", defaults[$"input:{role}"]);
        }
    }

    [Fact]
    public void A_device_without_a_volume_is_not_controllable()
    {
        var (audio, _, _) = Create();
        var lg = Assert.Single(audio.Read()!.Devices, d => d.Name == "LG ULTRAWIDE");

        Assert.False(lg.CanControl);
        Assert.Equal(1, lg.Channels);
    }

    [Fact]
    public void A_device_that_could_not_be_read_is_left_out_and_the_listing_is_incomplete()
    {
        var (audio, fake, advance) = Create();
        Assert.True(audio.Read()!.Complete);
        fake.Devices.RemoveAt(3); // the built-in microphone's UID or streams cannot be read now
        fake.Devices.Add(new(48, "", "", "", false, 0, null, false, Unread: true));
        advance(MacDeckAudio.CacheMs);
        var listed = audio.Read()!;
        Assert.True(listed.Available);
        Assert.False(listed.Complete);
        Assert.Equal(4, listed.Devices.Count);
        Assert.DoesNotContain(listed.Devices, d => d.Name == "" || d.Name == "MacBook Pro Microphone");
        Assert.Null(audio.MicrophoneMuted("input:BuiltInMicrophoneDevice"));
        Assert.False(audio.Device("input:BuiltInMicrophoneDevice", null, true));
    }

    [Fact]
    public void A_microphone_with_only_a_mute_is_controllable_but_has_no_volume()
    {
        var (audio, fake, _) = Create();
        fake.Devices.Add(new(77, "ConferenceMic", "Conference microphone", "input", false, 100, false, true,
            HasVolume: false));
        var mic = Assert.Single(audio.Read()!.Devices, d => d.Name == "Conference microphone");
        Assert.True(mic.CanControl);
        Assert.False(mic.HasVolume);
        Assert.True(Assert.Single(audio.Read()!.Devices, d => d.Name == "MacBook Pro Microphone").HasVolume);
        // its mute is written, a volume never is
        Assert.False(audio.Device("input:ConferenceMic", 40, null));
        Assert.Empty(fake.LevelWrites);
        // a mute sent with a volume is still written, without the volume, and the request fails
        Assert.False(audio.Device("input:ConferenceMic", 40, true));
        Assert.Equal([(77u, "input", (int?)null, (bool?)true)], fake.LevelWrites);
        Assert.True(audio.Device("input:ConferenceMic", null, false));
        Assert.Equal((77u, "input", (int?)null, (bool?)false), fake.LevelWrites[^1]);
    }

    [Fact]
    public void Keeps_the_listing_for_a_moment_and_reads_again_after()
    {
        var (audio, fake, advance) = Create();

        audio.Read();
        audio.Read();
        Assert.Equal(1, fake.Lists);
        advance(MacDeckAudio.CacheMs);
        audio.Read();
        Assert.Equal(2, fake.Lists);
        audio.Read(fresh: true);
        Assert.Equal(3, fake.Lists);
    }

    [Fact]
    public void Makes_a_device_the_default_of_its_own_direction()
    {
        var (audio, fake, _) = Create();
        audio.Read();

        Assert.True(audio.DefaultDevice("input:00-1B-66-AA-BB-CC:output"));

        Assert.Equal([("input", 57u)], fake.DefaultWrites);
        var listed = audio.Read()!;
        Assert.True(listed.Devices.Single(d => d.Id == "input:00-1B-66-AA-BB-CC:output").Default);
        Assert.False(listed.Devices.Single(d => d.Id == "input:BuiltInMicrophoneDevice").Default);
        // the output is untouched although it is the same Core Audio device
        Assert.True(listed.Devices.Single(d => d.Id == "output:BuiltInSpeakerDevice").Default);
    }

    [Fact]
    public void The_current_default_needs_no_write()
    {
        var (audio, fake, _) = Create();

        Assert.True(audio.DefaultDevice("output:BuiltInSpeakerDevice"));
        Assert.Empty(fake.DefaultWrites);
    }

    [Theory]
    [InlineData("output:NoSuchDevice", null)]
    [InlineData("BuiltInSpeakerDevice", null)]
    [InlineData("default", null)]
    [InlineData("output:BuiltInSpeakerDevice", 3)]
    public void Refuses_an_unknown_device_or_role(string id, int? role)
    {
        var (audio, fake, _) = Create();

        Assert.False(audio.DefaultDevice(id, role));
        Assert.Empty(fake.DefaultWrites);
    }

    [Fact]
    public void A_refused_switch_is_reported()
    {
        var (audio, fake, _) = Create();
        fake.RefuseDefault = true;

        Assert.False(audio.DefaultDevice("output:LG-HDMI-1"));
    }

    [Fact]
    public void A_switch_that_throws_is_a_failed_switch_and_the_devices_are_read_again()
    {
        var (audio, fake, _) = Create();
        audio.Read();
        fake.Throw = new InvalidOperationException("Core Audio");

        Assert.False(audio.DefaultDevice("output:LG-HDMI-1"));

        // the write may have changed something: the next reading asks Core Audio, not the listing kept from before
        var lists = fake.Lists;
        audio.Read();
        Assert.Equal(lists + 1, fake.Lists);
    }

    [Fact]
    public void A_level_write_that_throws_is_a_failed_write_and_the_devices_are_read_again()
    {
        var (audio, fake, _) = Create();
        audio.Read();
        fake.Throw = new InvalidOperationException("Core Audio");

        Assert.False(audio.Device("output:BuiltInSpeakerDevice", 30, null));
        Assert.Single(fake.LevelWrites);

        var lists = fake.Lists;
        audio.Read();
        Assert.Equal(lists + 1, fake.Lists);
    }

    [Fact]
    public void Only_core_audio_takes_a_profile_level_saved_for_default_as_the_default_output()
    {
        var (audio, _, _) = Create();
        using var mac = new PortableDeckNative(new AudioControl(), new MediaMonitor(NullLogger<MediaMonitor>.Instance), _ => null, mac: audio);
        using var other = new PortableDeckNative(new AudioControl(), new MediaMonitor(NullLogger<MediaMonitor>.Instance), _ => null);

        Assert.True(mac.SavedDefaultIsTheDefaultOutput);
        Assert.False(other.SavedDefaultIsTheDefaultOutput);
    }

    [Fact]
    public void Sets_volume_and_mute_on_the_device_in_its_direction()
    {
        var (audio, fake, _) = Create();

        Assert.True(audio.Device("input:00-1B-66-AA-BB-CC:output", 140, true));

        Assert.Equal([(57u, "input", (int?)100, (bool?)true)], fake.LevelWrites);
    }

    [Fact]
    public void Refuses_a_channel_volume_and_unknown_devices()
    {
        var (audio, fake, _) = Create();

        Assert.False(audio.Device("output:BuiltInSpeakerDevice", 40, null, channel: 0));
        Assert.False(audio.Device("output:NoSuchDevice", 40, null));
        Assert.Empty(fake.LevelWrites);
    }

    [Theory]
    [InlineData("output:abc", "output", "abc")]
    [InlineData("input:a:b:c", "input", "a:b:c")]
    public void Parses_ids_with_colons_in_the_uid(string id, string direction, string uid)
    {
        Assert.Equal((direction, uid), MacDeckAudio.Parse(id));
    }

    [Theory]
    [InlineData("default")]
    [InlineData("output:")]
    [InlineData(":abc")]
    [InlineData("speaker:abc")]
    public void Refuses_ids_that_are_not_core_audio_ids(string id)
    {
        Assert.Null(MacDeckAudio.Parse(id));
    }

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(false, true, true, true)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, false)]
    public void Unmuting_a_device_without_a_mute_is_done_but_muting_it_is_not(bool muted, bool exists, bool written, bool done)
    {
        var writes = 0;
        Assert.Equal(done, MacDeckAudio.MuteDone(muted, exists, () => { writes++; return written; }));
        Assert.Equal(exists ? 1 : 0, writes);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void A_mute_already_as_asked_is_done_without_a_write(bool muted, bool current)
    {
        var writes = 0;
        // the write would fail, as on a fixed mute: one that already matches must not fail the request
        Assert.True(MacDeckAudio.MuteDone(muted, true, () => { writes++; return false; }, current));
        Assert.Equal(0, writes);
    }

    [Fact]
    public void A_mute_that_differs_or_could_not_be_read_is_written()
    {
        var writes = 0;
        Assert.False(MacDeckAudio.MuteDone(true, true, () => { writes++; return false; }, current: false));
        Assert.True(MacDeckAudio.MuteDone(true, true, () => { writes++; return true; }, current: null));
        Assert.Equal(2, writes);
    }

    [Fact]
    public void The_portable_deck_lists_and_switches_through_core_audio()
    {
        var (audio, fake, _) = Create();
        using var native = new PortableDeckNative(new AudioControl(), new MediaMonitor(NullLogger<MediaMonitor>.Instance), _ => null, mac: audio);

        Assert.Equal(5, native.Audio().Devices.Count);
        Assert.True(native.DefaultDevice("output:00-1B-66-AA-BB-CC:output"));
        Assert.Equal([("output", 57u)], fake.DefaultWrites);
        Assert.True(native.Device("output:BuiltInSpeakerDevice", 30, null));
        Assert.Equal(57u, fake.DefaultWrites.Single().Device);
        Assert.Equal((41u, "output", (int?)30, (bool?)null), fake.LevelWrites.Single());
    }

    [Fact]
    public void A_failed_listing_after_core_audio_answered_is_unavailable_not_the_system_output()
    {
        var (audio, fake, advance) = Create();
        using var native = new PortableDeckNative(new AudioControl(), new MediaMonitor(NullLogger<MediaMonitor>.Instance), _ => null, mac: audio);
        Assert.False(audio.HasAnswered);
        Assert.Equal(5, native.Audio().Devices.Count);
        Assert.True(audio.HasAnswered);

        // panic and "Mics off" must not take a list without microphones for the full one
        fake.Fail = true;
        advance(MacDeckAudio.CacheMs);
        var failed = native.Audio();
        Assert.False(failed.Available);
        Assert.Empty(failed.Devices);
        Assert.Null(native.MicrophoneMuted("input:BuiltInMicrophoneDevice"));
    }

    [Fact]
    public void A_push_to_talk_lookup_is_an_answer_too()
    {
        var (audio, fake, _) = Create();
        using var native = new PortableDeckNative(new AudioControl(), new MediaMonitor(NullLogger<MediaMonitor>.Instance), _ => null, mac: audio);

        // a hold on a saved microphone before any listing: a failed listing after it must not fall back to the output
        Assert.False(native.MicrophoneMuted("input:BuiltInMicrophoneDevice"));
        Assert.True(audio.HasAnswered);
        fake.Fail = true;
        Assert.False(native.Audio().Available);
    }

    [Fact]
    public void An_unreadable_microphone_mute_is_unknown_so_no_hold_starts_from_it()
    {
        var (audio, fake, _) = Create();
        fake.Devices[3] = fake.Devices[3] with { Muted = null };
        using var native = new PortableDeckNative(new AudioControl(), new MediaMonitor(NullLogger<MediaMonitor>.Instance), _ => null, mac: audio);

        Assert.Null(native.MicrophoneMuted("input:BuiltInMicrophoneDevice"));
        Assert.False(native.MicrophoneMuted("input:00-1B-66-AA-BB-CC:output"));
        // listed as muted: panic and "Mics off" still mute it, but never record it as open for "Unmute microphones"
        Assert.True(Assert.Single(audio.Read()!.Devices, d => d.Id == "input:BuiltInMicrophoneDevice").Muted);
    }

    [Fact]
    public void A_device_that_cannot_be_controlled_is_never_written()
    {
        var (audio, fake, _) = Create();
        fake.Devices.Add(new(95, "LG-HDMI-1-mic", "LG ULTRAWIDE", "input", false, 100, true, false));

        // push-to-talk and the mute buttons must not open a microphone that panic and "Mics off" leave out
        Assert.False(audio.Device("input:LG-HDMI-1-mic", null, false));
        Assert.False(audio.Device("output:LG-HDMI-1", 40, null));
        Assert.Null(audio.MicrophoneMuted("input:LG-HDMI-1-mic"));
        Assert.Empty(fake.LevelWrites);
        // it can still be made the default
        Assert.True(audio.DefaultDevice("output:LG-HDMI-1"));
    }

    [Theory]
    [InlineData(true, true, true, true, true)]      // both channels can be set
    [InlineData(true, true, false, false, true)]    // one channel, and it can be set
    [InlineData(false, true, true, true, true)]     // a channel that cannot be read is not written
    [InlineData(true, true, true, false, false)]    // one channel is fixed: the write would move the other, then fail
    [InlineData(true, false, true, true, false)]
    [InlineData(false, false, false, false, false)] // no channel to write
    public void The_channel_fallback_counts_only_when_every_channel_it_writes_can_be_set(bool read1, bool set1,
        bool read2, bool set2, bool expected) =>
        Assert.Equal(expected, MacDeckAudio.ChannelsSettable([(read1, set1), (read2, set2)]));
}
