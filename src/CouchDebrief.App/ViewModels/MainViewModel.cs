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

public sealed record ComparisonRow(string Label, string Wins, string Losses, bool Worst);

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
    [NotifyPropertyChangedFor(nameof(CoachName), nameof(Status), nameof(NeedsKey), nameof(EmptyHint))]
    [NotifyPropertyChangedFor(nameof(Coach))]
    public partial Settings Settings { get; set; } = settings;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(EmptyHint))]
    public partial bool GameRunning { get; set; }

    public ObservableCollection<ReplayEntry> Replays { get; } = [];

    public string CoachName => Settings.CoachName;
    public bool HasReplays => Replays.Count > 0;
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

    [ObservableProperty] public partial string Coach { get; private set; } = "";
    [ObservableProperty] public partial bool HasGames { get; private set; }
    [ObservableProperty] public partial string PeriodCaption { get; private set; } = "";
    [ObservableProperty] public partial string WinRate { get; private set; } = "–";
    [ObservableProperty] public partial string WinLoss { get; private set; } = "";
    [ObservableProperty] public partial string PerWeek { get; private set; } = "–";
    [ObservableProperty] public partial string PerWeekCaption { get; private set; } = "";
    [ObservableProperty] public partial string Goals { get; private set; } = "–";
    [ObservableProperty] public partial string Shots { get; private set; } = "–";
    [ObservableProperty] public partial string Saves { get; private set; } = "–";
    [ObservableProperty] public partial string Accuracy { get; private set; } = "–";
    [ObservableProperty] public partial IReadOnlyList<ComparisonRow> Comparisons { get; private set; } = [];
    [ObservableProperty] public partial bool HasComparisons { get; private set; }
    [ObservableProperty] public partial string ComparisonHint { get; private set; } = "";
    [ObservableProperty] public partial string MateLeft { get; private set; } = "";

    /// <summary>Rebuilds every dashboard number and the coach's line from history and playtime.</summary>
    public void Refresh()
    {
        var now = Clock();
        var games = History.Games();
        var stats = Dashboard.Build(games, PlaySessions, Period, now);
        var sessions = Dashboard.Sessions(PlaySessions, games);
        Coach = CoachLine.For(games, sessions, stats, GameRunning, now);

        static string F(double v) => v.ToString("0.0", CultureInfo.CurrentCulture);
        static string Pct(double v) => v.ToString("0", CultureInfo.CurrentCulture) + "%";
        static string Hours(TimeSpan t) => t.TotalHours >= 10 ? $"{t.TotalHours:0} h"
            : t.TotalHours >= 1 ? $"{t.TotalHours:0.0} h" : $"{Math.Max(1, (int)t.TotalMinutes)} min";

        var span = Period switch { DashboardPeriod.Week => "the last 7 days", DashboardPeriod.Month => "the last 30 days", _ => "all time" };
        HasGames = stats.Games > 0;
        PeriodCaption = stats.Games switch
        {
            0 => $"No saved games in {span}.",
            1 => $"From 1 saved game in {span}.",
            var n => $"From {n} saved games in {span}.",
        };
        WinRate = stats.WinRatePct is { } wr ? Pct(wr) : "–";
        WinLoss = stats.Games > 0 ? $"{stats.Wins} W · {stats.Losses} L" : "No games yet";
        var played = stats.PerWeek > TimeSpan.Zero;
        PerWeek = played ? Hours(stats.PerWeek) : "–";
        PerWeekCaption = (stats.Today > TimeSpan.Zero ? $"per week · {Hours(stats.Today)} today" : "per week")
                         + (played && stats.PlaytimeFromReplays ? " · from saved games" : "");
        Goals = HasGames ? F(stats.GoalsPerMatch) : "–";
        Shots = HasGames ? F(stats.ShotsPerMatch) : "–";
        Saves = HasGames ? F(stats.SavesPerMatch) : "–";
        Accuracy = stats.ShotAccuracyPct is { } acc ? Pct(acc) : "–";

        HasComparisons = stats.Wins > 0 && stats.Losses > 0;
        var worst = stats.BiggestGap;
        Comparisons = [.. stats.WinsVsLosses.Select(s => new ComparisonRow(s.Label,
            s.Percent ? Pct(s.Wins) : F(s.Wins), s.Percent ? Pct(s.Losses) : F(s.Losses), s == worst))];
        ComparisonHint = HasComparisons
            ? worst is null ? "Per match. Nothing stands out yet." : $"Per match. Highlighted: where losses look worst."
            : "Needs at least one win and one loss in this period.";
        MateLeft = stats.Losses == 0 ? ""
            : stats.LossesMateLeft == 0 ? "Your teammate stayed until the end in every loss."
            : $"Your teammate left early in {stats.LossesMateLeft} of {stats.Losses} losses ({Pct(100.0 * stats.LossesMateLeft / stats.Losses)}).";
    }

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
