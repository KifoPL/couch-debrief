using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.ViewModels;

/// <summary>An earlier session in the conversation: a button with its name and record. Closed it is one pile, open its bubbles stand under it.</summary>
public sealed partial class TalkSession(DateTime start) : TalkItem(("session", start), start)
{
    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Record { get; set; } = "";
    /// <summary>The last games' results, on the pile.</summary>
    [ObservableProperty] public partial IReadOnlyList<ResultDot> Results { get; set; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Piled))] public partial bool Open { get; set; }
    public bool Piled => !Open;
    /// <summary>"1 new" while a replay saved late is in here unseen.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNews))] public partial string News { get; set; } = "";
    public bool HasNews => News.Length > 0;
    [ObservableProperty] public partial string Name { get; set; } = "";
}

/// <summary>The button above the newest pile. The sessions before it open above this button.</summary>
public sealed partial class TalkOlder() : TalkItem("older", DateTime.MinValue)
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Label))] public partial bool Open { get; set; }
    public string Label => Open ? "Hide older chat" : "Show older chat";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNews))] public partial string News { get; set; } = "";
    public bool HasNews => News.Length > 0;
}

/// <summary>Earlier sessions fold away when a new one starts; a replay saved late goes to its own place and says so.</summary>
public partial class MainViewModel
{
    /// <summary>Two games further apart than this are two sessions, also when nothing on file says so.</summary>
    static readonly TimeSpan NewSession = TimeSpan.FromHours(4);

    /// <summary>The whole conversation, also what is folded away. <see cref="Talk"/> is what shows.</summary>
    List<TalkItem> _all = [];
    readonly HashSet<DateTime> _open = [];
    bool _olderOpen;
    DateTime? _foldedAt;
    /// <summary>He was still writing about the last session when this one started: that one stays open until something is said in this one.</summary>
    bool _lingers;
    List<(DateTime Start, List<TalkItem> Items)> _older = [];

    [RelayCommand] void ToggleOlder() { _olderOpen = !_olderOpen; if (!_olderOpen) _open.Clear(); SyncTalk(); }
    [RelayCommand]
    void ToggleSession(TalkSession s)
    {
        if (!_open.Remove(s.At)) _open.Add(s.At);
        SyncTalk();
    }

    // ---- A replay saved late ----

