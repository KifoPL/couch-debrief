using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.ViewModels;

/// <summary>The save reminder's switch and the one line under it.</summary>
public partial class SettingsViewModel
{
    bool _reminderWas; // the setting in use; the dashboard's offer can change it while this window is open

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReminderStatus), nameof(ReminderIsProblem))]
    public partial bool SaveReminder { get; set; }
    partial void OnSaveReminderChanged(bool value) => Error = null;

    /// <summary>The switch that takes back "Show me"'s change to the game's file; there only when it is on, since the yes is given at a goal.</summary>
    [ObservableProperty] public partial bool ShowMe { get; set; }
    public bool ShowMeWas { get; }

    /// <summary>Which settings need the game's live events; tests replace it.</summary>
    internal Func<Settings, bool> NeedsStatsApi { get; init; } = StatsApiSetup.NeededBy;

    bool ReminderChanged => SaveReminder != _reminderWas;
    public bool ReminderIsProblem => SaveReminder && !ReminderChanged && Updates is { StatsApi: StatsApiStage.NoAnswer };

    public string ReminderStatus
    {
        get
        {
            var what = $"{CoachFirst} speaks up on the score screen if you forget.";
            var now = _current?.Invoke() ?? _original;
            if (ReminderChanged && NeedsStatsApi(now with { SaveReminder = false })) return what; // the game's file stays as it is
            return (SaveReminder, ReminderChanged) switch
            {
                (false, true) when now.StatsApiPreviousRate is not null => "Rocket League goes back to its old setting the next time it starts.",
                (false, _) => what,
                (true, true) => "Save changes one setting in Rocket League's TAStatsAPI.ini and keeps the rest."
                                + (Updates is { GameRunning: true } ? " Restart the game after that." : ""),
                _ => Updates?.StatsApi switch
                {
                    StatsApiStage.NeedsRestart => "Restart Rocket League to finish.",
                    StatsApiStage.Connecting => "Connecting to Rocket League…",
                    StatsApiStage.Connected => $"On. {what}",
                    StatsApiStage.NoAnswer => "Rocket League isn't sending match events. Restart the game. If that doesn't help, turn this off, save, and turn it on again.",
                    _ => "On. It starts with Rocket League.",
                },
            };
        }
    }

    void OnAppChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(MainViewModel.Settings) or nameof(MainViewModel.StatsApi) or nameof(MainViewModel.GameRunning))) return;
        var untouched = !ReminderChanged;
        _reminderWas = Updates!.Settings.SaveReminder;
        if (untouched) SaveReminder = _reminderWas;
        OnPropertyChanged(nameof(ReminderStatus));
        OnPropertyChanged(nameof(ReminderIsProblem));
    }
}
