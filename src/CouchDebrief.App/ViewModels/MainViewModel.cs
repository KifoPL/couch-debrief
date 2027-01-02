using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.ViewModels;

public partial class ReplayEntry(string time, string title) : ObservableObject
{
    /// <summary>When the match was played; until the replay is read, when it was saved.</summary>
    [ObservableProperty] public partial string Time { get; set; } = time;
    [ObservableProperty] public partial string Title { get; set; } = title;
    [ObservableProperty] public partial string Details { get; set; } = "Reading the replay…";
    [ObservableProperty] public partial bool IsWin { get; set; }
    /// <summary>The replay is still being read; John is taking notes from the moment it lands.</summary>
    [ObservableProperty] public partial bool Reading { get; set; }
    /// <summary>The same match saved again under another name: shown once, quiet, never counted or sent to the coach.</summary>
    [ObservableProperty] public partial bool Duplicate { get; set; }

    /// <summary>When the replay was saved; the take holds his face, and keeps his usual line away, for a while after this.</summary>
    public DateTime Saved { get; init; }
    /// <summary>When the match was played, so a replay saved late takes its place among the others; until it is read, when it was saved.</summary>
    public DateTime Played => Game is { } g && Dashboard.PlayedAt(g) is { } played ? played : Saved;
    /// <summary>The replay file, so it can be read again for a newly picked player.</summary>
    public string? Path { get; init; }
    /// <summary>Put back from the history rather than read live, so it follows the history when old games are counted again.</summary>
    internal bool FromHistory { get; init; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConcededRows), nameof(HasConceded), nameof(ConcededLabel), nameof(ConcededLink), nameof(ConcededNote), nameof(HasConcededNote),
        nameof(ConcededMissing), nameof(HasConcededMissing), nameof(CanShowGoals))]
    public partial RocketLeagueMetrics? Game { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTake))]
    public partial TakeState TakeState { get; set; }
    /// <summary>The coach's one or two lines on this game.</summary>
    [ObservableProperty] public partial string Take { get; set; } = "";
    /// <summary>The pending or error line in place of the take.</summary>
    [ObservableProperty] public partial string TakeNote { get; set; } = "";
    /// <summary>The words of a take that is still coming. Only the conversation shows them.</summary>
    internal string SoFar = "";
    public bool HasTake => TakeState == TakeState.Ready;
    /// <summary>Bumped on every ask, so a rate-limit countdown stops once something else asked again.</summary>
    internal int Asks;

    /// <summary>This game against your usual game with the same result; null until it is analysed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVs), nameof(Verdict), nameof(VerdictBetter), nameof(VerdictMark))]
    public partial GameVsUsual? Vs { get; set; }
    public bool HasVs => Vs is not null;
    /// <summary>What this game's take is about. The line, John's face and the Next game strip follow it too.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Verdict), nameof(VerdictBetter), nameof(VerdictMark))]
    public partial GameCall? Call { get; set; }
    public string Verdict => Vs is not { } v ? "" : Call is { } c ? c.Line(v) : Baseline.Verdict(v);
    public bool VerdictBetter => Call is { } c ? c.Stat?.Praise == true && Vs is { FirstOfKind: false } : Vs?.Standout?.Praise == true;
    /// <summary>Arrow and word, so the verdict never rests on colour.</summary>
    public string VerdictMark => Call is { } c && Vs is { } v ? c.Mark(v) : Vs switch
    {
        null => "",
        { FirstOfKind: true } => "New bar",
        { Standout.Praise: true } => "↑ Better",
        { Standout.Worse: true } => "↓ Worse",
        _ => "≈ Usual",
    };
}

/// <summary>What John is doing: picks his clip in the header and his tray icon.</summary>
public enum JohnState { Idle, Watching, Notes, Roasting }

/// <summary>UsedUp: the plan's allowance is spent (Copilot's comes back on the 1st; ChatGPT names no reset time), so nothing retries.
/// NoRuntime: waits for the Copilot download, then asks by itself. Timeout: the AI was silent; TooLong: it kept sending and never came to an end.</summary>
public enum TakeState { None, NoKey, Pending, Ready, BadKey, Timeout, TooLong, RateLimited, UsedUp, Failed, NoRuntime }

/// <summary>Why the coach could not answer: a bad key, rate limited (with the server's wait, if it gave one), or failed.</summary>
public sealed class CoachTakeException(TakeState kind, TimeSpan? retryAfter = null) : Exception(kind.ToString())
{
    public TakeState Kind { get; } = kind;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <summary>A wins-vs-losses pair; the bar widths share one scale per row, so the gap is what you see.</summary>
public sealed record ComparisonRow(string Label, string Wins, string Losses, double WinsWidth, double LossesWidth, bool Worst);

/// <summary>Change against the previous period: an arrow and a number, so it never relies on colour.</summary>
public sealed record Change(string Text, bool Better, bool Worse);

public sealed record PerMatchNumber(string Value, string Label, Change? Change);

public sealed record ResultDot(bool Win)
{
    public string Letter => Win ? "W" : "L";
}

public sealed record DayBar(string Day, double Height, bool IsToday, string Tip);

public sealed record LeftDot(bool Left);

/// <summary>A mode you have games in, and whether the dashboard shows it now.</summary>
public sealed record ModeOption(int TeamSize, string Name, bool Current);

public partial class MainViewModel(Settings settings) : ViewModelBase
{
    public Action? OpenSettings { get; init; }
    /// <summary>Every analysed game; the dashboard is built from this.</summary>
    public GameHistory History { get; init; } = GameHistory.InMemory();
    /// <summary>When the game ran, from the process watcher.</summary>
    public IReadOnlyList<PlaySession> PlaySessions { get; set; } = [];
    public Func<DateTime> Clock { get; init; } = () => DateTime.Now;
    /// <summary>Turns a saved replay into metrics; null when the player could not be found in it.</summary>
    public Func<string, CancellationToken, Task<RocketLeagueMetrics?>>? Analyze { get; init; }

