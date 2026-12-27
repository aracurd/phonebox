using Windows.Media.Control;

namespace PhoneBox.Agent;

/// <summary>Watches and controls the current Windows media session (Spotify, browsers, ...).</summary>
public sealed class MediaMonitor(ILogger<MediaMonitor> log, ConfigStore? config = null) : BackgroundService
{
    private GlobalSystemMediaTransportControlsSessionManager? _mgr;
    private volatile MediaSnapshot? _snap;
    private readonly MediaArtworkCache _art = new();
    private readonly SemaphoreSlim _pollGate = new(1, 1);
    private readonly object _selectGate = new();
    private GlobalSystemMediaTransportControlsSession? _observed;
    private volatile GlobalSystemMediaTransportControlsSession? _control;
    private long _revision;
    // the player picked by a swipe on Now Playing (its app id); null: Windows' current one
    private volatile string? _selected;

    public AlbumArt? Art => _art.Current;

    // which apps count (Settings › Now playing, #1826): read on every reading, so a change applies within a second
    private MediaAppsConfig? Apps => config?.Get().MediaApps;
    private static (string Key, string Name) Of(GlobalSystemMediaTransportControlsSession s) =>
        (s.SourceAppUserModelId, MediaAppName.Friendly(s.SourceAppUserModelId));

    /// <summary>Whether an app (its media session's id) counts for Now playing.</summary>
    internal bool Counts(string id) => MediaApps.Counts(Apps, id, MediaAppName.Friendly(id));

