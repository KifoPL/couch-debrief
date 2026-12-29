using CouchDebrief.Core;

namespace CouchDebrief.RocketLeague;

/// <summary>What the reminder window shows.</summary>
public enum ReminderShows { Nothing, SaveIt, GotIt, TooLate }

/// <summary>
/// Decides when the coach asks for the replay: match events and new replay files in, one thing to show out. It has no clock, socket
/// or window of its own. <paramref name="after"/> runs an action once, after a wait.
/// Call everything on one thread.
/// </summary>
public sealed class SaveReminder(Action<Action, TimeSpan> after, Func<DateTime>? utcNow = null)
{
    /// <summary>A file written at the end of the match gets this long before the reminder shows.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(2);
    /// <summary>A file this soon after leaving belongs to the match just left.</summary>
    public static readonly TimeSpan AfterLeaving = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan GotItFor = TimeSpan.FromSeconds(1.5);
    public static readonly TimeSpan TooLateFor = TimeSpan.FromSeconds(6);

    /// <summary>A file this soon before leaving came with the leaving: the file and the event take different ways here, so either can be first.</summary>
    public static readonly TimeSpan NextToLeaving = TimeSpan.FromSeconds(1);
    static readonly TimeSpan Slack = TimeSpan.FromSeconds(2); // file times are coarse

    sealed class Match(string guid, DateTime startUtc)
    {
        public readonly string Guid = guid;
        public readonly DateTime StartUtc = startUtc;
        public bool Saved, JustSaved, Left, Reminded;
        public bool Ended; // with a winner: no contest gets no reminder
    }

    readonly Func<DateTime> _utcNow = utcNow ?? (() => DateTime.UtcNow);
    Match? _match; // null: no match, or one whose start was not seen
    Match? _justLeft; // for AfterLeaving; the next match may have started
    string? _viewing; // the match of the saved replay on screen

    /// <summary>True: the game writes the file only when the player leaves, so the score screen is too early to know. Not seen in the real
    /// game so far: the one save measured (2026-12-29) was written at once. Learned from the first
    /// file that lands after leaving, dropped at the first one that lands well before. The app keeps it in the settings.</summary>
    public bool LandsOnLeave { get; set; }
    public ReminderShows Shows { get; private set; }
    /// <summary><see cref="Shows"/> changed.</summary>
    public event Action? Changed;

    public void On(StatsApiEvent news)
    {
        switch (news.Kind)
        {
            case StatsApiEventKind.MatchCreated or StatsApiEventKind.MatchInitialized: Started(news.MatchGuid); break;
            case StatsApiEventKind.MatchEnded: Ended(news.MatchGuid, news.WinnerTeamNum); break;
            case StatsApiEventKind.MatchDestroyed: Left(news.MatchGuid); break;
            case StatsApiEventKind.ReplayCreated: Viewing(news.MatchGuid); break;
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
            if (match == _match) LandsOnLeave |= match.Reminded;
            else if (match.Guid == _match?.Guid) _match.Saved = true; // the player is back in it
            return;
        }
        Show(Shows == ReminderShows.SaveIt ? ReminderShows.GotIt : ReminderShows.Nothing);
        if (Shows == ReminderShows.GotIt) HideAfter(GotItFor);
        match.JustSaved = true;
        after(() =>
        {
            match.JustSaved = false;
            if (match == _match && !match.Left) LandsOnLeave = false;
        }, NextToLeaving);
    }

    /// <summary>The game closed, the connection is gone, or the player turned the reminder off: what comes next may have gaps.</summary>
    public void Reset()
    {
        _match = _justLeft = null;
        _viewing = null;
        Show(ReminderShows.Nothing);
    }

    void Started(string guid)
    {
        if (guid.Length == 0 || guid == _viewing || _match is { Left: false } now && guid == now.Guid) return; // offline, a saved replay, or the second start event
        _match = _match is { } left && guid == left.Guid ? new(guid, left.StartUtc) { Saved = left.Saved } : new(guid, _utcNow()); // back in the match just left, or a new one
        Show(ReminderShows.Nothing);
    }

    void Viewing(string guid)
    {
        _viewing = guid;
        if (guid != _match?.Guid) return;
        _match = null;
        Show(ReminderShows.Nothing);
    }

    void Ended(string guid, int? winner)
    {
        if (_match is not { Left: false } match || guid != match.Guid || winner is null or < 0) return;
        match.Ended = true;
        if (match.Saved || LandsOnLeave) return;
        after(() =>
        {
            if (match != _match || match.Left || match.Saved) return;
            match.Reminded = true;
            Show(ReminderShows.SaveIt);
        }, Grace);
    }

    void Left(string guid)
    {
        if (guid == _viewing) _viewing = null;
        if (_match is not { Left: false } match) return;
        // When the next match starts by itself, the event that ends this one carries the next one's guid. During play it may be a late event of another match.
        if (guid.Length > 0 && guid != match.Guid && !match.Ended) return;
        match.Left = true;
        _justLeft = match;
        if (match is { JustSaved: true, Reminded: true }) LandsOnLeave = true;
        Show(ReminderShows.Nothing);
        after(() =>
        {
            if (match != _justLeft) return;
            _justLeft = null; // a later file is not from this match
            // Without LandsOnLeave the coach already asked, on the score screen.
            if (match != _match || !match.Ended || match.Saved || !LandsOnLeave) return;
            Show(ReminderShows.TooLate);
            HideAfter(TooLateFor);
        }, AfterLeaving);
    }

    void HideAfter(TimeSpan wait)
    {
        var shown = Shows;
        after(() => { if (Shows == shown) Show(ReminderShows.Nothing); }, wait);
    }

    void Show(ReminderShows what)
    {
        if (Shows == what) return;
        Shows = what;
        Changed?.Invoke();
    }

    /// <summary>The coach's line. The first words are the thing to do, so a glance is enough.</summary>
    public static string Line(ReminderShows what, CoachTone tone) => (what, tone) switch
    {
        (ReminderShows.SaveIt, CoachTone.Gentle) => "Save the replay before you leave, please.",
        (ReminderShows.SaveIt, CoachTone.Savage) => "Save the replay before you leave, goldfish.",
        (ReminderShows.SaveIt, _) => "Save the replay before you leave, butterfingers.",
        (ReminderShows.GotIt, _) => "Got it.",
        (ReminderShows.TooLate, CoachTone.Gentle) => "No replay from that one. Try to save the next one.",
        (ReminderShows.TooLate, CoachTone.Savage) => "No replay from that one. Save the next one, goldfish.",
        (ReminderShows.TooLate, _) => "No replay from that one. Save the next one, butterfingers.",
        _ => "",
    };
}
