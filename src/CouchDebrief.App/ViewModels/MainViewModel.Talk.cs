using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.Core; using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.ViewModels;

/// <summary>What a bubble says about its match: the player's own goals first, in their own team's colour. A fact that is not known is left out.</summary>
/// <param name="Team">0 blue, 1 orange, null when the match itself is no longer on file.</param>
public sealed record MatchLabel(string Text, int? Team, bool Overtime, string When)
{
    public bool Blue => Team == 0;
    public bool Orange => Team == 1;
    /// <summary>The colour in words, for a screen reader.</summary>
    public string Name => Team is null ? Text : $"{Text}, {(Orange ? "orange" : "blue")} team";
}

/// <summary>What the coach does in a bubble before there are words: he watches the match, he watches the replay, or he is about to write.</summary>
public enum TalkStage { None, Eyes, Replay, Dots }

/// <summary>One thing in the conversation. <paramref name="key"/> finds it again, so a bubble on screen is changed and not replaced.</summary>
public abstract partial class TalkItem(object key, DateTime at) : ObservableObject
{
    public object Key => key;
    public virtual DateTime At => at;
    /// <summary>It belongs to an earlier session: grey.</summary>
    [ObservableProperty] public partial bool Old { get; set; }
    /// <summary>The newest one: the coach sits next to it, and its links show.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsMore))] public partial bool Last { get; set; }
    /// <summary>His words, also while they are still coming or when they broke off.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasText))] public partial string Text { get; set; } = "";
    public bool HasText => Text.Length > 0;
    /// <summary>The words are complete; until then there is the note, or the words so far.</summary>
    [ObservableProperty] public partial bool Ready { get; set; }
    /// <summary>What a screen reader finds instead of words that are still coming.</summary>
    [ObservableProperty] public partial string? Spoken { get; set; }
    /// <summary>What he does for it. Only the newest bubble he works on draws it (<see cref="Stage"/>); any other has its line, or the words so far.</summary>
    internal TalkStage Wants { get; set; }
    /// <summary>He is at it in this session: words come in one after another, also in a bubble above the newest one.</summary>
    internal bool Works => Wants != TalkStage.None && !Old;
    /// <summary>A drawing stands for the note while he watches the replay or is about to write; it stays that while his words come in.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsNote))] public partial TalkStage Stage { get; set; }
    /// <summary>Waits for the AI: a screen reader gets the note.</summary>
    public bool Waits => Stage is TalkStage.Replay or TalkStage.Dots;
    /// <summary>The coach is at the keyboard: the dots are on screen, or his words still come in there. Set by the bubble.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsMore))] public partial bool Typing { get; set; }
    /// <summary>What belongs under the bubble shows, once the words are all in.</summary>
    public virtual bool ShowsMore => false;
    /// <summary>The pending or error line.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsNote))] public partial string Note { get; set; } = "";
    public bool ShowsNote => Note.Length > 0 && !Waits;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasAction))] public partial string Action { get; set; } = "";
    public bool HasAction => Action.Length > 0;
    /// <summary>A ChatGPT plan at its limit also offers the player's own API key.</summary>
    [ObservableProperty] public partial bool KeyAction { get; set; }
    /// <summary>The bar follows a download. The note changes with every percent, so a screen reader stays quiet.</summary>
    [ObservableProperty] public partial bool Downloads { get; set; }
    [ObservableProperty] public partial int Percent { get; set; }
}

public sealed class TalkDay(DateTime day) : TalkItem(("day", day), day);
public sealed class TalkQuestion(AskTurn turn) : TalkItem((turn, "question"), turn.At);
public sealed class TalkAnswer(AskTurn turn) : TalkItem((turn, "answer"), turn.At);
/// <summary>His usual line: what he says now, not something he said. It is never kept.</summary>
public sealed class TalkNow() : TalkItem("now", DateTime.MaxValue);
/// <summary>Only his eyes, under the last thing said while Rocket League runs. Not in the conversation itself: that one stays the last.</summary>
public sealed class TalkWatch() : TalkItem("watch", DateTime.MaxValue);