    /// <summary>Asks the coach for his take on one game; throws <see cref="CoachTakeException"/> when the endpoint says no.
    /// The callback gets the raw text so far, on any thread.</summary>
    public Func<RocketLeagueMetrics, Action<string>, CancellationToken, Task<string>>? AskCoach { get; init; }
    /// <summary>The dashboard's "Fix this next" stat, passed to the coach so his take and the dashboard agree.</summary>
    public WinLossStat? Focus { get; private set; }
    /// <summary>The "Fix this next" stat of the mode <paramref name="game"/> was played in, also when the dashboard shows another one.</summary>
    public WinLossStat? FocusFor(RocketLeagueMetrics game) => (game.TeamSize ?? 2) == Mode ? Focus
        : FocusOf(Dashboard.Build(History.Games(game.TeamSize ?? 2), PlaySessions, Period, Clock()));
    /// <summary>How long the AI may be silent: before its first word, and between two pieces of a reply.</summary>
    public TimeSpan TakeTimeout { get; init; } = TimeSpan.FromSeconds(20);
    /// <summary>The rate-limit countdown's one-second tick.</summary>
    public Func<TimeSpan, CancellationToken, Task> Wait { get; init; } = Task.Delay;
    /// <summary>How long his last words stand before his usual line comes back.</summary>
    public static readonly TimeSpan TakeHold = TimeSpan.FromMinutes(45);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoachName), nameof(Status), nameof(NeedsKey), nameof(EmptyHint), nameof(KeyHint))]
    [NotifyPropertyChangedFor(nameof(Coach), nameof(NoKeyLine), nameof(AskStartup))]
    public partial Settings Settings { get; set; } = settings;

    /// <summary>Everything that decides which AI is asked, and with what.</summary>
    static object AiSetup(Settings s) =>
        (s.UseCopilot, s.CopilotTokenProtected, s.UseChatGpt, s.ChatGptTokenProtected, s.ChatGptPlanUsage, s.AiKeyProtected, s.AiBaseUrl, s.AiModel);

    partial void OnSettingsChanged(Settings oldValue, Settings newValue)
    {
        using var held = Together();
        RefreshGoal(); // the coach's name is in the offer; also calls NotifyHero
        FollowShowMe();
        NameNotes();
        if (oldValue.OneColumn != newValue.OneColumn) SyncTalk(); // also brings the layout up to date
        // Only a new setup can turn a refused take into a good one; settings are also saved for a name, a folder or a download answer.
        if (AiSetup(oldValue).Equals(AiSetup(newValue))) return;
        // A key was just added or fixed in Settings: the newest game gets its take now.
        if (Latest is { TakeState: TakeState.NoKey or TakeState.BadKey } l && !NeedsKey) _ = AskTake(l);
        if (SummaryState is TakeState.NoKey or TakeState.BadKey && !NeedsKey && !_summaryWaits) _ = AskSummary();
        if (_late is { State: TakeState.NoKey or TakeState.BadKey } late && !NeedsKey) _ = AskSummary(late);
        OfferQuestionAgain();
        if (RuntimeBlocks) FetchRuntimeIfNeeded(); // back on Copilot, still signed in, without its files
        else AskWaiting(); // another provider picked while Copilot was downloading
    }

    /// <summary>The lines written when something happened, with the coach's name in them: again, in the present one.</summary>
    void NameNotes()
    {
        foreach (var r in Replays) if (r.TakeState is TakeState.NoKey or TakeState.Pending) SetTake(r, r.TakeState);
        if (SummaryState is TakeState.NoKey or TakeState.Pending) SetSummary(SummaryState);
        foreach (var t in _asked) if (t.State is TakeState.NoKey or TakeState.Pending or TakeState.NoRuntime) SetTurn(t, t.State);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(EmptyHint), nameof(HasSummary), nameof(SessionHeader), nameof(GoalBarMoves))]
    public partial bool GameRunning { get; set; }

    public ObservableCollection<ReplayEntry> Replays { get; } = [];

    public string CoachName => Settings.CoachName;
    public bool HasReplays => Replays.Count > 0;
    /// <summary>The session list shows once there is anything to show; before the first game the onboarding card covers it.</summary>
    public bool ShowSession => HasReplays || HasGames;
    public bool NeedsKey => Settings.UseChatGpt ? string.IsNullOrEmpty(Settings.ChatGptTokenProtected) || !Settings.ChatGptPlanUsage
        : Settings.UseCopilot ? string.IsNullOrEmpty(Settings.CopilotTokenProtected)
        : string.IsNullOrEmpty(Settings.AiKeyProtected) || string.IsNullOrWhiteSpace(Settings.AiModel);

    public string Status => (GameRunning, LastSession ? 0 : Replays.Count(r => r.Game is { } g ? OfSession(g) : r.Reading)) switch // the games of the record, and the one being read
    {
        // a replay saved after the game closed: he has the notepad out, so the line says so
        (false, _) when Latest is { Reading: true } or { TakeState: TakeState.Pending } => $"{Settings.CoachFirst} is taking notes.",
        (false, _) => $"{Settings.CoachFirst} is on the couch until Rocket League starts.",
        (true, 0) => $"{Settings.CoachFirst} is watching. Save a replay and {Settings.CoachPronouns.Will} have notes.",
        (true, var n) => $"{n} {(n == 1 ? "replay" : "replays")} this session. {Settings.CoachFirst} is taking notes.",
    };

    /// <summary>The session on screen came back from disk at launch, not from this run.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StripTake), nameof(HasStripTake))]
    public partial bool Restored { get; private set; }
    partial void OnRestoredChanged(bool value) => NotifyHero();

    /// <summary>The games on the list are from before Rocket League last started. They stay so a goal can still be shown in the game, and
    /// count for nothing in this session; its first game takes their place.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SessionHeader), nameof(Status))]
    public partial bool LastSession { get; private set; }

    // ---- Dashboard ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWeek), nameof(IsMonth), nameof(IsAll))]
    public partial DashboardPeriod Period { get; set; } = DashboardPeriod.Month;

    partial void OnPeriodChanged(DashboardPeriod value) => Refresh();
    partial void OnGameRunningChanged(bool value)
    {
        using var held = Together();
        // Rocket League starting begins a new session; closing it ends this one and brings up its summary.
        if (value) StartSession();
        else { _sessionEnd = Clock(); _ = EndSession(); }
        if (!value && !DownloadsDuringGame) FetchRuntimeIfNeeded(); // it waited for the game to close
        Refresh();
        RecountIfClosed();
    }

    public bool IsWeek { get => Period == DashboardPeriod.Week; set { if (value) Period = DashboardPeriod.Week; } }
    public bool IsMonth { get => Period == DashboardPeriod.Month; set { if (value) Period = DashboardPeriod.Month; } }
    public bool IsAll { get => Period == DashboardPeriod.All; set { if (value) Period = DashboardPeriod.All; } }

    /// <summary>Widest a wins-vs-losses bar gets, in pixels.</summary>
    public const double BarMax = 240;
    /// <summary>Tallest a day bar gets, in pixels.</summary>
    public const double DayBarMax = 44;

    [ObservableProperty] public partial string Coach { get; private set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeroPose), nameof(JohnAsleep))]
    public partial CoachMood Mood { get; private set; } = CoachMood.Smug;
    /// <summary>Days off: idle John starts asleep on the couch, unless he is telling you about an update.</summary>
    public bool JohnAsleep => Mood == CoachMood.Asleep && !JohnUpdates;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNextGame))]
    public partial string? NextGame { get; private set; }
    /// <summary>While John says there is nothing to fix (a take or a summary), the dashboard names no fix either, for 45 minutes at most.</summary>
    public bool ShowsFix => !(HeroTakes && Latest is { Call.NothingToFix: true })
                            && !(HoldsSummary && Summary is { Fix: null });
    public bool ShowNextGame => !ShowGoal && ShowsFix && !string.IsNullOrEmpty(NextGame);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSession))]
    public partial bool HasGames { get; private set; }
    [ObservableProperty] public partial string PeriodCaption { get; private set; } = "";
    [ObservableProperty] public partial string WinRate { get; private set; } = "–";
    [ObservableProperty] public partial string WinLoss { get; private set; } = "";
    [ObservableProperty] public partial Change? WinRateChange { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<ResultDot> Recent { get; private set; } = [];
    [ObservableProperty] public partial string Today { get; private set; } = "–";
    [ObservableProperty] public partial IReadOnlyList<DayBar> Days { get; private set; } = [];
    [ObservableProperty] public partial string PerWeekLine { get; private set; } = "";
    [ObservableProperty] public partial IReadOnlyList<PerMatchNumber> PerMatch { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<ComparisonRow> Comparisons { get; private set; } = [];
    [ObservableProperty] public partial bool HasComparisons { get; private set; }
    [ObservableProperty] public partial string ComparisonHint { get; private set; } = "";
    [ObservableProperty] public partial bool HasMateLeft { get; private set; }
    [ObservableProperty] public partial string MateLeftCount { get; private set; } = "";
    [ObservableProperty] public partial IReadOnlyList<LeftDot> MateLeftDots { get; private set; } = [];

    // ---- Modes: every number, baseline and line is about one mode at a time ----

    /// <summary>The team size the dashboard shows: 1, 2 or 3.</summary>
    [ObservableProperty] public partial int Mode { get; private set; } = 2;
    bool _modePicked;
    /// <summary>The modes you have games in (2v2, 3v3, 1v1 order); pills only when there is more than one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowModePills))]
    public partial IReadOnlyList<ModeOption> ModeOptions { get; private set; } = [];
    public bool ShowModePills => ModeOptions.Count > 1;

    /// <summary>A picked mode holds until the app restarts or that mode has no games left.</summary>
    [RelayCommand]
    void PickMode(int teamSize) { _modePicked = true; Mode = teamSize; Refresh(); }

    /// <summary>Rebuilds every dashboard number and the coach's line from history and playtime.</summary>
    public void Refresh()
    {
        using var held = Together();
        var now = Clock();
        var everything = History.AllGames();
        var modes = ReplaySet.Modes(everything);
        // Follow the newest game's mode until the player picks one.
        var newest = everything.Where(g => Dashboard.PlayedAt(g) is not null).MaxBy(g => Dashboard.PlayedAt(g))?.TeamSize ?? 2;
        if (!_modePicked || !modes.Contains(Mode)) Mode = modes.Contains(newest) ? newest : modes.FirstOrDefault(2);
        var games = History.Games(Mode);
        int[] order = [2, 3, 1];
        ModeOptions = [.. modes.OrderBy(m => Array.IndexOf(order, m)).Select(m => new ModeOption(m, ReplaySet.ModeName(m), m == Mode))];
        var stats = Dashboard.Build(games, PlaySessions, Period, now, everything);
        var prev = Dashboard.Previous(games, PlaySessions, Period, now);
        var sessions = Dashboard.Sessions(PlaySessions, everything); // days off, long sessions: time counts every mode
        AdvanceGoal();
        var says = CoachLine.For(games, sessions, stats, GameRunning, now, modes.Count > 1 ? ReplaySet.ModeName(Mode) : null, GoalSays);
        Coach = says.Text;
        Mood = says.Mood;
        NextGame = CoachLine.NextGame(stats);

        static string F(double? v) => v?.ToString("0.0", CultureInfo.InvariantCulture) ?? "–";
        static string Pct(double v) => v.ToString("0", CultureInfo.InvariantCulture) + "%";
        static string Hours(TimeSpan t) => t.TotalHours >= 10 ? $"{t.TotalHours.ToString("0", CultureInfo.InvariantCulture)} h"
            : t.TotalHours >= 1 ? $"{t.TotalHours.ToString("0.0", CultureInfo.InvariantCulture)} h" : $"{Math.Max(1, (int)t.TotalMinutes)} min";

        var span = Period switch { DashboardPeriod.Week => "the last 7 days", DashboardPeriod.Month => "the last 30 days", _ => "all time" };
        var before = Period == DashboardPeriod.Week ? "the 7 days before" : "the 30 days before";
        HasGames = stats.Games > 0;
        PeriodCaption = stats.Games switch
        {
            0 => $"No saved games in {span}.",
            1 => $"From 1 saved game in {span}.",
            var n => $"From {n} saved games in {span}.",
        } + (prev is not null && stats.Games > 0 ? $" Arrows compare with {before}." : "");

        WinRate = stats.WinRatePct is { } wr ? Pct(wr) : "–";
        WinLoss = stats.Games > 0 ? $"{stats.Wins} W · {stats.Losses} L" : "No games yet";
        WinRateChange = stats.WinRatePct is { } a && prev?.WinRatePct is { } b ? Points(a - b) : null;
        Recent = [.. stats.RecentWins.Select(w => new ResultDot(w))];

        Today = stats.Today > TimeSpan.Zero ? Hours(stats.Today) : "0 min";
        var tallest = stats.LastDays.Max(d => d.Ticks);
        Days = [.. stats.LastDays.Select((d, i) =>
        {
            var day = now.Date.AddDays(i - 6);
            var h = tallest == 0 || d == TimeSpan.Zero ? 0 : Math.Max(3, DayBarMax * d.Ticks / tallest);
            return new DayBar(day.ToString("ddd", CultureInfo.InvariantCulture)[..2], h, i == 6,
                $"{day.ToString("dddd", CultureInfo.InvariantCulture)}: {(d > TimeSpan.Zero ? Hours(d) : "no play")}");
        })];
        PerWeekLine = stats.PerWeek > TimeSpan.Zero
            ? $"{Hours(stats.PerWeek)} a week on average" + (stats.PlaytimeFromReplays ? ", from saved games" : "")
            : "No play time in this period";

        PerMatch = HasGames
            ?
            [
                new(F(stats.GoalsPerMatch), "goals", Step(stats.GoalsPerMatch, prev?.GoalsPerMatch)),
                new(F(stats.ShotsPerMatch), "shots on target", Step(stats.ShotsPerMatch, prev?.ShotsPerMatch)),
                new(F(stats.SavesPerMatch), "saves", Step(stats.SavesPerMatch, prev?.SavesPerMatch)),
                new(stats.ShotAccuracyPct is { } acc ? Pct(acc) : "–", "shot accuracy",
                    stats.ShotAccuracyPct is { } x && prev?.ShotAccuracyPct is { } y ? Points(x - y) : null),
            ]
            : [];

        // Only behaviour stats: goals and saves follow from winning, so they can't say what to change.
        var worst = Focus = FocusOf(stats);
        // A stat known on one side only has nothing to compare with.
        Comparisons = [.. stats.WinsVsLosses.Where(s => s is { Outcome: false, Wins: not null, Losses: not null }).OrderByDescending(s => s.LossGap).Select(s =>
        {
            var (wins, losses) = (s.Wins!.Value, s.Losses!.Value);
            var top = Math.Max(Math.Max(wins, losses), 1e-9);
            return new ComparisonRow(s.Label, s.Percent ? Pct(wins) : F(wins), s.Percent ? Pct(losses) : F(losses),
                BarMax * wins / top, BarMax * losses / top, s == worst);
        })];
        HasComparisons = Comparisons.Count > 0;
        ComparisonHint = HasComparisons
            ? worst is null && stats.BiggestGap is null ? "Per match, worst gap first. Nothing stands out yet." : "Per match, worst gap first."
            : "Needs at least one win and one loss in this period.";

        HasMateLeft = stats.Losses > 0 && ReplaySet.HasTeammates(Mode); // 1v1 has no teammate to leave
        MateLeftCount = $"{stats.LossesMateLeft} of {stats.Losses}";
        MateLeftDots = [.. Enumerable.Range(0, stats.Losses).Select(i => new LeftDot(i < stats.LossesMateLeft))];
        RefreshGoal(); // also calls NotifyHero, also where a take's 45 minutes run out: the app refreshes every minute
    }

    static Change Points(double d) => Math.Abs(d) < 0.5
        ? new("± 0 pts", false, false)
        : new($"{(d > 0 ? "↑" : "↓")} {Math.Abs(d):0} pts", d > 0, d < 0);

    static Change? Step(double? now, double? before)
    {
        if (now is not { } n || before is not { } b) return null;
        var d = n - b;
        return Math.Abs(d) < 0.05
            ? new("± 0", false, false)
            : new($"{(d > 0 ? "↑" : "↓")} {Math.Abs(d).ToString("0.0", CultureInfo.InvariantCulture)}", d > 0, d < 0);
    }

    public string NoKeyLine =>
        $"Stats work without one. Use your ChatGPT or GitHub Copilot plan, or pick OpenAI, Anthropic or Gemini (free tier), in Settings to get {Settings.CoachPronouns.Possessive} take on each game.";
    public string KeyHint => $"Set up the coach and {Settings.CoachFirst} talks about each game, not just the numbers. Sign in with ChatGPT or Copilot, or add a key.";

    public string EmptyHint => GameRunning
        ? "Save a replay in-game with your replay keybind. It shows up here a few seconds later."
        : "Replays you save while Rocket League runs show up here, newest first.";

    [RelayCommand]
    void ShowSettings() => OpenSettings?.Invoke();

    // ---- The coach's take on the newest game ----

    [ObservableProperty] public partial ReplayEntry? Latest { get; private set; }

    partial void OnLatestChanged(ReplayEntry? oldValue, ReplayEntry? newValue)
    {
        if (oldValue is not null) oldValue.PropertyChanged -= LatestChanged;
        if (newValue is not null) newValue.PropertyChanged += LatestChanged;
        NotifyHero();
    }

    void LatestChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReplayEntry.TakeNote)) { OnPropertyChanged(nameof(HeroNote)); NoteInTalk(Latest!); }
        else if (Told.Contains(e.PropertyName)) NotifyHero();
    }

    void NotifyHero()
    {
        foreach (var n in (string[])[nameof(HeroTakes), nameof(HeroSession), nameof(HeroSpeaks), nameof(Status), nameof(JohnState), nameof(JohnReaction), nameof(HeroPose), nameof(HeroNote),
                     nameof(HeroAction), nameof(StripTake), nameof(HasStripTake), nameof(JohnUpdates), nameof(JohnAsleep),
                     nameof(HeroShare), nameof(ShowsFix), nameof(ShowNextGame),
                     nameof(GoalAdvises), nameof(GoalKeepsFix), nameof(GoalOwnTag)])
            OnPropertyChanged(n);
        NotifyAsk();
        SyncTalk();
    }

    /// <summary>John says his take on the newest game, for 45 minutes after it was saved.</summary>
    public bool HeroTakes => !HeroSession && Latest is { HasTake: true } l && Clock() - l.Saved < TakeHold;
    /// <summary>After the game closes, John talks about the session, not the newest game, until it starts again.</summary>
    public bool HeroSession => HasSummary && !Restored;
    bool HeroSums => HeroSession && SummaryState == TakeState.Ready;
    /// <summary>His face (window and tray) follows the summary for 45 minutes after the session, as it does a take.</summary>
    bool HoldsSummary => HeroSums && Clock() - _sessionEnd < TakeHold;
    /// <summary>John is saying an AI line (a take or the summary).</summary>
    public bool HeroSpeaks => HeroSums || HeroTakes;

    /// <summary>Roasting while his take is what he says; taking notes from the replay landing until the take is in (errors leave
    /// notes) or while he looks up an answer, unless the game runs; watching while the game runs.</summary>
    public JohnState JohnState => Thinking && !GameRunning ? JohnState.Notes : HeroTakes ? JohnState.Roasting
        : Latest is { Reading: true } or { TakeState: TakeState.Pending } || TakeWaits && Runtime.IsBusy ? JohnState.Notes
        : GameRunning ? JohnState.Watching : JohnState.Idle;

    /// <summary>The clip the coach plays for the state: after a win a celebration, or a laugh when there is something to fix; after a loss
    /// disappointed when there is something to fix, else watching. The same faces for a session's summary (idle when it was even), watching an update download; null while idle.</summary>
    public string? JohnReaction => JohnState switch
    {
        JohnState.Watching => "watching",
        JohnState.Notes => "notes",
        JohnState.Roasting => (Latest!.IsWin, Latest.Call is { NothingToFix: true }) switch
        {
            (true, true) => "win", (true, false) => "laugh", (false, true) => "watching", _ => "loss",
        },
        _ when HoldsSummary => SessionMood switch { "proud" => "win", "shocked" => "watching", "unimpressed" => "loss", _ => null },
        _ when JohnUpdates && Update == UpdateStage.Downloading => "watching",
        _ => null,
    };

    /// <summary>His face for the tray icon: the result, not the model, with a take; the mood otherwise. "roast" is each coach's own face at a loss, but John's is a grin and he never laughs at one.</summary>
    public string HeroPose => JohnState switch
    {
        JohnState.Roasting => Latest!.IsWin ? "proud" : Latest.Call is { NothingToFix: true } ? "shocked" : Settings.Coach == CoachId.John ? "unimpressed" : "roast",
        JohnState.Notes => "notes",
        _ => HoldsSummary ? SessionMood : JohnUpdates ? JohnUpdateFace : Mood.ToString().ToLowerInvariant(),
    };
    public string HeroNote => JohnUpdates ? Update == UpdateStage.Available ? $"You're on {AppVersion}." : UpdateLine
        : HeroRuntime ? RuntimeNote
        : HeroSession
        ? SummaryState is TakeState.Ready or TakeState.None ? $"{When}: {SummaryRecord}." : SummaryNote
        : Latest is { } l
        ? l.TakeState switch
        {
            TakeState.Ready when HeroTakes => $"On your {l.Time} {(l.IsWin ? "win" : "loss")}, {l.Game?.Score.Replace('-', '–')}.",
            TakeState.None or TakeState.Ready => Status,
            _ => l.TakeNote,
        }
        : Status;
    public string HeroAction => JohnUpdates ? UpdateAction : HeroRuntime ? RuntimeAction : Action(HeroSession ? SummaryState : Latest?.TakeState);

    string Action(TakeState? state) => state switch
    {
        TakeState.NoKey when PlanUsageOff => "Turn on plan usage",
        TakeState.NoKey => "Set up the coach",
        TakeState.BadKey => Settings.UseCopilot || Settings.UseChatGpt ? "Sign in again" : "Check it in Settings",
        TakeState.Timeout or TakeState.TooLong or TakeState.Failed => "Try again",
        TakeState.RateLimited => "Try now",
        TakeState.UsedUp when Settings.UseChatGpt => "Manage usage",
        _ => "",
    };

    /// <summary>Signed in with ChatGPT, but the plan isn't allowed to pay (chatgpt.tokens.use.direct not granted).</summary>
    bool PlanUsageOff => Settings.UseChatGpt && !string.IsNullOrEmpty(Settings.ChatGptTokenProtected) && !Settings.ChatGptPlanUsage;

    /// <summary>Opens Settings on the API key row (OpenAI picked). The app wires it; without it plain Settings opens.</summary>
    public Action? OpenSettingsOnKey { get; init; }

    /// <summary>Opens a page in the browser. Tests replace it.</summary>
    public Action<string> OpenUrl { get; set; } = url => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });

    [RelayCommand]
    void UseApiKeyInstead() => (OpenSettingsOnKey ?? ShowSettings)();

    /// <summary>Asks the coach about this one game and tracks the answer on the entry. Never throws but for cancellation.</summary>
    public async Task AskTake(ReplayEntry entry, CancellationToken ct = default, bool autoRetry = true)
    {
        if (entry.Game is not { } game) return;
        var ask = ++entry.Asks;
        entry.SoFar = "";
        if (Settings.UseCopilot) Runtime.CheckStillThere();
        if (NeedsKey)
        {
            AskOnce(entry, TakeState.NoKey);
            return;
        }
        if (RuntimeBlocks)
        {
            AskOnce(entry, TakeState.NoRuntime);
            FetchRuntimeIfNeeded(); // each saved game tries a failed download again
            return;
        }
        if (AskCoach is null) return;
        SetTake(entry, TakeState.Pending);
        Grow(entry, "", entry.TakeNote); // asked again while it was pending: no state changed, but the old words go
        try
        {
            var take = await Listen((soFar, stop) => AskCoach(game, soFar, stop), text =>
            {
                if (ask != entry.Asks) return;
                Grow(entry, entry.SoFar = CoachPrompt.SoFar(text), entry.TakeNote);
            }, ct);
            if (ask != entry.Asks) return;
            using (Together()) // on file before the conversation is built: a game that left the list meanwhile is found only there
            {
                entry.Take = take;
                SetTake(entry, TakeState.Ready);
                Store("take", () => Debriefs.Save(new GameDebrief(game.File, Dashboard.PlayedAt(game) ?? entry.Saved, game.Result, take)));
                SyncTalk();
            }
        }
        catch (CoachTakeException e) when (e.Kind == TakeState.RateLimited && autoRetry)
        {
            if (ask != entry.Asks) return;
            for (var left = (int)Math.Ceiling((e.RetryAfter ?? TimeSpan.FromSeconds(20)).TotalSeconds); left > 0; left--)
            {
                SetTake(entry, TakeState.RateLimited, left);
                await Wait(TimeSpan.FromSeconds(1), ct);
                if (ask != entry.Asks) return; // "Try now" already asked again
            }
            await AskTake(entry, ct, autoRetry: false); // retries once by itself; after that it waits for "Try now"
        }
        catch (CoachTakeException e) when (e.Kind == TakeState.NoRuntime && ask == entry.Asks)
        {
            // Copilot was removed after the take was asked: it waits for the next download. Already back: asked once more.
            Runtime.CheckStillThere();
            if (RuntimeBlocks || autoRetry) await AskTake(entry, ct, autoRetry: false);
            else SetTake(entry, TakeState.Failed);
        }
        catch (CoachTakeException e) when (ask == entry.Asks) { SetTake(entry, e.Kind); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && ask == entry.Asks) { SetTake(entry, TakeState.Timeout); }
        catch (Exception e) when (e is not OperationCanceledException && ask == entry.Asks) { SetTake(entry, TakeState.Failed); }
    }

    /// <summary>Only the newest game asks for a key or waits for the download; older ones stay quiet, also one whose read ended last or that is
    /// no longer on the list.</summary>
    void AskOnce(ReplayEntry entry, TakeState state)
    {
        // The game saved last is the one he talks about, also when it was played before others on the list.
        if (entry != Latest && Replays.TakeWhile(r => r != entry).Append(Latest).Any(r => r?.TakeState == state)) { SetTake(entry, TakeState.None); return; }
        foreach (var r in Replays.Where(r => r != entry && r.TakeState == state)) SetTake(r, TakeState.None);
        SetTake(entry, state);
    }

    string BadKeyNote => Settings.UseChatGpt ? "ChatGPT signed you out. Sign in again in Settings."
        : Settings.UseCopilot ? "GitHub signed you out. Sign in again in Settings." : "The AI endpoint turned your key down.";
    // OpenAI gives no reset time for a plan's limit, so the line names none.
    string UsedUpNote => Settings.UseChatGpt ? "Your ChatGPT plan's limit is reached." : "Your Copilot allowance is used up until the 1st.";

    /// <summary>Sets a take state with its line, in the coach's name. <paramref name="retryIn"/> is the rate-limit countdown.</summary>
    public void SetTake(ReplayEntry e, TakeState state, int? retryIn = null)
    {
        using var held = Together();
        var john = Settings.CoachFirst;
        e.TakeNote = state switch
        {
            TakeState.NoKey when PlanUsageOff => $"Turn on plan usage in Settings and {john} has a take on every game.",
            TakeState.NoKey => $"Set up the coach in Settings and {john} has a take on every game.",
            TakeState.Pending => $"{john} is watching the replay…",
            TakeState.BadKey => BadKeyNote,
            TakeState.UsedUp => UsedUpNote,
            TakeState.RateLimited => retryIn is { } n ? $"The AI says too many requests. Trying again in {n} s." : "The AI says too many requests.",
            TakeState.Timeout or TakeState.TooLong or TakeState.Failed => NoReplyLine(state, e.SoFar),
            _ => "",
        };
        e.TakeState = state;
    }

    /// <summary>Bumped by a pick in Settings; a replay read started under an older one drops its result.</summary>
    int _generation;

    /// <summary>
    /// A new player was picked in Settings: tonight is rebuilt from scratch. Entries, takes and the summary are dropped
    /// (pending takes and summaries see their ask count move and discard their answer) and tonight's replay files are
    /// read again for the current player. A pick during those reads starts over the same way.
    /// </summary>
    public Task OnPlayerChanged(CancellationToken ct = default)
    {
        using var held = Together();
        _generation++;
        RecountWaits = false; // those were the old player's games
        var restored = Restored || LastSession;
        Restored = LastSession = false; // a restored session was the old player's: it goes, rather than being read again for the new one
        ClearTalk();
        List<ReplayEntry> tonight = restored ? [] : [.. Replays.Reverse().Where(r => r.Path is not null)]; // oldest first
        foreach (var r in Replays.Union(_told.Values)) r.Asks++;
        _told.Clear();
        _summing = _late = null;
        Summary = null;
        SummaryTake = "";
        SetSummary(TakeState.None);
        _analysing = 0;
        _summaryWaits = !GameRunning && SessionStart is not null && tonight.Count > 0; // the game already closed: sum up again once all are read
        Replays.Clear();
        Latest = null;
        NewOffer(); // the goal itself went with the old player (GoalStore.SetPlayer)
        OnPropertyChanged(nameof(HasReplays));
        OnPropertyChanged(nameof(ShowSession));
        OnPropertyChanged(nameof(Status));
        Refresh();
        NotifyHero();

        _analysing++; // held while the reads start, so one finishing at once cannot sum up the night early
        // Only the newest game gets John's take again, as when it was saved; older ones are not asked all at once.
        foreach (var old in tonight) _ = Add(old.Path!, old.Saved, ct, askTake: old == tonight[^1]);
        Settled(ct);
        return Task.CompletedTask;
    }

    public Task OnReplaySaved(string path, CancellationToken ct = default) => Add(path, Clock(), ct);

    Task Add(string path, DateTime now, CancellationToken ct, bool askTake = true)
    {
        var entry = new ReplayEntry(Clock24(now), "New replay") { Saved = now, Path = path, Reading = Analyze is not null };
        using (Together())
        {
            Restored = false;
            DropLastSession();
            Replays.Insert(0, entry);
            if (!Thinking) TalkOpen = false; // the new game's take is the last thing between you, unless an answer is on its way
            Latest = entry;
            OnPropertyChanged(nameof(HasReplays));
            OnPropertyChanged(nameof(ShowSession));
            OnPropertyChanged(nameof(Status));
            NotifyHero();
        }
        return Analyze is null ? Task.CompletedTask : Fill(entry, path, Analyze, ct, askTake);
    }

    async Task Fill(ReplayEntry entry, string path, Func<string, CancellationToken, Task<RocketLeagueMetrics?>> analyze, CancellationToken ct, bool askTake)
    {
        var generation = _generation; // a pick meanwhile rebuilds tonight and reads this replay again itself
        _analysing++;
        _lastRead = Clock();
        var analysed = false;
        try
        {
            var written = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : Clock().ToUniversalTime();
            var game = await analyze(path, ct);
            if (generation != _generation) return;
            if (game is not null && !History.Add(game, written)) game = null;
            if (game is null) { entry.Details = "Couldn't find you in this replay."; return; }
            using (Together())
            {
                entry.Title = GameNotes.Headline(game);
                entry.Details = GameNotes.Details(game);
                entry.IsWin = game.Result == "W";
                entry.Game = game;
            }
            await Task.Run(History.Save, ct);
            if (generation != _generation) return;
            if (History.EarlierCopy(game) is { } first)
            {
                using var held = Together();
                // Saved twice (e.g. again from match history): the first copy counts, like rl_analyze.py.
                entry.Game = null;
                entry.IsWin = false;
                entry.Duplicate = true;
                entry.Reading = false; // nothing left to read or ask: the notepad goes away with it
                entry.Title = "Saved twice";
                var at = Dashboard.PlayedAt(first);
                var when = at is not { } t ? "" : t.Date == Clock().Date ? $"{Clock24(t)} " : $"{DayAndTime(t)} ";
                entry.Details = $"Same match as your {when}{(first.Result == "W" ? "win" : "loss")}. Counted once.";
                if (Latest == entry) Latest = Replays.FirstOrDefault(r => r != entry && r.Game is not null);
                OnPropertyChanged(nameof(Status));
                NotifyHero();
                return;
            }
            using (Together())
            {
                Place(entry);
                entry.Vs = Baseline.Compare(game, History.AllGames());
                Refresh();
                entry.Call = GameCall.For(game, entry.Vs, FocusFor(game));
            }
            analysed = true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            entry.Details = "Couldn't read this replay. It may still be saving, or be from an older game version.";
        }
        finally
        {
            if (generation == _generation) Settled(ct);
            if (!(analysed && askTake)) entry.Reading = false;
            OnPropertyChanged(nameof(Status)); // an old game, or one that could not be read, does not count
        }
        if (analysed && askTake)
        {
            var asking = AskTake(entry, ct); // sets Pending before its first await, so John goes straight from reading to waiting
            entry.Reading = false;
            await asking;
        }
    }

    /// <summary>The list goes by when the matches were played, newest first: one saved late moves down to its place.</summary>
    void Place(ReplayEntry entry)
    {
        entry.Time = entry.Game is { } game && !OfSession(game) ? DayAndTime(entry.Played) : Clock24(entry.Played);
        OnPropertyChanged(nameof(SessionHeader)); // an old game changes it
        var from = Replays.IndexOf(entry);
        if (from < 0) return; // a new session took the list's place meanwhile
        var to = Replays.Where((r, i) => r.Played > entry.Played || r.Played == entry.Played && i < from).Count();
        if (to != from) Replays.Move(from, to);
    }

    /// <summary>The game closed while replays were still being read: once the last one is in, sum up the whole session.</summary>
    void Settled(CancellationToken ct)
    {
        if (--_analysing > 0) return;
        using var held = Together();
        if (GoalRunning) Refresh(); // its baseline or verdict waited for the last read, also when that one failed
        if (_summaryWaits) { _summaryWaits = false; _ = EndSession(ct); }
        RecountIfClosed();
    }

    // ---- The session: games saved since Rocket League started, summed up when it closes ----

    /// <summary>Asks the coach to sum up a session; throws <see cref="CoachTakeException"/> like <see cref="AskCoach"/>.</summary>
    public Func<SessionVsUsual, Action<string>, CancellationToken, Task<string>>? AskSession { get; init; }

    /// <summary>The coach's words per game and per session; in memory now, file-backed in issue #4.</summary>
    public IDebriefStore Debriefs { get; init; } = new InMemoryDebriefStore();

    /// <summary>When Rocket League last started.</summary>
    public DateTime? SessionStart { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSummary), nameof(SummaryRecord), nameof(SummaryDots), nameof(SessionMood), nameof(SummaryLine),
        nameof(SummaryTitle))]
    public partial SessionVsUsual? Summary { get; private set; }
    [ObservableProperty] public partial TakeState SummaryState { get; private set; }
    [ObservableProperty] public partial string SummaryTake { get; private set; } = "";
    /// <summary>The pending or error line in place of the summary.</summary>
    [ObservableProperty] public partial string SummaryNote { get; private set; } = "";
    partial void OnSummaryChanged(SessionVsUsual? value) => NotifyHero();
    partial void OnSummaryStateChanged(TakeState value) => NotifyHero();
    partial void OnSummaryTakeChanged(string value) => NotifyHero();
    partial void OnSummaryNoteChanged(string value) => NotifyHero();
    /// <summary>The summary asked for last, and one whose first words were on screen when the next session started.</summary>
    SummaryAsk? _summing, _late;
    DateTime _sessionEnd;
    /// <summary>Replays still being read, and whether the closed session's summary waits for them.</summary>
    int _analysing;
    DateTime _lastRead; // when the newest of them started
    bool _summaryWaits;

    public bool HasSummary => Summary is not null && !GameRunning;
    public string SummaryTitle => Summary is { } s ? TitleOf(s, When) : When;
    static string TitleOf(SessionVsUsual s, string when) => s.Games == 1 ? $"{when}'s game" : when;

    /// <summary>The session in time words: Tonight (it started today), Last night (yesterday), else the weekday.</summary>
    public string When => WhenWas(SessionStart ?? Clock());
    string WhenWas(DateTime start) => (Clock().Date - start.Date).Days switch
    {
        <= 0 => "Tonight",
        1 => "Last night",
        _ => start.ToString("dddd", CultureInfo.InvariantCulture),
    };
    string WhenOf => When is "Tonight" or "Last night" ? When.ToLowerInvariant() : When;

    /// <summary>"This session" while it is today's, "Saved this session" with a game from before it on the list; a restored older one says when it was, and so does the last one while the next has no games.</summary>
    public string SessionHeader => LastSession ? WhenWas(Replays[^1].Saved) is not "Tonight" and var was ? $"{was}'s session" : "Last session"
        : GameRunning || When == "Tonight" ? Replays.Any(r => r.Game is { } g && !OfSession(g)) ? "Saved this session" : "This session" : $"{When}'s session";

    /// <summary>After a restart John's summary is also in the strip as a quote, and he says his usual line.</summary>
    public string StripTake => Restored && SummaryState == TakeState.Ready ? $"“{SummaryTake}”" : "";
    public bool HasStripTake => StripTake.Length > 0;
    public string SummaryRecord => Summary is { } s ? RecordOf(s) : "";
    static string RecordOf(SessionVsUsual s) => $"{s.Wins} W · {s.Losses} L in {Played(s.Played)}";
    public IReadOnlyList<ResultDot> SummaryDots => [.. SessionGames().Select(g => new ResultDot(g.Result == "W"))];
    /// <summary>John's face for the summary: proud with more wins, smug when even; with more losses unimpressed, or shocked when nothing
    /// needs fixing.</summary>
    public string SessionMood => Summary is { } s && s.Wins != s.Losses ? s.Wins > s.Losses ? "proud" : s.Fix is null ? "shocked" : "unimpressed" : "smug";

    /// <summary>The stat John's summary is about (the one to fix, else the one that went well), as a sentence with its numbers.</summary>
    public string SummaryLine
    {
        get
        {
            if (Summary is not { } s) return "";
            if (s.Fix is null && s.WentWell is (var inWins, { PerfectShots: > 0 and var shots }))
                return $"Shots on target in {WhenOf}'s {(inWins ? "wins" : "losses")}: {shots} of {shots}.";
            if ((s.Fix ?? s.WentWell) is var (win, st))
                return $"{st.Label} in {WhenOf}'s {(win ? "wins" : "losses")}: {st.ThisText} a game"
                       + (st.Usual is null ? "." : $", your usual {(win ? "win" : "loss")} has {st.UsualText}.");
            if (s.InWins is { FirstOfKind: true } || s.InLosses is { FirstOfKind: true }) return $"Not enough history to compare yet. {When} sets the bar.";
            // A stat that got worse, or a loss a teammate decided: not a usual night, and nothing to correct either.
            return s.TeammateLosses > 0 || s.Stats.Any(x => x.Stat.Worse) ? "Nothing stands out." : $"{When} looked like your usual games. Nothing stands out.";
        }
    }

    static string Played(TimeSpan t) => t.TotalMinutes < 60 ? $"{Math.Max(1, (int)t.TotalMinutes)} min" : CoachLine.Duration(t);

    /// <summary>This session's analysed games, oldest first.</summary>
    IReadOnlyList<RocketLeagueMetrics> SessionGames() => LastSession ? [] : [.. Replays.Select(r => r.Game).OfType<RocketLeagueMetrics>().Where(OfSession).Reverse()];

    /// <summary>Not a game from before this session whose replay was saved during it. A session put back from file is what the file says.</summary>
    bool OfSession(RocketLeagueMetrics game) => Restored || LastSession || !(Dashboard.PlayedAt(game) < SessionStart);

    /// <summary>The call already made on a game of this session.</summary>
    GameCall? CallOf(RocketLeagueMetrics game) => Replays.FirstOrDefault(r => ReferenceEquals(r.Game, game))?.Call;

    /// <summary>When the running game process started (App reads it from the process); null when it is not running.</summary>
    public Func<DateTime?> GameStartedAt { get; init; } = () => null;

    void StartSession()
    {
        Restored = false;
        ClearTalk(gameStarts: true);
        SessionStart = GameStartedAt() ?? Clock();
        (_late, _summing) = (_summing is { State: TakeState.Pending, SoFar.Length: > 0 } growing ? growing : null, null);
        Summary = null;
        SummaryTake = "";
        SetSummary(TakeState.None);
        _summaryWaits = false;
        LastSession = Replays.Count > 0;
        // The app (re)started while Rocket League was already running: pick up the games saved since it started.
        if (SessionStart < Clock().AddMinutes(-1) && History.AllGames().Where(g => Dashboard.PlayedAt(g) >= SessionStart).ToList() is { Count: > 0 } played)
        {
            DropLastSession();
            Latest = null;
            Fill(played);
        }
        else
        {
            if (!LastSession && SavedSession() is var (_, games)) FillLast(games);
            Latest = null; // John talks about this session
        }
        OnPropertyChanged(nameof(HasReplays));
        OnPropertyChanged(nameof(ShowSession));
        OnPropertyChanged(nameof(SessionHeader));
    }

    /// <summary>Lists these as the last session's. John has nothing to say about it: he talks about this session, or its summary.</summary>
    void FillLast(List<RocketLeagueMetrics> games)
    {
        Fill(games);
        LastSession = true;
        Latest = null;
    }

    void DropLastSession()
    {
        if (!LastSession) return;
        LastSession = false;
        Replays.Clear();
    }

    /// <summary>The last session, with its games, and John's summary of it. The summary is null when the app was quit before Rocket League closed:
    /// those games came after the last session on file. Games missing from the history (another player, a cleared cache) are left out.</summary>
    (SessionDebrief? Summed, List<RocketLeagueMetrics> Games)? SavedSession()
    {
        var last = Debriefs.Sessions().LastOrDefault();
        var newer = History.AllGames().Where(g => Dashboard.PlayedAt(g) > (last?.End ?? DateTime.MinValue)).OrderBy(Dashboard.PlayedAt).ToList();
        if (newer.Count > 0)
        {
            // It starts where the play log or the gap between games says, whichever is earlier: the log starts late when the app did.
            var end = Dashboard.PlayedAt(newer[^1]);
            var start = PlaySessions.Where(p => p.Start <= end && p.End >= end).Append(Dashboard.Sessions([], newer)[^1]).Min(p => p.Start);
            return (null, [.. newer.Where(g => Dashboard.PlayedAt(g) >= start)]);
        }
        return last is not null && History.AllGames().Where(g => last.Files.Contains(g.File, StringComparer.OrdinalIgnoreCase)).ToList() is { Count: > 0 } games ? (last, games) : null;
    }

    /// <summary>Puts already-analysed games back on the session list, newest first, with their takes and verdicts.</summary>
    void Fill(IEnumerable<RocketLeagueMetrics> games)
    {
        var all = History.AllGames();
        foreach (var g in games.OrderBy(g => Dashboard.PlayedAt(g)))
        {
            var at = Dashboard.PlayedAt(g) ?? Clock();
            var e = new ReplayEntry(Clock24(at), GameNotes.Headline(g))
            {
                Saved = at, Path = ReplayPath(g.File), IsWin = g.Result == "W", FromHistory = true,
            };
            ShowNumbers(e, g, all);
            if (Debriefs.Game(g.File)?.Take is { } take) { e.Take = take; e.TakeState = TakeState.Ready; }
            var i = 0;
            while (i < Replays.Count && Replays[i].Played > at) i++; // newest first, also between games saved in this run
            Replays.Insert(i, e);
        }
        if (Replays.Count > 0 && (Latest is null || Replays[0].Saved > Latest.Saved)) Latest = Replays[0];
    }

    /// <summary>Everything on a card that comes from the history: the game's numbers, its goals against and how it compares with the games up to it.</summary>
    void ShowNumbers(ReplayEntry e, RocketLeagueMetrics g, IReadOnlyList<RocketLeagueMetrics> all)
    {
        e.Game = g;
        e.Details = GameNotes.Details(g);
        e.Vs = Baseline.Compare(g, [.. all.Where(h => Dashboard.PlayedAt(h) <= e.Saved)]);
        e.Call = GameCall.For(g, e.Vs, FocusFor(g));
    }

    /// <summary>
    /// Saved games were counted again: the cards put back from the history, and their summary's numbers, show what the next start would.
    /// The coach's words stay as he said them.
    /// </summary>
    public void ShowRecounted()
    {
        using var held = Together();
        var all = History.AllGames();
        var cards = Replays.Where(r => r.FromHistory && r.Game is not null).ToList();
        if (cards.Count == 0) return;
        foreach (var e in cards) ShowNumbers(e, all.FirstOrDefault(g => g.File == e.Game!.File) ?? e.Game!, all);
        if (Summary is not { } s) return;
        // Not a game saved since the session ended: the summary is not about it.
        Summary = Baseline.Session([.. SessionGames().Where(g => !(Dashboard.PlayedAt(g) > _sessionEnd))], [.. all.Where(g => Dashboard.PlayedAt(g) < SessionStart)], s.Played, CallOf);
    }

    /// <summary>Times on cards: always 24-hour with a colon, whatever the machine's time separator.</summary>
    static string DayAndTime(DateTime t) => $"{t.ToString("ddd", CultureInfo.InvariantCulture)} {Clock24(t)}";
    static string Clock24(DateTime t) => t.ToString("HH':'mm", CultureInfo.InvariantCulture);

    /// <summary>A replay file's full path (App: in the watched folder), so a game put back on the list can be read again.</summary>
    public Func<string, string> ReplayPath { get; init; } = file => file;

    /// <summary>
    /// After the startup scan reads replays saved while the app was closed: puts this session's games that are not on the list
    /// yet back on it (the app restarted mid-session and games were played in between).
    /// </summary>
    public void CatchUp()
    {
        using var held = Together();
        var listed = Replays.Select(r => r.Game?.File ?? System.IO.Path.GetFileName(r.Path ?? "")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missed = History.AllGames().Where(g => GameRunning && Dashboard.PlayedAt(g) >= SessionStart && !listed.Contains(g.File)).ToList();
        if (missed.Count == 0) { CatchUpLast(listed); return; }
        DropLastSession();
        Fill(missed);
        ListChanged();
    }

    /// <summary>The same for the last session on the list, when the app was quit before its last games were saved. A session played after it
    /// takes its place, and its summary goes: that one is not about these games. Cards that stay are left alone, so an open one stays open.</summary>
    void CatchUpLast(HashSet<string> listed)
    {
        if (!(LastSession || Restored) || SavedSession() is not (null, var games)) return;
        var missed = games.Where(g => !listed.Contains(g.File)).ToList();
        if (missed.Count == 0) return;
        if (missed.Count == games.Count)
        {
            Restored = LastSession = false;
            Replays.Clear();
            _summing = null;
            Summary = null;
            SummaryTake = "";
            SetSummary(TakeState.None);
        }
        FillLast(missed);
        ListChanged();
    }

    void ListChanged()
    {
        OnPropertyChanged(nameof(HasReplays));
        OnPropertyChanged(nameof(ShowSession));
        OnPropertyChanged(nameof(SessionHeader));
        OnPropertyChanged(nameof(Status));
        NotifyHero();
    }

    /// <summary>
    /// At launch with the game closed: brings back the last session as it was left, its games, their takes and the summary,
    /// until Rocket League starts again.
    /// </summary>
    public void Restore()
    {
        using var held = Together();
        // Rocket League is already running: its session starts now, rather than the old one with its summary showing until the first poll.
        if (GameStartedAt() is not null) { GameRunning = true; return; }
        if (GameRunning || SavedSession() is not var (last, games)) return;
        if (last is null)
        {
            FillLast(games);
            OnPropertyChanged(nameof(HasReplays));
            OnPropertyChanged(nameof(ShowSession));
            return;
        }
        SessionStart = last.Start;
        _sessionEnd = last.End;
        Fill(games);
        // Played time as the summary had it: the play log's session around its end, else the games' own lengths.
        var played = PlaySessions.LastOrDefault(p => p.Start <= last.End && p.End >= last.End.AddMinutes(-5)) is { End.Ticks: > 0 } p
            ? p.Length : TimeSpan.FromSeconds(games.Sum(g => g.LengthSeconds));
        Summary = Baseline.Session(games, [.. History.AllGames().Where(g => Dashboard.PlayedAt(g) < last.Start)], played, CallOf);
        SummaryTake = last.Summary ?? "";
        SetSummary(last.Summary is not null ? TakeState.Ready : NeedsKey ? TakeState.NoKey : TakeState.None);
        Restored = true;
        OnPropertyChanged(nameof(HasReplays));
        OnPropertyChanged(nameof(ShowSession));
        OnPropertyChanged(nameof(SessionHeader));
        OnPropertyChanged(nameof(SummaryTitle));
        OnPropertyChanged(nameof(SummaryLine));
        NotifyHero();
    }

    /// <summary>
    /// Builds the summary of this session's games against everything before them, then asks the coach to sum it up. While
    /// replays are still being read it shows the numbers so far and waits; the last one to finish calls this again, so the
    /// coach is asked once, about every game.
    /// </summary>
    public async Task EndSession(CancellationToken ct = default)
    {
        var games = SessionGames();
        _summaryWaits = _analysing > 0;
        if (games.Count > 0)
        {
            // The play log's session, if it just ended; otherwise the games' own lengths.
            var played = PlaySessions.Count > 0 && PlaySessions[^1].End >= _sessionEnd.AddMinutes(-5)
                ? PlaySessions[^1].Length
                : TimeSpan.FromSeconds(games.Sum(g => g.LengthSeconds));
            using (Together())
            {
                if (_late?.Session.Start == SessionStart) _late = null; // the same session, closed once more: only the new summary counts
                Summary = Baseline.Session(games, History.AllGames(), played, CallOf);
                SaveSession(null);
            }
        }
        if (Summary is null) return;
        if (_summaryWaits) { SetSummary(NeedsKey ? TakeState.NoKey : TakeState.Pending); return; }
        await AskSummary(ct);
    }

    /// <summary>Asks the coach for the summary and tracks the answer. Never throws but for cancellation.</summary>
    public Task AskSummary(CancellationToken ct = default) =>
        Summary is { } s ? AskSummary(_summing = new(s, Session(s, null)), ct) : Task.CompletedTask;

    async Task AskSummary(SummaryAsk asked, CancellationToken ct = default, bool autoRetry = true)
    {
        asked.SoFar = "";
        if (Settings.UseCopilot) Runtime.CheckStillThere();
        if (NeedsKey) { SetSummary(asked, TakeState.NoKey); return; }
        if (RuntimeBlocks) { SetSummary(asked, TakeState.NoRuntime); FetchRuntimeIfNeeded(); return; }
        if (AskSession is null) return;
        SetSummary(asked, TakeState.Pending);
        Grow(asked.Session.Start, "", SummaryLineFor(TakeState.Pending, "")); // as in AskTake
        try
        {
            var take = await Listen((soFar, stop) => AskSession(asked.Numbers, soFar, stop), text =>
            {
                if (asked != _summing && asked != _late) return;
                Grow(asked.Session.Start, asked.SoFar = CoachPrompt.SoFar(text), SummaryLineFor(TakeState.Pending, ""));
            }, ct);
            SetSummary(asked, TakeState.Ready, take);
        }
        catch (CoachTakeException e) when (e.Kind == TakeState.NoRuntime && (asked == _summing || asked == _late)) // as in AskTake
        {
            Runtime.CheckStillThere();
            if (RuntimeBlocks || autoRetry) await AskSummary(asked, ct, autoRetry: false);
            else SetSummary(asked, TakeState.Failed);
        }
        // No countdown here: a rate-limited summary waits for "Try now".
        catch (CoachTakeException e) { SetSummary(asked, e.Kind); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { SetSummary(asked, TakeState.Timeout); }
        catch (Exception e) when (e is not OperationCanceledException) { SetSummary(asked, TakeState.Failed); }
    }

    /// <summary>What came of asking: for the session on screen, or for the one before it that still had words to come. Any other is dropped.</summary>
    void SetSummary(SummaryAsk asked, TakeState state, string? take = null)
    {
        using var held = Together();
        asked.State = state;
        if (asked == _summing)
        {
            if (take is not null) SummaryTake = take;
            SetSummary(state);
            if (take is not null) SaveSession(take);
        }
        else if (asked == _late)
        {
            if (take is not null)
            {
                Store("session", () => Debriefs.Save(asked.Session with { Summary = take }));
                _late = null;
            }
            SyncTalk();
        }
    }

    /// <summary>Sets the summary's state with its line, in the coach's name.</summary>
    public void SetSummary(TakeState state)
    {
        using var held = Together();
        SummaryNote = SummaryLineFor(state, _summing?.SoFar ?? "");
        SummaryState = state;
    }

    string SummaryLineFor(TakeState state, string soFar)
    {
        var john = Settings.CoachFirst;
        return state switch
        {
            TakeState.NoKey when PlanUsageOff => $"Turn on plan usage in Settings and {john} sums up every session.",
            TakeState.NoKey => $"Set up the coach in Settings and {john} sums up every session.",
            TakeState.Pending => $"{john} is going over tonight…",
            TakeState.BadKey => BadKeyNote,
            TakeState.UsedUp => UsedUpNote,
            TakeState.RateLimited => "The AI says too many requests.",
            TakeState.Timeout or TakeState.TooLong or TakeState.Failed => NoReplyLine(state, soFar),
            _ => "",
        };
    }

    void SaveSession(string? take)
    {
        if (Summary is { } s) Store("session", () => Debriefs.Save(Session(s, take)));
    }

    SessionDebrief Session(SessionVsUsual s, string? take) =>
        new(SessionStart ?? _sessionEnd - s.Played, _sessionEnd, [.. SessionGames().Select(g => g.File)], s.Wins, s.Losses, take);
}
