using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.Core;

namespace CouchDebrief.App.ViewModels;

public sealed record ReplayEntry(string Time, string Name);

public partial class MainViewModel(Settings settings) : ViewModelBase
{
    public Action? OpenSettings { get; init; }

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

    public void OnReplaySaved(string path)
    {
        // TODO(next): parse with Rrrocket, compute metrics, ask the coach.
        Replays.Insert(0, new(DateTime.Now.ToString("HH:mm"), Path.GetFileNameWithoutExtension(path)));
        OnPropertyChanged(nameof(HasReplays));
        OnPropertyChanged(nameof(Status));
    }
}