public sealed partial class TalkTake(ReplayEntry entry) : TalkItem(entry, entry.Saved)
{
    public ReplayEntry Entry => entry;
    public override DateTime At => entry.Played;
    /// <summary>A replay saved late went in between older ones.</summary>
    [ObservableProperty] public partial bool JustAdded { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLabel))] public partial MatchLabel? Label { get; set; }
    public bool HasLabel => Label is not null;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsMore))] public partial bool ShowsVerdict { get; set; }
    [ObservableProperty] public partial bool HasGoals { get; set; }
    [ObservableProperty] public partial bool CanShare { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsMore))] public partial bool LinksBelow { get; set; }
    public override bool ShowsMore => (ShowsVerdict || LinksBelow) && !Typing;
    [ObservableProperty] public partial bool LinksBeside { get; set; }
}

public sealed partial class TalkSummary(DateTime start, DateTime end) : TalkItem(start, end)
{
    [ObservableProperty] public partial string When { get; set; } = "";
    [ObservableProperty] public partial string Record { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsMore))] public partial bool CanShare { get; set; }
    public override bool ShowsMore => Last && CanShare && !Typing;
}

/// <summary>The window's two views (issue #119): the conversation with the coach, and the dashboard behind a button.</summary>
public partial class MainViewModel
{
    /// <summary>How far back the conversation goes.</summary>
    const int TalkLength = 40;

    public ObservableCollection<TalkItem> Talk { get; } = [];
    public TalkWatch Watch { get; } = new() { Stage = TalkStage.Eyes };
    /// <summary>He watches the match, and no bubble in the conversation says so.</summary>
    [ObservableProperty] public partial bool Watches { get; private set; }
    /// <summary>The questions in the conversation, those of earlier runs too. The AI gets only <see cref="Turns"/>, this session's.</summary>
    readonly List<AskTurn> _asked = [];
    IReadOnlyList<QuestionDebrief> _stored = [];
    /// <summary>Each game's card, also after it left the session list, so its bubble stays the same one.</summary>
    readonly Dictionary<string, ReplayEntry> _told = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The games of takes that are no longer on the session list, read again only when the history or those takes changed.</summary>
    (int Changes, List<string> Files, IReadOnlyDictionary<string, RocketLeagueMetrics> Games) _found = (-1, [], new Dictionary<string, RocketLeagueMetrics>());

    [ObservableProperty, NotifyPropertyChangedFor(nameof(TalkShows), nameof(DashboardShows), nameof(SwitchName))] public partial bool DashboardOpen { get; set; }
    /// <summary>He said something while the dashboard was up: a mark on the way back. The view never changes by itself.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SwitchName))] public partial bool HasNews { get; private set; }
    public string SwitchName => !DashboardOpen ? "Show the dashboard" : $"Back to {Settings.CoachFirst}{(HasNews ? ", something new" : "")}";
    public string CoachFirst => Settings.CoachFirst;
    HashSet<object> _seen = [];

    partial void OnDashboardOpenChanged(bool value) => SyncTalk();
    [RelayCommand] void ToggleView() => DashboardOpen = !DashboardOpen;
    [RelayCommand] void ShowDashboard() => DashboardOpen = true;

    public bool NoGamesYet => !AnyGames && !_all.OfType<TalkTake>().Any();
    /// <summary>Nothing said yet: he is in the middle, large.</summary>
    public bool TalkEmpty => Talk.All(t => t is TalkNow or TalkDay);
    /// <summary>A goal has one line here; the rest of it is on the dashboard.</summary>
    public bool GoalLineShows => GoalRunning || GoalDone;
    public string GoalLine => GoalDone ? $"{GoalTitle} · {GoalMark}" : $"{GoalTitle} · {GoalPlayed} of {Goals.Length}";

    bool _syncing, _stale;
    int _held;

    /// <summary>What belongs together, such as a take's words and its state, brings the conversation up to date once, at the end. Never held over an await.</summary>
    Held Together() { _held++; return new(this); }
    readonly ref struct Held(MainViewModel vm) { public void Dispose() { if (--vm._held == 0 && vm._stale) vm.SyncTalk(); } }

