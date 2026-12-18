using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.ViewModels;

public partial class ReplayEntry(string time, string title) : ObservableObject
{
    public string Time { get; } = time;
    [ObservableProperty] public partial string Title { get; set; } = title;
    [ObservableProperty] public partial string Details { get; set; } = "Reading the replay…";
    [ObservableProperty] public partial bool IsWin { get; set; }

    /// <summary>When the replay was saved; the take holds John's bubble for a while after this.</summary>
    public DateTime Saved { get; init; }
    public RocketLeagueMetrics? Game { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTake))]
    public partial TakeState TakeState { get; set; }
    /// <summary>The coach's one or two lines on this game.</summary>
    [ObservableProperty] public partial string Take { get; set; } = "";
    /// <summary>The pending or error line under John's bubble.</summary>
    [ObservableProperty] public partial string TakeNote { get; set; } = "";
    public bool HasTake => TakeState == TakeState.Ready;
    /// <summary>Bumped on every ask, so a rate-limit countdown stops once something else asked again.</summary>
    internal int Asks;
}

public enum TakeState { None, NoKey, Pending, Ready, BadKey, Timeout, RateLimited, Failed }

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

    /// <summary>Asks the coach for his take on one game; throws <see cref="CoachTakeException"/> when the endpoint says no.</summary>
    public Func<RocketLeagueMetrics, CancellationToken, Task<string>>? AskCoach { get; init; }
    public TimeSpan TakeTimeout { get; init; } = TimeSpan.FromSeconds(20);
    /// <summary>The rate-limit countdown's one-second tick.</summary>
    public Func<TimeSpan, CancellationToken, Task> Wait { get; init; } = Task.Delay;
    /// <summary>How long a take holds John's bubble before his usual line comes back.</summary>
    public static readonly TimeSpan TakeHold = TimeSpan.FromMinutes(45);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoachName), nameof(Status), nameof(NeedsKey), nameof(EmptyHint), nameof(KeyHint))]
    [NotifyPropertyChangedFor(nameof(Coach))]
    public partial Settings Settings { get; set; } = settings;

    partial void OnSettingsChanged(Settings value)
    {
        NotifyHero();
        // A key was just added or fixed in Settings: the newest game gets its take now.
        if (Latest is { TakeState: TakeState.NoKey or TakeState.BadKey } l && !NeedsKey) _ = AskTake(l);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(EmptyHint))]
    public partial bool GameRunning { get; set; }

    public ObservableCollection<ReplayEntry> Replays { get; } = [];

    public string CoachName => Settings.CoachName;
    public bool HasReplays => Replays.Count > 0;
    /// <summary>The session list shows once there is anything to show; before the first game the onboarding card covers it.</summary>
    public bool ShowSession => HasReplays || HasGames;
    public bool NeedsKey => string.IsNullOrEmpty(Settings.AiKeyProtected) || string.IsNullOrWhiteSpace(Settings.AiModel);

    public string Status => (GameRunning, Replays.Count) switch
    {
        (false, _) => $"{Settings.CoachFirst} is on the couch until Rocket League starts.",
        (true, 0) => $"{Settings.CoachFirst} is watching. Save a replay and he'll have notes.",
        (true, var n) => $"{n} {(n == 1 ? "replay" : "replays")} this session. {Settings.CoachFirst} is taking notes.",
    };

    // ---- Dashboard ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWeek), nameof(IsMonth), nameof(IsAll))]
    public partial DashboardPeriod Period { get; set; } = DashboardPeriod.Month;

    partial void OnPeriodChanged(DashboardPeriod value) => Refresh();
    partial void OnGameRunningChanged(bool value) => Refresh();

    public bool IsWeek { get => Period == DashboardPeriod.Week; set { if (value) Period = DashboardPeriod.Week; } }
    public bool IsMonth { get => Period == DashboardPeriod.Month; set { if (value) Period = DashboardPeriod.Month; } }
    public bool IsAll { get => Period == DashboardPeriod.All; set { if (value) Period = DashboardPeriod.All; } }

    /// <summary>Widest a wins-vs-losses bar gets, in pixels.</summary>
    public const double BarMax = 240;
    /// <summary>Tallest a day bar gets, in pixels.</summary>
    public const double DayBarMax = 44;

    [ObservableProperty] public partial string Coach { get; private set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MoodArt), nameof(CanBlink))]
    public partial CoachMood Mood { get; private set; } = CoachMood.Smug;
    /// <summary>John on the couch, wearing the face that goes with his line.</summary>
    public string MoodArt => $"/Assets/john/couch-{Mood.ToString().ToLowerInvariant()}.svg";
    /// <summary>Only open eyes blink; asleep, proud and shocked faces hold still.</summary>
    public bool CanBlink => HeroTakes ? !Latest!.IsWin : Mood is CoachMood.Smug or CoachMood.Watching or CoachMood.Unimpressed;
    [ObservableProperty] public partial string? NextGame { get; private set; }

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

    /// <summary>Rebuilds every dashboard number and the coach's line from history and playtime.</summary>
    public void Refresh()
    {
        var now = Clock();
        var games = History.Games();
        var stats = Dashboard.Build(games, PlaySessions, Period, now);
        var prev = Dashboard.Previous(games, PlaySessions, Period, now);
        var sessions = Dashboard.Sessions(PlaySessions, games);
        var says = CoachLine.For(games, sessions, stats, GameRunning, now);
        Coach = says.Text;
        Mood = says.Mood;
        NextGame = CoachLine.NextGame(stats);

        static string F(double v) => v.ToString("0.0", CultureInfo.CurrentCulture);
        static string Pct(double v) => v.ToString("0", CultureInfo.CurrentCulture) + "%";
        static string Hours(TimeSpan t) => t.TotalHours >= 10 ? $"{t.TotalHours:0} h"
            : t.TotalHours >= 1 ? $"{t.TotalHours:0.0} h" : $"{Math.Max(1, (int)t.TotalMinutes)} min";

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
        HasComparisons = stats.Wins > 0 && stats.Losses > 0;
        var worst = stats.BiggestGap;
        Comparisons = [.. stats.WinsVsLosses.Where(s => !s.Outcome).OrderByDescending(s => s.LossGap).Select(s =>
        {
            var top = Math.Max(Math.Max(s.Wins, s.Losses), 1e-9);
            return new ComparisonRow(s.Label, s.Percent ? Pct(s.Wins) : F(s.Wins), s.Percent ? Pct(s.Losses) : F(s.Losses),
                BarMax * s.Wins / top, BarMax * s.Losses / top, s == worst);
        })];
        ComparisonHint = HasComparisons
            ? worst is null ? "Per match, worst gap first. Nothing stands out yet." : "Per match, worst gap first."
            : "Needs at least one win and one loss in this period.";

        HasMateLeft = stats.Losses > 0;
        MateLeftCount = $"{stats.LossesMateLeft} of {stats.Losses}";
        MateLeftDots = [.. Enumerable.Range(0, stats.Losses).Select(i => new LeftDot(i < stats.LossesMateLeft))];
        NotifyHero(); // also where a take's 45 minutes run out: the app refreshes every minute
    }

    static Change Points(double d) => Math.Abs(d) < 0.5
        ? new("± 0 pts", false, false)
        : new($"{(d > 0 ? "↑" : "↓")} {Math.Abs(d):0} pts", d > 0, d < 0);

    static Change? Step(double now, double? before)
    {
        if (before is not { } b) return null;
        var d = now - b;
        return Math.Abs(d) < 0.05
            ? new("± 0", false, false)
            : new($"{(d > 0 ? "↑" : "↓")} {Math.Abs(d).ToString("0.0", CultureInfo.CurrentCulture)}", d > 0, d < 0);
    }

    public string KeyHint => $"Add an AI key and {Settings.CoachFirst} talks about each game, not just the numbers.";

    public string EmptyHint => GameRunning
        ? "Save a replay in-game with your replay keybind. It shows up here a few seconds later."
        : "Replays you save while Rocket League runs show up here, newest first.";

    [RelayCommand]
    void ShowSettings() => OpenSettings?.Invoke();

    // ---- The coach's take on the newest game: it speaks from John's bubble ----

    [ObservableProperty] public partial ReplayEntry? Latest { get; private set; }

    partial void OnLatestChanged(ReplayEntry? oldValue, ReplayEntry? newValue)
    {
        if (oldValue is not null) oldValue.PropertyChanged -= LatestChanged;
        if (newValue is not null) newValue.PropertyChanged += LatestChanged;
        NotifyHero();
    }

    void LatestChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => NotifyHero();

    void NotifyHero()
    {
        foreach (var n in (string[])[nameof(HeroTakes), nameof(HeroLine), nameof(HeroArt), nameof(HeroNote), nameof(HeroPending),
                     nameof(HeroAction), nameof(HeroHasAction)])
            OnPropertyChanged(n);
    }

    /// <summary>John says his take on the newest game, for 45 minutes after it was saved.</summary>
    public bool HeroTakes => Latest is { HasTake: true } l && Clock() - l.Saved < TakeHold;
    public string HeroLine => HeroTakes ? Latest!.Take : Coach;
    /// <summary>With a take his face follows the result, not the model: proud after a win, unimpressed after a loss.</summary>
    public string HeroArt => HeroTakes ? $"/Assets/john/couch-{(Latest!.IsWin ? "proud" : "unimpressed")}.svg" : MoodArt;
    public string HeroNote => Latest is { } l
        ? l.TakeState switch
        {
            TakeState.Ready when HeroTakes => $"On your {l.Time} {(l.IsWin ? "win" : "loss")}, {l.Game?.Score.Replace('-', '–')}.",
            TakeState.None or TakeState.Ready => Status,
            _ => l.TakeNote,
        }
        : Status;
    public bool HeroPending => Latest is { TakeState: TakeState.Pending };
    public string HeroAction => Latest?.TakeState switch
    {
        TakeState.NoKey => "Add an AI key",
        TakeState.BadKey => "Check it in Settings",
        TakeState.Timeout or TakeState.Failed => "Try again",
        TakeState.RateLimited => "Try now",
        _ => "",
    };
    public bool HeroHasAction => HeroAction.Length > 0;

    [RelayCommand]
    void RunHeroAction()
    {
        if (Latest is not { } l) return;
        if (l.TakeState is TakeState.NoKey or TakeState.BadKey) ShowSettings();
        else _ = AskTake(l);
    }

    /// <summary>Asks the coach about this one game and tracks the answer on the entry. Never throws but for cancellation.</summary>
    public async Task AskTake(ReplayEntry entry, CancellationToken ct = default, bool autoRetry = true)
    {
        if (entry.Game is not { } game) return;
        var ask = ++entry.Asks;
        if (NeedsKey)
        {
            // Only the newest game asks for a key; older ones stay quiet.
            foreach (var r in Replays.Where(r => r != entry && r.TakeState == TakeState.NoKey)) SetTake(r, TakeState.None);
            SetTake(entry, TakeState.NoKey);
            return;
        }
        if (AskCoach is null) return;
        SetTake(entry, TakeState.Pending);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TakeTimeout);
            var take = await AskCoach(game, timeout.Token);
            if (ask != entry.Asks) return;
            entry.Take = take;
            SetTake(entry, TakeState.Ready);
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
        catch (CoachTakeException e) when (ask == entry.Asks) { SetTake(entry, e.Kind); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && ask == entry.Asks) { SetTake(entry, TakeState.Timeout); }
        catch (Exception e) when (e is not OperationCanceledException && ask == entry.Asks) { SetTake(entry, TakeState.Failed); }
    }

    /// <summary>Sets a take state with its line, in the coach's name. <paramref name="retryIn"/> is the rate-limit countdown.</summary>
    public void SetTake(ReplayEntry e, TakeState state, int? retryIn = null)
    {
        var john = Settings.CoachFirst;
        e.TakeNote = state switch
        {
            TakeState.NoKey => $"Add an AI key and {john} has a take on every game.",
            TakeState.Pending => $"{john} is watching the replay…",
            TakeState.BadKey => "The AI endpoint turned your key down.",
            TakeState.Timeout => $"No answer from the AI in {TakeTimeout.TotalSeconds:0} seconds.",
            TakeState.RateLimited => retryIn is { } n ? $"The AI says too many requests. Trying again in {n} s." : "The AI says too many requests.",
            TakeState.Failed => "Couldn't reach the AI.",
            _ => "",
        };
        e.TakeState = state;
    }

    public Task OnReplaySaved(string path, CancellationToken ct = default)
    {
        var now = Clock();
        var entry = new ReplayEntry(now.ToString("HH:mm"), "New replay") { Saved = now };
        Replays.Insert(0, entry);
        Latest = entry;
        OnPropertyChanged(nameof(HasReplays));
        OnPropertyChanged(nameof(ShowSession));
        OnPropertyChanged(nameof(Status));
        NotifyHero();
        return Analyze is null ? Task.CompletedTask : Fill(entry, path, Analyze, ct);
    }

    async Task Fill(ReplayEntry entry, string path, Func<string, CancellationToken, Task<RocketLeagueMetrics?>> analyze, CancellationToken ct)
    {
        try
        {
            var game = await Task.Run(() => analyze(path, ct), ct);
            if (game is null) { entry.Details = "Couldn't find you in this replay."; return; }
            entry.Title = GameNotes.Headline(game);
            entry.Details = GameNotes.Details(game);
            entry.IsWin = game.Result == "W";
            entry.Game = game;
            History.Add(game, File.Exists(path) ? File.GetLastWriteTimeUtc(path) : Clock().ToUniversalTime());
            await Task.Run(History.Save, ct);
            Refresh();
            await AskTake(entry, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            entry.Details = "Couldn't read this replay. It may still be saving, or be from an older game version.";
        }
    }
}
