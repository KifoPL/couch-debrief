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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoachName), nameof(Status), nameof(NeedsKey), nameof(EmptyHint), nameof(KeyHint))]
    [NotifyPropertyChangedFor(nameof(Coach))]
    public partial Settings Settings { get; set; } = settings;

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
    public bool CanBlink => Mood is CoachMood.Smug or CoachMood.Watching or CoachMood.Unimpressed;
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

    public Task OnReplaySaved(string path, CancellationToken ct = default)
    {
        var entry = new ReplayEntry(DateTime.Now.ToString("HH:mm"), "New replay");
        Replays.Insert(0, entry);
        OnPropertyChanged(nameof(HasReplays));
        OnPropertyChanged(nameof(ShowSession));
        OnPropertyChanged(nameof(Status));
        return Analyze is null ? Task.CompletedTask : Fill(entry, path, Analyze, ct);
    }

    // TODO(next): hand the metrics to the coach and show his take under the stats.
    async Task Fill(ReplayEntry entry, string path, Func<string, CancellationToken, Task<RocketLeagueMetrics?>> analyze, CancellationToken ct)
    {
        try
        {
            var game = await Task.Run(() => analyze(path, ct), ct);
            if (game is null) { entry.Details = "Couldn't find you in this replay."; return; }
            entry.Title = GameNotes.Headline(game);
            entry.Details = GameNotes.Details(game);
            entry.IsWin = game.Result == "W";
            History.Add(game, File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.UtcNow);
            await Task.Run(History.Save, ct);
            Refresh();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            entry.Details = "Couldn't read this replay. It may still be saving, or be from an older game version.";
        }
    }
}