    readonly HashSet<ReplayEntry> _placed = [];
    /// <summary>The games that went in between older ones and that the player has not seen there yet.</summary>
    readonly List<TalkTake> _unseen = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLateLine))] public partial string LateLine { get; private set; } = "";
    public bool HasLateLine => LateLine.Length > 0;
    /// <summary>The view brings this bubble into sight.</summary>
    public event Action<TalkItem>? Reveal;

    /// <summary>A game read just now that did not come in at the end: one played after it was saved before it, or it is from before this session.</summary>
    void MarkLate(List<TalkItem> all)
    {
        var takes = all.OfType<TalkTake>().ToList();
        foreach (var t in takes.Where(t => t.Entry is { FromHistory: false, Reading: false, Game: not null } && Replays.Contains(t.Entry) && _placed.Add(t.Entry)))
        {
            if (t.At < SessionStart || takes.Any(o => o != t && o.Entry.Game is not null && o.At > t.At && o.Entry.Saved < t.Entry.Saved)) { t.JustAdded = true; _unseen.Add(t); }
            else if (_unseen.Count == 0) foreach (var o in takes) o.JustAdded = false; // the next game came in as usual
        }
        _unseen.RemoveAll(t => !takes.Contains(t));
    }

    /// <summary>It is on screen now.</summary>
    public void Saw(TalkItem item)
    {
        if (item is TalkTake t && _unseen.Remove(t)) SyncTalk();
    }

    /// <summary>Goes to the newest of the games that were added, and opens the session it is in.</summary>
    [RelayCommand]
    void ShowLate()
    {
        if (_unseen.LastOrDefault() is not { } t) return;
        _unseen.Clear();
        if (_older.Where(s => s.Items.Contains(t)).Select(s => (DateTime?)s.Start).FirstOrDefault() is { } start)
        {
            _olderOpen |= start != _older[^1].Start;
            _open.Add(start);
        }
        SyncTalk();
        Reveal?.Invoke(t);
    }

    static string NewsOf(int n) => n == 0 ? "" : $"{n} new";

    // ---- Sessions ----

    /// <summary>The conversation by session, oldest first. What is said after a session, until the next one starts, belongs to it.</summary>
    List<(DateTime Start, List<TalkItem> Items)> BySession(IEnumerable<TalkItem> all)
    {
        var summed = Debriefs.Sessions();
        // The log starts late when the app did: a start inside a session on file is not a new one.
        var starts = PlaySessions.Select(p => p.Start).Where(p => !summed.Any(s => s.Start < p && p <= s.End)).Concat(summed.Select(s => s.Start));
        if (SessionStart is { } now) starts = starts.Where(s => s < now).Append(now);
        List<DateTime> order = [.. starts.Distinct().Order()];
        var groups = new List<(DateTime Start, List<TalkItem> Items)>();
        var guessed = new List<int>();
        DateTime? of = null, lastGame = null;
        foreach (var t in all)
        {
            var start = order.FindLast(s => s <= t.At); // MinValue: from before anything on file
            var gap = t is TalkTake && t.At - lastGame > NewSession;
            if (groups.Count == 0 || start != of || gap && start != SessionStart)
            {
                var guess = start == of || start == default;
                if (guess) guessed.Add(groups.Count);
                groups.Add((guess ? t.At : start, []));
            }
            of = start;
            if (t is TalkTake) lastGame = t.At;
            groups[^1].Items.Add(t);
        }
        // Its first bubble can change (the oldest one goes, a late game comes before it): it is still the same pile, and stays open.
        foreach (var i in guessed)
        {
            if (_older.Where(o => o.Items.Intersect(groups[i].Items).Any()).Select(o => (DateTime?)o.Start).FirstOrDefault() is { } was && groups.All(g => g.Start != was))
                groups[i] = (was, groups[i].Items);
        }
        return groups;
    }

    List<TalkItem> Fold(List<TalkItem> all, List<TalkItem> carried, DateTime now, Func<DateTime, TalkDay> day)
    {
        foreach (var t in all) t.Old = false;
        var groups = BySession(all.Where(t => t is not TalkNow && !carried.Contains(t)));
        if (GameRunning && _foldedAt != SessionStart) // a new session folds what was open
        {
            _foldedAt = SessionStart;
            _olderOpen = false;
            _open.Clear();
            _unseen.Clear();
            _lingers = groups.Count > 0 && groups[^1].Items.Any(Coming);
        }
        _lingers &= !groups.Any(g => g.Start >= SessionStart);
        // While Rocket League runs, this session is the one on screen, also before its first game; after it, the last one played.
        _older = [.. GameRunning && !_lingers ? groups.Where(g => g.Start < SessionStart) : groups.SkipLast(1)];
        var current = all.Except(_older.SelectMany(g => g.Items)).ToList();
        foreach (var t in _older.SelectMany(g => g.Items)) t.Old = true;

        LateLine = _unseen switch
        {
            [] => "",
            [var one] => one.Label is null ? "" : $"{one.Label.Text} added {(one.Old ? $"to {In(TitleOf(one))}" : $"at {Clock24(one.At)}")}",
            var n => $"{n.Count} games added earlier",
        };

        var shown = new List<TalkItem>();
        if (_older.Count == 0) return WithDays(current, now, day);
        var earlier = _older.SkipLast(1).ToList();
        if (_olderOpen) foreach (var g in earlier) Pile(g);
        if (earlier.Count > 0) shown.Add(Older(_olderOpen, earlier.Sum(g => g.Items.Count(_unseen.Contains))));
        Pile(_older[^1]);
        return [.. shown, .. WithDays(current, now, day)];

        void Pile((DateTime Start, List<TalkItem> Items) g)
        {
            shown.Add(Head(g));
            if (_open.Contains(g.Start)) shown.AddRange(g.Items);
        }
        string TitleOf(TalkItem t) => Name(_older.First(g => g.Items.Contains(t)));
        static string In(string title) => title.Split(' ')[0] is "Last" or "Earlier" or "Yesterday" ? char.ToLowerInvariant(title[0]) + title[1..] : title; // a day's name keeps its capital
    }

    /// <summary>A take or a summary he is still writing, or whose last words still come in.</summary>
    bool Coming(TalkItem t) => t.Typing || t is TalkTake { Entry: { Reading: true } or { TakeState: TakeState.Pending } }
        || t is TalkSummary && _late is { State: TakeState.Pending } late && t.Key.Equals(late.Session.Start);

    readonly TalkOlder _olderButton = new();
    TalkOlder Older(bool open, int unseen) { (_olderButton.Open, _olderButton.News) = (open, open ? "" : NewsOf(unseen)); return _olderButton; }

    readonly Dictionary<DateTime, TalkSession> _heads = [];
    TalkSession Head((DateTime Start, List<TalkItem> Items) g)
    {
        if (!_heads.TryGetValue(g.Start, out var h)) _heads[g.Start] = h = new(g.Start);
        (h.Title, h.Record, h.Open) = (Name(g), RecordOf(g), _open.Contains(g.Start));
        h.News = h.Piled ? NewsOf(g.Items.Count(i => _unseen.Contains(i))) : "";
        h.Results = [.. g.Items.OfType<TalkTake>().Where(t => t.Label is not null).TakeLast(8).Select(t => new ResultDot(Won(t)))];
        h.Name = string.Join(", ", new[] { h.Title, h.Record, h.News }.Where(s => s.Length > 0));
        return h;
    }

    static bool Won(TalkTake t) => t.Entry.Game is { } g ? g.Result == "W" : t.Label?.Text == "Win";

    /// <summary>Its record: the session's on file, and the games that came later. Only part of a long conversation is here, so its takes alone can be too few.</summary>
    string RecordOf((DateTime Start, List<TalkItem> Items) g)
    {
        var takes = g.Items.OfType<TalkTake>().Where(t => t.Label is not null).ToList();
        var (wins, losses) = (0, 0);
        if (Debriefs.Sessions().LastOrDefault(s => s.Start == g.Start) is { } kept)
        {
            var its = kept.Files.Select(_told.GetValueOrDefault).OfType<ReplayEntry>().ToHashSet();
            if (!_all.OfType<TalkTake>().Any(t => its.Contains(t.Entry) && !g.Items.Contains(t))) // one with a long break in it is two piles: each counts its own
            {
                (wins, losses) = (kept.Wins, kept.Losses);
                takes.RemoveAll(t => its.Contains(t.Entry));
            }
        }
        wins += takes.Count(Won);
        losses += takes.Count(t => !Won(t));
        return wins + losses == 0 ? "" : $"{wins} W · {losses} L";
    }

    /// <summary>"Last night", "Tuesday", "12 December"; with its start when another session on screen has the same name.</summary>
    string Name((DateTime Start, List<TalkItem> Items) g)
    {
        var name = Plain(g.Start);
        return _older.Count(o => Plain(o.Start) == name) > 1 ? $"{name} {Clock24(g.Start)}" : name;

        string Plain(DateTime start) => (Clock().Date - start.Date).Days switch
        {
            <= 0 => "Earlier today",
            1 => start.Hour >= 17 ? "Last night" : "Yesterday",
            < 7 => start.ToString("dddd", CultureInfo.InvariantCulture),
            _ => start.ToString("d MMMM", CultureInfo.InvariantCulture),
        };
    }
}
