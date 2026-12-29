namespace CouchDebrief.RocketLeague;

/// <summary>
/// Follows the game's events to know which "match" is really a saved replay on screen. A replay says ReplayCreated, without a guid, then
/// starts as the match it was recorded from. Each jump in it ends that match and starts it again. In doubt it is a real match.
/// When a match follows by itself, MatchDestroyed has the guid of the next one, and the next one's MatchCreated has none.
/// <paramref name="clock"/> is any time that only goes forward. Call everything on one thread.
/// </summary>
public sealed class MatchTracker(Func<TimeSpan>? clock = null)
{
    /// <summary>A replay starts at most this long after ReplayCreated or after a jump (the real game: about 0.4 s). A match that starts later
    /// is a real one, even with the same guid: the player can leave a match, watch what was saved of it, and go back in.</summary>
    public static readonly TimeSpan ReplayStarts = TimeSpan.FromSeconds(5);

    readonly Func<TimeSpan> _clock = clock ?? (() => TimeSpan.FromMilliseconds(Environment.TickCount64));
    string? _match; // the running one; a saved replay counts too, with the same guid as Viewing
    TimeSpan? _replayUntil; // until then, a match that starts can be the replay
    TimeSpan? _left; // when the player left a real match

    /// <summary>The match of the saved replay on screen. It stays through a jump.</summary>
    public string? Viewing { get; private set; }

    /// <summary>The connection is gone: what comes next may have gaps.</summary>
    public void Lost()
    {
        _match = Viewing = null;
        _replayUntil = _left = null;
    }

    public void On(StatsApiEvent news)
    {
        var (guid, now) = (news.MatchGuid, _clock());
        switch (news.Kind)
        {
            case StatsApiEventKind.MatchCreated or StatsApiEventKind.MatchInitialized:
                // the second start event of the same match, or the one without its guid
                if (guid == _match || guid.Length == 0 && _match is not null && _match != Viewing) break;
                var replay = guid.Length > 0 && now <= _replayUntil && (Viewing is null || guid == Viewing); // every offline match has the empty guid
                (_match, Viewing, _replayUntil) = (guid, replay ? guid : null, null);
                break;
            case StatsApiEventKind.MatchDestroyed when _match is not null && _match == Viewing && (guid == _match || guid.Length == 0):
                (_match, _replayUntil) = (null, now + ReplayStarts); // a jump, or the player left the replay
                break;
            case StatsApiEventKind.MatchDestroyed when _match is not null && guid != _match:
                (_match, Viewing, _replayUntil) = (guid, null, null); // the next one is about to start
                break;
            case StatsApiEventKind.MatchDestroyed when guid != Viewing: // also when its start was not seen
                (_match, Viewing, _replayUntil, _left) = (null, null, null, now);
                break;
            case StatsApiEventKind.ReplayCreated:
                // Not known: does it also come when the player saves, during a match or on leaving it? That is no replay on screen.
                if (_match is not null && _match != Viewing || now - _left < ReplayStarts) break;
                (_match, Viewing, _replayUntil) = (null, null, now + ReplayStarts);
                break;
        }
    }
}