    /// <summary>Brings the conversation up to date with the games, summaries and questions; a bubble that is still in it stays the same object.</summary>
    void SyncTalk()
    {
        if (_syncing) return; // a card changed below
        _stale = _held > 0;
        if (_stale) return;
        _syncing = true;
        try { BuildTalk(); }
        finally { _syncing = false; }
    }

    void BuildTalk()
    {
        var now = Clock();
        var old = _all.ToDictionary(t => t.Key); // also what is folded away
        T Keep<T>(object key, Func<T> make) where T : TalkItem => old.GetValueOrDefault(key) as T ?? make();
        var all = new List<TalkItem>();
        TalkTake Take(ReplayEntry e) => Keep(e, () =>
        {
            e.PropertyChanged -= TakeChanged;
            e.PropertyChanged += TakeChanged;
            return new TalkTake(e);
        });

        // Closed again, the same session (one start) ends later: a new bubble, in its new place.
        TalkSummary Sum(DateTime start, DateTime end) => old.GetValueOrDefault(start) is TalkSummary t && t.At == end ? t : new(start, end);

        // The session list, then the takes of games that are no longer on it.
        foreach (var e in Replays.Reverse()) // the newest is on top there
        {
            if (e.Duplicate) continue;
            if ((e.Game?.File ?? e.Path) is { } key) _told[key] = e; // still being read, it has only its path
            if (e.Game is not null && e.TakeState == TakeState.None && !e.Reading) continue; // on the dashboard, without words of his
            all.Add(ShowTake(Take(e), null));
        }
        foreach (var (path, e) in _told.Where(t => t.Value.Game is { } g && !t.Key.Equals(g.File, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            _told.Remove(path);
            _told[e.Game!.File] = e;
        }
        var listed = Replays.Select(r => r.Game?.File).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        // He is still reading or writing about a game that left the list, or the AI broke off: its bubble stays in its session. One that only waits for a key or a download goes.
        foreach (var (file, e) in _told.Where(t => (t.Value.Reading || t.Value.TakeState is not (TakeState.None or TakeState.Ready or TakeState.NoKey or TakeState.NoRuntime)) && !Replays.Contains(t.Value)))
            if (listed.Add(file)) all.Add(ShowTake(Take(e), null));
        var before = Debriefs.Games().Where(d => d.Take is not null && !listed.Contains(d.File)).TakeLast(TalkLength).ToList();
        List<string> files = [.. before.Select(d => d.File)];
        if (_found.Changes != History.Changes || !files.SequenceEqual(_found.Files)) _found = (History.Changes, files, History.Find(files));
        foreach (var d in before)
        {
            if (!_told.TryGetValue(d.File, out var e)) _told[d.File] = e = new ReplayEntry(Clock24(d.PlayedAt), "") { Saved = d.PlayedAt };
            (e.Game, e.Take, e.TakeState, e.Reading) = (_found.Games.GetValueOrDefault(d.File), d.Take!, TakeState.Ready, false); // the game may have been counted again
            all.Add(ShowTake(Take(e), d.Result));
        }

        var live = HasSummary && (!Restored || SummaryState == TakeState.Ready) ? SessionStart : null;
        foreach (var s in Debriefs.Sessions().Where(s => s.Summary is not null && s.Start != live && s.Start != _late?.Session.Start).DistinctBy(s => s.Start).TakeLast(10))
        {
            var t = Sum(s.Start, s.End);
            (t.When, t.Record, t.CanShare) = (WhenWas(s.Start), $"{s.Wins} W · {s.Losses} L", false);
            all.Add(Say(t, TakeState.Ready, s.Summary!, ""));
        }
        if (live is { } start && SummaryState != TakeState.None)
        {
            var t = Sum(start, _sessionEnd);
            (t.When, t.Record, t.CanShare) = (SummaryTitle, SummaryRecord, SummaryState == TakeState.Ready && HeroSession);
            all.Add(Say(t, Needs(SummaryState), SummaryTake, SummaryNote, _summing?.SoFar));
        }
        if (_late is { Session: var cut } late)
        {
            var t = Sum(cut.Start, cut.End);
            (t.When, t.Record, t.CanShare) = (TitleOf(late.Numbers, WhenWas(cut.Start)), RecordOf(late.Numbers), false);
            all.Add(Say(t, Needs(late.State), "", SummaryLineFor(late.State, late.SoFar), late.SoFar));
        }

        ReadQuestions();
        foreach (var turn in _asked)
        {
            all.Add(Say(Keep((turn, "question"), () => new TalkQuestion(turn)), TakeState.Ready, turn.Question, ""));
            all.Add(Say(Keep((turn, "answer"), () => new TalkAnswer(turn)), turn.State, turn.Answer, turn.Note, turn.SoFar));
        }

        // What was said last stays, in the order it was played: a game saved late was just said.
        all = [.. all.OrderBy(t => t is TalkTake { Entry.Saved: var at } ? at : t.At).TakeLast(TalkLength).OrderBy(t => t.At)];
        MarkLate(all);
        // His usual line shows when nothing was said for 45 minutes, or not yet in the session that just started.
        var last = all.LastOrDefault();
        // A take counts from when he said it: the match can be from long before, when its replay was saved late.
        var fresh = last is not null && (last is TalkAnswer { Ready: false } || now - (last is TalkTake { Entry.Saved: var said } ? said : last.At) < TakeHold)
                    && (last is TalkTake { Entry: var newest } ? !LastSession && Replays.Contains(newest) && !(GameRunning && last.At < SessionStart) : !(GameRunning && last.At <= SessionStart));
        // An answer that was coming in when this game started stays the last thing, also once it is complete: the line stands above its question.
        var carried = GameRunning && last?.At <= SessionStart && Turn is { } asked && last.Key.Equals((asked, "answer"));
        List<TalkItem> carriedOver = carried ? all[^2..] : [];
        if (!fresh || JohnUpdates && last is not TalkAnswer) all.Insert(carried ? all.Count - 2 : all.Count, SayNow(Keep("now", () => new TalkNow())));

        _all = all;
        Show(Fold(all, carriedOver, now, day => Talk.OfType<TalkDay>().FirstOrDefault(d => d.At == day) ?? new TalkDay(day)));
        foreach (var n in (string[])[nameof(NoGamesYet), nameof(TalkEmpty), nameof(GoalLineShows), nameof(GoalLine), nameof(CoachFirst), nameof(SwitchName)]) OnPropertyChanged(n);
        LayoutChanged();
    }

    /// <summary>The newest game's changes come through <see cref="LatestChanged"/>; an older one can still get its take.</summary>
    void TakeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender == Latest) return;
        if (e.PropertyName == nameof(ReplayEntry.TakeNote)) NoteInTalk((ReplayEntry)sender!);
        else if (Told.Contains(e.PropertyName)) SyncTalk();
    }

