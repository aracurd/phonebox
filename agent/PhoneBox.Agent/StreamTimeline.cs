namespace PhoneBox.Agent;

/// <summary>
/// Some players (Apple Music in a browser) put the whole listening session on one timeline instead of one per track:
/// the position is a clock that keeps counting across tracks, and the length is that position plus a roughly constant
/// amount, so it only ever grows and says nothing about the track. This notices such a timeline (the length rises
/// together with the position while playing) and then reports the position counted from where the current track began
/// (the position when its title changed) and no length at all. A player with a normal timeline is passed through untouched.
/// </summary>
internal sealed class StreamTimeline
{
    // a window is judged once the position has moved this far; the player updates its timeline only every ten seconds or so
    private const long WindowMs = 30_000;
    // a timeline that has not grown for this long while the position moved is a normal one after all
    private const long GiveUpMs = 180_000;
    // at a track change a session's clock goes on from where it was; this much leaves room for an estimated position
    private const long BackMs = 15_000, AheadMs = 30_000;
    // a position this small is the start of a track on any timeline
    private const long NearStartMs = 5_000;

    private string? _source;
    private (string? Title, string? Artist)? _track;
    private long _base, _refPos, _refDur, _lastPos;
    private bool _stream, _sawStart;

    /// <summary>What to add to a position on the track to get the player's own position (0 for a normal timeline).</summary>
    public long Base => _stream ? _base : 0;

    /// <summary>The player's timeline spans the whole session.</summary>
    public bool IsSession => _stream;

    /// <summary>The track's start was seen, so its position is right although the player gives no length. Not so for the
    /// track that was already playing when the agent first looked.</summary>
    public bool PositionKnown => _stream && _sawStart;

    /// <param name="gap">The player was not looked at for a while, so a new track may have begun long ago.</param>
    public (long PosMs, long DurMs) Apply(string source, (string? Title, string? Artist) track, long posMs, long durMs, bool playing, bool gap = false)
    {
        if (source != _source) { _source = source; _track = null; _stream = false; }
        if (track != _track)
        {
            // the clock jumped: another page of the same browser took over, with a timeline of its own, and its track may have
            // been playing for a while
            var goesOn = posMs >= _lastPos - BackMs && posMs <= _lastPos + AheadMs;
            _sawStart = _track is not null && !gap && (goesOn || posMs < NearStartMs);
            // (after a gap the session's clock may be far ahead, but it is never behind)
            if (_stream && (posMs < _lastPos - BackMs || (!gap && !goesOn))) _stream = false;
            _track = track;
            _base = posMs;
            if (!_stream) { _refPos = posMs; _refDur = durMs; }
        }
        else if (playing)
        {
            var dPos = posMs - _refPos;
            if (dPos < 0) { _refPos = posMs; _refDur = durMs; } // a seek back: measure again from here
            else if (dPos >= WindowMs)
            {
                var dDur = durMs - _refDur;
                if (dDur >= dPos * 0.6)
                {
                    _stream = true;
                    _refPos = posMs;
                    _refDur = durMs;
                }
                else if (!_stream)
                {
                    _refPos = posMs;
                    _refDur = durMs;
                }
                else if (dPos >= GiveUpMs && dDur <= dPos * 0.05)
                {
                    _stream = false;
                    _refPos = posMs;
                    _refDur = durMs;
                }
            }
        }
        _lastPos = posMs;
        return _stream ? (Math.Max(0, posMs - _base), 0) : (posMs, durMs);
    }
}

/// <summary>
/// One <see cref="StreamTimeline"/> per player, shared by everything that reads the timelines (Now playing and the
/// Control Deck), so both show the same position and a seek is counted from the start of the track it goes to.
/// </summary>
internal sealed class StreamTimelines
{
    private const int MaxPlayers = 32;
    private const long GapMs = 10_000; // both readers look every second or two while they are in use

    public static readonly StreamTimelines Shared = new();

    private readonly object _gate = new();
    private readonly Dictionary<string, (StreamTimeline Timeline, long Seen)> _players = [];

    /// <param name="PosMs">The position on the track, 0 when it is not known.</param>
    /// <param name="DurMs">The track's length, 0 when the player gives none.</param>
    /// <param name="PositionKnown">There is no length, but the position is right.</param>
    public readonly record struct Reading(long PosMs, long DurMs, bool PositionKnown);

    public Reading Read(string source, string? title, string? artist, long posMs, long durMs, bool playing, long? nowMs = null)
    {
        lock (_gate)
        {
            if (!_players.TryGetValue(source, out var p))
            {
                if (_players.Count >= MaxPlayers) _players.Remove(_players.MinBy(x => x.Value.Seen).Key);
                p.Timeline = new StreamTimeline();
            }
            var now = nowMs ?? Environment.TickCount64;
            var gap = now - p.Seen > GapMs;
            _players[source] = (p.Timeline, now);
            // not the album: one that arrives a moment after the title would move the start of the track
            var (pos, dur) = p.Timeline.Apply(source, (title, artist), posMs, durMs, playing, gap);
            // a track whose start nobody saw has no position to show, like one from a player without a timeline
            if (p.Timeline.IsSession && !p.Timeline.PositionKnown) pos = 0;
            return new(pos, dur, p.Timeline.PositionKnown);
        }
    }

    /// <summary>Where the player's current track starts on its own timeline.</summary>
    public long StartOf(string source)
    {
        lock (_gate) return _players.TryGetValue(source, out var p) ? p.Timeline.Base : 0;
    }
}
