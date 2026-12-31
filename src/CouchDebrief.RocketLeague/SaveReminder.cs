using CouchDebrief.Core;

namespace CouchDebrief.RocketLeague;

/// <summary>What the reminder shows.</summary>
public enum ReminderShows { Nothing, SaveIt, GotIt }

/// <summary>
/// Decides when the coach asks for the replay: match events and new replay files in, one thing to show out. It has no clock, socket
/// or window of its own. <paramref name="after"/> runs an action once, after a wait.
/// <paramref name="matches"/> knows which "match" is a saved replay on screen; it hears every event given to this.
/// Call everything on one thread.
/// </summary>
public sealed class SaveReminder(Action<Action, TimeSpan> after, MatchTracker matches, Func<DateTime>? utcNow = null)
{
    /// <summary>A file written at the end of the match gets this long before the reminder shows.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(2);
    /// <summary>A file this soon after leaving belongs to the match just left.</summary>
    public static readonly TimeSpan AfterLeaving = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan GotItFor = TimeSpan.FromSeconds(1.5);
    static readonly TimeSpan Slack = TimeSpan.FromSeconds(2); // file times are coarse

    sealed class Match(string guid, DateTime startUtc)
    {
        public readonly string Guid = guid;
        public readonly DateTime StartUtc = startUtc;
        public bool Saved, Left;
        public bool Ended; // with a winner: no contest gets no reminder
    }

    readonly Func<DateTime> _utcNow = utcNow ?? (() => DateTime.UtcNow);
    Match? _match; // null: no match, or one whose start was not seen
    Match? _justLeft; // for AfterLeaving; the next match may have started

    public ReminderShows Shows { get; private set; }
    /// <summary>False after a <see cref="Reset"/>, until the next match starts.</summary>
    public bool FollowsMatch => _match is not null;
    /// <summary><see cref="Shows"/> changed.</summary>
    public event Action? Changed;

    public void On(StatsApiEvent news)
    {
        matches.On(news);
        switch (news.Kind)
        {
            case StatsApiEventKind.MatchCreated or StatsApiEventKind.MatchInitialized: Started(news.MatchGuid); break;
            case StatsApiEventKind.MatchEnded: Ended(news.MatchGuid, news.WinnerTeamNum); break;
            case StatsApiEventKind.MatchDestroyed: Left(news.MatchGuid); break;
        }
    }

    /// <summary>A new replay file showed up, last written at this time. One written before the match is not its replay: the player renamed
    /// an old one, or a sync tool put it back.</summary>
    public void FileLanded(DateTime writtenUtc)
    {
        if ((_justLeft ?? _match) is not { Saved: false } match || writtenUtc < match.StartUtc - Slack) return;
        match.Saved = true;
        if (match == _justLeft)
        {
            if (match.Guid == _match?.Guid) _match.Saved = true; // the player is back in it
            return;
        }
        if (Shows != ReminderShows.SaveIt) return;
        Show(ReminderShows.GotIt);
        after(() => { if (Shows == ReminderShows.GotIt) Show(ReminderShows.Nothing); }, GotItFor);
    }

    /// <summary>The game closed, the connection is gone, or the player turned the reminder off: what comes next may have gaps.</summary>
    public void Reset()
    {
        _match = _justLeft = null;
        Show(ReminderShows.Nothing);
    }

    void Started(string guid)
    {
        if (guid.Length == 0 || guid == matches.Viewing || _match is { Left: false } now && guid == now.Guid) return; // offline, a saved replay, or the second start event
        _match = _match is { } left && guid == left.Guid ? new(guid, left.StartUtc) { Saved = left.Saved } : new(guid, _utcNow()); // back in the match just left, or a new one
        Show(ReminderShows.Nothing);
    }

    void Ended(string guid, int? winner)
    {
        if (_match is not { Left: false } match || guid != match.Guid || winner is null or < 0) return;
        match.Ended = true;
        if (match.Saved) return;
        after(() =>
        {
            if (match == _match && !match.Left && !match.Saved) Show(ReminderShows.SaveIt);
        }, Grace);
    }

    void Left(string guid)
    {
        if (_match is not { Left: false } match) return;
        // When the next match starts by itself, the event that ends this one carries the next one's guid. During play it may be a late event of another match.
        if (guid.Length > 0 && guid != match.Guid && !match.Ended) return;
        match.Left = true;
        _justLeft = match;
        Show(ReminderShows.Nothing);
        after(() => { if (match == _justLeft) _justLeft = null; }, AfterLeaving); // a later file is not from this match
    }

    void Show(ReminderShows what)
    {
        if (Shows == what) return;
        Shows = what;
        Changed?.Invoke();
    }

    /// <summary>The coach's line. The first words are the thing to do, so a glance is enough.</summary>
    public static string Line(ReminderShows what, CoachId coach, PlayerPronouns player) => what switch
    {
        ReminderShows.SaveIt => "Save the replay before you leave" + coach switch
        {
            CoachId.Marzipan => ", please.",
            CoachId.Jason => CoachPrompt.SaysBro(player) ? ", bro." : ", okay?",
            CoachId.Vanessa => player switch { PlayerPronouns.He => ", king.", PlayerPronouns.They => ", superstar.", _ => ", queen." },
            CoachId.Yuki => ". Not that I care.",
            CoachId.Tm8 => ", goldfish.",
            _ => ", butterfingers.",
        },
        ReminderShows.GotIt => "Got it.",
        _ => "",
    };
}
