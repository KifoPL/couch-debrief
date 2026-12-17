using System.Collections.ObjectModel;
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

public partial class MainViewModel(Settings settings) : ViewModelBase
{
    public Action? OpenSettings { get; init; }
    /// <summary>Turns a saved replay into metrics; null when the player could not be found in it.</summary>
    public Func<string, CancellationToken, Task<RocketLeagueMetrics?>>? Analyze { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoachName), nameof(Status), nameof(NeedsKey), nameof(EmptyHint))]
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
        (false, _) => $"{Settings.CoachFirst} is on the couch. Start Rocket League and he starts watching.",
        (true, 0) => $"{Settings.CoachFirst} is watching. Save a replay and he'll have notes.",
        (true, var n) => $"{n} {(n == 1 ? "replay" : "replays")} this session. {Settings.CoachFirst} is taking notes.",
    };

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
    static async Task Fill(ReplayEntry entry, string path, Func<string, CancellationToken, Task<RocketLeagueMetrics?>> analyze, CancellationToken ct)
    {
        try
        {
            var game = await Task.Run(() => analyze(path, ct), ct);
            if (game is null) { entry.Details = "Couldn't find you in this replay."; return; }
            entry.Title = GameNotes.Headline(game);
            entry.Details = GameNotes.Details(game);
            entry.IsWin = game.Result == "W";
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            entry.Details = "Couldn't read this replay. It may still be saving, or be from an older game version.";
        }
    }
}