    /// <summary>What he or the conversation says about a game follows from these; the card's other properties follow from them too, or are the dashboard's.</summary>
    static readonly HashSet<string?> Told =
    [
        nameof(ReplayEntry.Reading), nameof(ReplayEntry.Duplicate), nameof(ReplayEntry.Game), nameof(ReplayEntry.TakeState), nameof(ReplayEntry.Take),
        nameof(ReplayEntry.Vs), nameof(ReplayEntry.Call), nameof(ReplayEntry.IsWin), nameof(ReplayEntry.Details),
    ];

    /// <summary>The wait before the next try counts down every second, also while a game runs: only its line.</summary>
    void NoteInTalk(ReplayEntry e)
    {
        if (_all.OfType<TalkTake>().FirstOrDefault(t => t.Entry == e) is { Ready: false } t && Needs(e) != TakeState.NoRuntime) t.Note = e.TakeNote;
    }

    /// <summary>A take that was refused, with Copilot's files gone since: asking again needs those first.</summary>
    TakeState Needs(TakeState state) =>
        RuntimeBlocks && state is TakeState.BadKey or TakeState.UsedUp or TakeState.Timeout or TakeState.TooLong or TakeState.RateLimited or TakeState.Failed ? TakeState.NoRuntime : state;
    TakeState Needs(ReplayEntry e) => e == Latest ? Needs(e.TakeState) : e.TakeState;

