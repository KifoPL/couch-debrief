using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.ViewModels;

/// <summary>The save reminder's switch, the one line under it, and its sound.</summary>
public partial class SettingsViewModel
{
    bool _reminderWas; // the setting in use; the dashboard's offer can change it while this window is open

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReminderStatus), nameof(ReminderIsProblem))]
    public partial bool SaveReminder { get; set; }
    partial void OnSaveReminderChanged(bool value) { ClearError(SettingsSection.RocketLeague); MarkSections(); }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ReminderStatus))] public partial bool ReminderSound { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(VolumeLabel))] public partial double ReminderVolume { get; set; }
    int Volume => (int)Math.Round(ReminderVolume);
    public string VolumeLabel => $"{Volume}%";
    internal Func<int, Task<ChimeResult>> PlayReminder { get; init; } = Chime.Play;
    internal Action<string> Log { get; init; } = line => CrashLog.Note(line);
    /// <summary>The last try could not play, and none has played since.</summary>
    [ObservableProperty] public partial bool SoundFailed { get; private set; }
    /// <summary>Plays it as loud as the slider says now, before Save. Not awaited: a button that goes off while it plays would drop the keyboard focus.</summary>
    [RelayCommand] void HearIt() => _ = Hear(Volume);

    async Task Hear(int volume)
    {
        var result = await PlayReminder(volume);
        Log($"hear it, {volume}%, sound {result switch { ChimeResult.Played => "played", ChimeResult.Failed => "could not play", _ => "skipped, one was already playing" }}");
        if (result != ChimeResult.Skipped) SoundFailed = result == ChimeResult.Failed;
    }

    /// <summary>The switch that takes back "Show me"'s change to the game's file; there only when it is on, since the yes is given at a goal.</summary>
    [ObservableProperty] public partial bool ShowMe { get; set; }
    partial void OnShowMeChanged(bool value) => ClearError(SettingsSection.RocketLeague);
    public bool ShowMeWas { get; }

    /// <summary>Which settings need the game's live events; tests replace it.</summary>
    internal Func<Settings, bool> NeedsStatsApi { get; init; } = StatsApiSetup.NeededBy;

    internal bool ReminderChanged => SaveReminder != _reminderWas;
    public bool ReminderIsProblem => SaveReminder && !ReminderChanged && Updates is { StatsApi: StatsApiStage.NoAnswer };

    public string ReminderStatus
    {
        get
        {
            var what = ReminderSound ? $"If you forget, you hear a short sound on the score screen and {CoachFirst} says so in the main window."
                : $"If you forget, {CoachFirst} says so in the main window. Keep it open to see it.";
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
        MarkSections();
    }
}