    /// <summary>The apps with a media session now, for Settings to offer (GET /api/media/apps, local only).</summary>
    public IReadOnlyList<(string Key, string Name)> Players()
    {
        try { return _mgr?.GetSessions().Select(Of).DistinctBy(p => p.Key).ToList() ?? []; }
        catch (Exception ex) { log.LogDebug("media players: {Msg}", ex.Message); return []; }
    }
    public MediaSnapshot? Snapshot() => _snap;
    /// <summary>The same as Snapshot here: Windows hears about changes, it does not poll (see Unix/MediaMonitor).</summary>
    public MediaSnapshot? Peek() => _snap;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    if (_mgr is null)
                    {
                        _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                        _mgr.CurrentSessionChanged += SessionChanged;
                    }
                    await Poll(ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    log.LogDebug("media: {Msg}", ex.Message);
                    _snap = null;
                }
                await Task.Delay(1000, ct);
            }
        }
        finally
        {
            if (_mgr is not null) _mgr.CurrentSessionChanged -= SessionChanged;
            Observe(null);
            _art.Clear();
        }
    }

    private void SessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args) => Interlocked.Increment(ref _revision);
    private void PropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) => Interlocked.Increment(ref _revision);
    private void Observe(GlobalSystemMediaTransportControlsSession? session)
    {
        if (ReferenceEquals(session, _observed)) return;
        if (_observed is not null) _observed.MediaPropertiesChanged -= PropertiesChanged;
        _observed = session;
        if (_observed is not null) _observed.MediaPropertiesChanged += PropertiesChanged;
    }

    private async Task Poll(CancellationToken ct = default)
    {
        await _pollGate.WaitAsync(ct);
        var before = _snap;
        try { await PollCore(ct); }
        finally
        {
            _pollGate.Release();
            // a new track, a pause or a seek reaches the phone now, not at its next whole-second state
            if (StateSignal.MediaChanged(before, _snap)) StateSignal.Poke();
        }
    }

    /// <summary>The player Now playing follows: the one picked by a swipe while it is still there, else Windows' current one.</summary>
    private GlobalSystemMediaTransportControlsSession? Shown()
    {
        if (_mgr is null) return null;
        var apps = Apps;
        var current = _mgr.GetCurrentSession();
        // every app counts and nothing is swiped: Windows' current session itself, the same path as before #1826
        if (!MediaApps.Filters(apps) && _selected is null) return current;
        var all = _mgr.GetSessions().ToList();
        // the current session is the one returned where it is the pick: two sessions can share an app id, and Observe
        // compares by reference
        var i = MediaApps.Pick(apps, all.Select(Of).ToList(), _selected, current is null ? null : Of(current));
        var picked = i == MediaApps.CurrentOne ? current : i >= 0 ? all[i] : null;
        // the picked player closed, or no longer counts: back to Windows' choice among the ones that do
        if (_selected is { } id && picked?.SourceAppUserModelId != id) _selected = null;
        return picked; // null while only apps that don't count play: as if nothing played
    }

    /// <summary>The media sessions of the apps that count, in Windows' order.</summary>
    private List<GlobalSystemMediaTransportControlsSession> Counted()
    {
        var apps = Apps;
        return _mgr?.GetSessions().Where(x => MediaApps.Counts(apps, x.SourceAppUserModelId, MediaAppName.Friendly(x.SourceAppUserModelId))).ToList() ?? [];
    }

    /// <summary>Shows the next (step 1) or previous (step -1) player that has a media session, in Windows' order.</summary>
    public async Task<bool> Select(int step)
    {
        if (_mgr is null) return false;
        string target;
        string? previous;
        lock (_selectGate)
        {
            var all = Counted(); // a swipe steps over the apps that don't count
            if (all.Count < 2) return false;
            var now = Shown();
            var i = Math.Max(0, all.FindIndex(x => x.SourceAppUserModelId == now?.SourceAppUserModelId));
            previous = _selected;
            target = all[((i + Math.Sign(step == 0 ? 1 : step)) % all.Count + all.Count) % all.Count].SourceAppUserModelId;
            _selected = target;
        }
        Interlocked.Increment(ref _revision);
        try { await Poll(); }
        catch
        {
            // the new player could not be read: keep the pair that is published (snapshot A, controls A)
            lock (_selectGate) { if (_selected == target) _selected = previous; }
            return false;
        }
        if (_snap?.SourceId != target)
        {
            // the snapshot did not switch to the picked player: do not leave the controls on another one
            lock (_selectGate) { if (_selected == target) _selected = previous; }
            return false;
        }
        return true;
    }

    private async Task PollCore(CancellationToken ct)
    {
        var s = Shown();
        Observe(s);
        if (s is null) { _snap = null; _control = null; _art.Clear(); return; }
        var revision = Interlocked.Read(ref _revision);

        var props = await s.TryGetMediaPropertiesAsync();
        var pb = s.GetPlaybackInfo();
        var tl = s.GetTimelineProperties();
        var playing = pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

        // the title and the timeline are read together, before the artwork can take a while
        var sampledAt = System.Diagnostics.Stopwatch.GetTimestamp();
        var rate = MediaTimeline.NormalizePlaybackRate(pb.PlaybackRate);
        var elapsedMs = tl.LastUpdatedTime.Year > 2000
            ? (DateTimeOffset.Now - tl.LastUpdatedTime).TotalMilliseconds
            : 0;
        var durMs = (long)Math.Max(0, (tl.EndTime - tl.StartTime).TotalMilliseconds);
        var posMs = MediaTimeline.AdvancePositionMs((long)tl.Position.TotalMilliseconds, elapsedMs, playing, rate, durMs);
        var timeline = StreamTimelines.Shared.Read(s.SourceAppUserModelId, props.Title, props.Artist, posMs, durMs, playing);

        var key = $"{s.SourceAppUserModelId}|{props.Title}|{props.Artist}";
        // Refresh after metadata events and while a new track's thumbnail is still settling.
        try
        {
            await _art.UpdateAsync(key, revision, props.Thumbnail is { } thumb ? async token =>
            {
                using var stream = await thumb.OpenReadAsync();
                if (stream.Size > 8 * 1024 * 1024) return null;
                using var ms = new MemoryStream();
                await stream.AsStreamForRead().CopyToAsync(ms, token);
                return ms.Length > 0 ? new AlbumArt(ms.ToArray(), string.IsNullOrEmpty(stream.ContentType) ? "image/png" : stream.ContentType) : null;
            } : null, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { log.LogDebug("cover art: {Msg}", ex.Message); }

        var players = Counted(); // for the "1 / 2" on Now playing and its swipe: the apps that count

        _control = s; // the session Control/PauseAsync use is published with the snapshot that describes it
        _snap = new MediaSnapshot(
            App: MediaAppName.Friendly(s.SourceAppUserModelId),
            Title: props.Title ?? "",
            Artist: props.Artist ?? "",
            Album: props.AlbumTitle ?? "",
            Playing: playing,
            PosMs: timeline.PosMs,
            DurMs: timeline.DurMs,
            ArtId: Art is null ? 0 : _art.Id,
            CanSeek: pb.Controls.IsPlaybackPositionEnabled,
            PlaybackRate: rate)
        {
            PosKnown = timeline.PositionKnown,
            SampledAt = sampledAt, SourceId = s.SourceAppUserModelId,
            Players = players.Count, PlayerIndex = Math.Max(0, players.FindIndex(x => x.SourceAppUserModelId == s.SourceAppUserModelId)),
        };
    }

    public async Task<bool> Control(string action, long? ms)
    {
        var s = _control;
        if (s is null)
        {
            // No session: send the media key instead (wakes up Spotify, for example). Not while only apps that don't count
            // have one: Windows would hand the key to one of them.
            if (action == "playpause" && MediaApps.MediaKeyAllowed(Apps, Players())) { Keys.Tap(Keys.VK_MEDIA_PLAY_PAUSE); return true; }
            return false;
        }
        var ok = action switch
        {
            "playpause" => await s.TryTogglePlayPauseAsync(),
            "next" => await s.TrySkipNextAsync(),
            "prev" => await s.TrySkipPreviousAsync(),
            "seek" when ms is { } m => await s.TryChangePlaybackPositionAsync(TimeSpan.FromMilliseconds(m + StreamTimelines.Shared.StartOf(s.SourceAppUserModelId)).Ticks),
            _ => false,
        };
        try { await Poll(); } catch { }
        return ok;
    }

    public async Task<bool> PauseAsync()
    {
        var s = _control;
        if (s is null || s.GetPlaybackInfo().PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            return false;
        var ok = await s.TryPauseAsync();
        try { await Poll(); } catch { }
        return ok;
    }
}