    /// <summary>A line above the first thing of each day, but none while everything is from today.</summary>
    static List<TalkItem> WithDays(List<TalkItem> all, DateTime now, Func<DateTime, TalkDay> line)
    {
        var shown = new List<TalkItem>();
        DateTime? day = null;
        foreach (var t in all)
        {
            var of = t is TalkNow ? now.Date : t.At.Date;
            if (of < day) of = day.Value; // his line above a question from before midnight, or a clock that was set back: a day has one line
            if (of != day && !(day is null && of == now.Date))
            {
                var d = line(of);
                d.Text = (now.Date - of).Days switch
                {
                    <= 0 => "Today",
                    1 => "Yesterday",
                    < 7 => of.ToString("dddd", CultureInfo.InvariantCulture),
                    _ => of.ToString("d MMMM", CultureInfo.InvariantCulture),
                };
                shown.Add(d);
            }
            day = of;
            shown.Add(t);
        }
        return shown;
    }

    void Show(List<TalkItem> shown)
    {
        var live = shown.LastOrDefault(t => t.Works);
        foreach (var t in _all.Where(t => t is not TalkNow)) t.Stage = t == live ? t.Wants : TalkStage.None;
        foreach (var t in shown)
        {
            t.Last = t == shown[^1] && !t.Old;
            if (t is not TalkTake k) continue;
            k.ShowsVerdict = t.Last && k.Ready && k.Entry.HasVs;
            k.LinksBelow = t.Last && (k.CanShare || k.HasGoals);
            k.LinksBeside = !t.Last && k.CanShare;
        }
        foreach (var gone in Talk.Except(shown).ToList()) Talk.Remove(gone);
        for (var i = 0; i < shown.Count; i++)
        {
            if (i < Talk.Count && ReferenceEquals(Talk[i], shown[i])) continue;
            if (Talk.IndexOf(shown[i]) is >= 0 and var at) Talk.Move(at, i); else Talk.Insert(i, shown[i]);
        }

        // One pair of eyes at the bottom: in his usual line when that is the last thing, else under it. A line about an update or a download wins.
        var now = shown.OfType<TalkNow>().FirstOrDefault();
        var eyes = GameRunning && live is null;
        now?.Stage = eyes && now.Last && !JohnUpdates && !RuntimeBlocks ? TalkStage.Eyes : TalkStage.None;
        Watch.Note = Status;
        Watches = eyes && now is not { Last: true } && !(RuntimeBlocks && !shown[^1].Ready);

        var said = _all.Where(t => t is { Ready: true } and not (TalkNow or TalkDay or TalkQuestion)).Select(t => t.Key).ToHashSet();
        HasNews = !TalkShows && (HasNews || !said.IsSubsetOf(_seen));
        if (TalkShows) _seen = said;
    }

    TalkItem SayNow(TalkNow t)
    {
        var fetches = RuntimeBlocks && !JohnUpdates;
        (t.Text, t.Ready, t.Note) = (JohnUpdates ? JohnUpdateLine : Coach, true, JohnUpdates ? HeroNote : fetches ? RuntimeNote : Status);
        t.Action = JohnUpdates ? UpdateAction : fetches ? RuntimeAction : "";
        t.Downloads = JohnUpdates ? Update == UpdateStage.Downloading : fetches && Runtime.IsBusy;
        t.Percent = JohnUpdates ? UpdateProgress : Runtime.Percent;
        return t;
    }

    TalkItem Say(TalkItem t, TakeState state, string words, string note, string? soFar = "", TalkStage waits = TalkStage.Dots)
    {
        t.Ready = state == TakeState.Ready; // first: only complete words are read out
        if (state == TakeState.Pending) Words(t, soFar ?? "", note);
        else
        {
            t.Text = t.Ready ? words : soFar ?? "";
            t.Spoken = null;
            t.Note = t.Ready ? "" : state == TakeState.NoRuntime ? RuntimeNote : note;
        }
        t.Action = t.Ready ? "" : state == TakeState.NoRuntime ? RuntimeAction : Action(state);
        t.KeyAction = state == TakeState.UsedUp && Settings.UseChatGpt;
        t.Wants = state == TakeState.Pending ? waits : TalkStage.None;
        (t.Downloads, t.Percent) = (state == TakeState.NoRuntime && Runtime.IsBusy, Runtime.Percent);
        return t;
    }

