using System;
using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CouchDebrief.Core;

namespace CouchDebrief.App.ViewModels;

public partial class MainViewModel(Settings settings) : ViewModelBase
{
    public string CoachName => settings.CoachName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    public partial bool GameRunning { get; set; }

    public string Status => GameRunning
        ? $"{CoachName} is watching. Save your replays and he'll have notes."
        : $"{CoachName} is on the couch, waiting for Rocket League to start.";

    public ObservableCollection<string> Replays { get; } = [];

    public void OnReplaySaved(string path) =>
        // TODO(next): parse with Rrrocket, compute metrics, ask the coach.
        Replays.Insert(0, $"{DateTime.Now:HH:mm}  {Path.GetFileNameWithoutExtension(path)}");
}
