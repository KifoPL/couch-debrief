namespace CouchDebrief.RocketLeague;

/// <summary>
/// Follows the game's events to know if the player may be in a match, and which "match" is really a saved replay on screen. A replay says
/// ReplayCreated, without a guid, then starts as the match it was recorded from. Each jump in it ends that match and starts it again.
/// In doubt it is a real match: a command must never reach the game during one.
/// When a match follows by itself, MatchDestroyed has the guid of the next one, and the next one's MatchCreated has none.
/// <paramref name="clock"/> is any time that only goes forward. Call everything on one thread.
/// </summary>
public sealed class MatchTracker(Func<TimeSpan>? clock = null)
{
    /// <summary>A replay starts at most this long after ReplayCreated or after a jump (the real game: about 0.4 s). A match that starts later
    /// is a real one, even with the same guid: the player can leave a match, watch what was saved of it, and go back in.</summary>
    public static readonly TimeSpan ReplayStarts = TimeSpan.FromSeconds(5);

    readonly Func<TimeSpan> _clock = clock ?? (() => TimeSpan.FromMilliseconds(Environment.TickCount64));
    bool _known; // false: a match may have started before the first event
    string? _match; // the running one; a saved replay counts too, with the same guid as Viewing
    TimeSpan? _replayUntil; // until then, a match that starts can be the replay
    TimeSpan? _left; // when the player left a real match
    string _leftMatch = ""; // and which one, when known
    string? _expected; // the only match that can be the replay now opening; null: any
    bool _over; // the running match has ended: its score screen is on

    /// <summary>The match of the saved replay on screen. It stays through a jump.</summary>
    public string? Viewing { get; private set; }
    /// <summary>A saved replay is on screen now: it has started, and nothing else has.</summary>
    public bool Watching => _match is not null && _match == Viewing;
    /// <summary>The score screen counts too: the game would leave the match without asking.</summary>
    public bool MayBeInMatch => !_known || _match is not null && !Watching;
    /// <summary>No match is known to be on, but one that began before the connection could be.</summary>
    public bool CannotTell => !_known && (_match is null || Watching);
    /// <summary>The replay file the app asked the game to open, and the match in it when known. Its ReplayCreated is no save, even right
    /// after a match, and only that match is the replay.</summary>
    public (string Path, string? Match)? Asked { get; set; }

    /// <summary>The file and the live events may write the same guid in another way.</summary>
    static bool IsSame(string a, string b) =>
        a.Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).SequenceEqual(b.Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant));

    /// <summary>The connection is up. <paramref name="justStarted"/>: the game started so recently that no match can be on yet.</summary>
    public void Connected(bool justStarted) => _known |= justStarted;

    /// <summary>The connection is gone: what comes next may have gaps.</summary>
    public void Lost()
    {
        _known = _over = false;
        _match = Viewing = null;
        _replayUntil = _left = null;
        _leftMatch = "";
    }

    public void On(StatsApiEvent news)
    {
        var (guid, now) = (news.MatchGuid, _clock());
        switch (news.Kind)
        {
            case StatsApiEventKind.MatchCreated or StatsApiEventKind.MatchInitialized:
                // the second start event of the same match, or the one without its guid
                if (guid == _match || guid.Length == 0 && _match is not null && _match != Viewing) break;
                var replay = guid.Length > 0 // every offline match has the empty one
                    && now <= _replayUntil && (Viewing is null || guid == Viewing) && (_expected is null || IsSame(guid, _expected));
                _known |= !replay; // a replay does not prove that no match was on before the connection; its end does
                (_match, Viewing, _replayUntil, _over) = (guid, replay ? guid : null, null, false);
                break;
            case StatsApiEventKind.MatchEnded or StatsApiEventKind.PodiumStart:
                if (!_known) _match ??= guid; // its start was not seen, but now it has a name
                _over |= guid == _match;
                break;
            case StatsApiEventKind.MatchDestroyed when Watching && (guid == _match || guid.Length == 0):
                (_known, _match, _replayUntil) = (true, null, now + ReplayStarts); // a jump, or the player left the replay
                break;
            case StatsApiEventKind.MatchDestroyed when _match is not null && guid != _match:
                if (!Watching && !_over) break; // during play: a late event of another match
                (_known, _match, Viewing, _replayUntil, _over) = (true, guid, null, null, false); // the next one is about to start
                break;
            case StatsApiEventKind.MatchDestroyed when guid != Viewing:
                _leftMatch = _match ?? _leftMatch;
                // Without a match that we know of, this can be the end of one that names the next.
                (_known, _match, Viewing, _replayUntil, _left, _over) = (_known || _match is not null, null, null, null, now, false);
                break;
            case StatsApiEventKind.ReplayCreated:
                // It did not come when the player saved in a match (tried twice). If it ever does, that is no replay on screen.
                if (_match is not null && _match != Viewing) break;
                (_match, Viewing, _replayUntil) = (null, null, now + ReplayStarts);
                // Right after a match it is "View now" on the score screen, which opens that match. Any other one that starts is live.
                _expected = ReplayOpener.IsSame(Asked?.Path, news.FileName) ? Asked?.Match : now - _left < ReplayStarts ? _leftMatch : null;
                break;
        }
    }
}