    TalkItem ShowTake(TalkTake t, string? storedResult)
    {
        var e = t.Entry;
        t.Label = Label(e, storedResult);
        t.CanShare = Share(e) is not null;
        t.HasGoals = e.HasConceded && Replays.Contains(e); // the list is on its card
        var state = e is { Reading: true, TakeState: TakeState.None } ? TakeState.Pending : Needs(e);
        return Say(t, state, e.Take, state == TakeState.Pending ? $"{Settings.CoachFirst} is watching the replay…" : e.TakeNote.Length > 0 ? e.TakeNote : e.Details, e.SoFar,
            e.TakeState == TakeState.None ? TalkStage.Replay : TalkStage.Dots);
    }

    static MatchLabel? Label(ReplayEntry e, string? storedResult)
    {
        static string Word(string result) => result == "W" ? "Win" : "Loss";
        if (e.Game is not { } g) return storedResult is null ? null : new(Word(storedResult), null, false, e.Time);
        // The statistics count an equal score as a loss; the label does not say so.
        var equal = g.Score.Split('-') is [var mine, var theirs] && mine == theirs;
        var when = Dashboard.PlayedAt(g) is { } at ? Clock24(at) : e.Time; // the match's own time, so it is the same after a restart
        return new($"{(equal ? "" : Word(g.Result) + " ")}{g.Score.Replace('-', '–')}", g.MyTeam, g.Overtime == true,
            g.TeamSize is 1 or 3 ? $"{when} · {ReplaySet.ModeName(g.TeamSize)}" : when);
    }

    /// <summary>A download's percent, up to four times a second while a game may run: only the lines that count.</summary>
    void CountInTalk()
    {
        foreach (var t in Talk) if (t.Downloads) (t.Note, t.Percent) = JohnUpdates && t is TalkNow ? (HeroNote, UpdateProgress) : (RuntimeNote, Runtime.Percent);
    }

    /// <summary>The questions on file, read again when they are no longer the ones shown here: someone else is coached now.</summary>
    void ReadQuestions()
    {
        var stored = Debriefs.Questions();
        if (stored.SequenceEqual(_stored)) return;
        _stored = stored;
        _asked.RemoveAll(t => t.Answered);
        _asked.InsertRange(0, stored.Select(q => new AskTurn(q.Question, q.At) { Answer = q.Answer, State = TakeState.Ready }));
    }

    void Remember(AskTurn turn)
    {
        Store("answer", () => Debriefs.Save(new QuestionDebrief(turn.At, turn.Question, turn.Answer)));
        _stored = Debriefs.Questions();
    }

    /// <summary>His words show also when they could not be kept for the next start.</summary>
    void Store(string what, Action save)
    {
        Exception? error = null;
        try { save(); }
        catch (Exception e) { error = e; } // only that is lost
        _failures.Note(Log, what, error);
    }

    readonly SaveFailures _failures = new();
    internal Action<string> Log { get; init; } = line => CrashLog.Note(line);

    /// <summary>What the link next to an error does.</summary>
    void Act(TakeState state, Func<Task> ask)
    {
        if (state is TakeState.NoKey or TakeState.BadKey) ShowSettings();
        else if (state == TakeState.NoRuntime) _ = Runtime.Start();
        else if (state == TakeState.UsedUp) OpenUrl(SettingsViewModel.GptUsageUrl);
        else _ = ask();
    }

    [RelayCommand]
    void RunTalkAction(TalkItem item)
    {
        switch (item)
        {
            case TalkTake { Entry: var e }: Act(Needs(e), () => AskTake(e)); break;
            case TalkSummary when _late is { } late && item.Key.Equals(late.Session.Start): Act(Needs(late.State), () => AskSummary(late)); break;
            case TalkSummary: Act(Needs(SummaryState), () => AskSummary()); break;
            case TalkAnswer: RunAskAction(); break;
            case TalkNow: _ = JohnUpdates ? RunUpdate() : Runtime.Start(); break;
        }
    }
}
