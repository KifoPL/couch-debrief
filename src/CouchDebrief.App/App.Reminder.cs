using Avalonia.Threading;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App;

/// <summary>The save reminder: the game's events and new replay files go in, the window over the game comes out. The rules are in <see cref="SaveReminder"/>.</summary>
public partial class App
{
    // Tests replace both.
    internal Func<Settings, bool> SaveSettings = s => s.Save();
    internal Action<Action, TimeSpan> After = (act, wait) => DispatcherTimer.RunOnce(act, wait);

    readonly MatchTracker _matches = new();
    SaveReminder? _reminder;
    internal ReminderWindow? _reminderWindow; // there only while it shows

    /// <summary>Tells the reminder what happened, if the player wants one.</summary>
    internal void Remind(Action<SaveReminder> news)
    {
        if (!_vm!.Settings.SaveReminder) return;
        if (_reminder is null)
        {
            _reminder = new((act, wait) => After(() => Remind(_ => act()), wait), _matches); // a wait can teach it something too
            _reminder.Changed += ShowReminder;
        }
        _reminder.LandsOnLeave = _vm.Settings.ReplaysLandOnLeave;
        news(_reminder);
        if (_reminder.LandsOnLeave == _vm.Settings.ReplaysLandOnLeave) return;
        _vm.Settings = _vm.Settings with { ReplaysLandOnLeave = _reminder.LandsOnLeave };
        SaveSettings(_vm.Settings);
    }

    void ShowReminder()
    {
        if (_reminder!.Shows == ReminderShows.Nothing)
        {
            _reminderWindow?.FadeOut();
            _reminderWindow = null;
            return;
        }
        _reminderWindow ??= new(_textScale);
        _reminderWindow.Say(_reminder.Shows, _vm!.Settings);
    }

    internal void OnStatsApiStatus(StatsApiStatus status)
    {
        if (status != StatsApiStatus.Connected)
        {
            _matches.Lost();
            _reminder?.Reset();
        }
        ShowStatsApi();
    }

    void ShowStatsApi() => _vm!.StatsApi = !_vm.GameRunning ? StatsApiStage.GameClosed
        : _statsApi.Status == StatsApiStatus.Connected ? StatsApiStage.Connected
        : _vm.SessionStart is { } started && StatsApiSetup(_vm.Settings).NeedsRestart(started) ? StatsApiStage.NeedsRestart
        : _statsApi.Status == StatsApiStatus.NoAnswer ? StatsApiStage.NoAnswer : StatsApiStage.Connecting;

    /// <summary>
    /// Saves the settings. The game's file is opened only when the need for its live events or the replay folder changes: a new folder
    /// can mean another file, so the old one gets its rate back first.
    /// Returns the settings to use from here on. After a failure the player's choice is not in them.
    /// </summary>
    internal (StatsApiSetupResult Result, Settings Settings) ApplySettings(Settings wanted)
    {
        var now = _vm!.Settings;
        var (was, will) = (StatsApiSetup(now), StatsApiSetup(wanted));
        var needed = will.Needed(wanted);
        var moved = was.FilePath != will.FilePath && (needed || was.Needed(now) || now.StatsApiPreviousRate is not null);
        if (!moved && was.Needed(now) == needed)
        {
            SaveSettings(wanted); // when it can't, they still apply for this run
            return (StatsApiSetupResult.Ok, wanted);
        }

        var start = now;
        if (moved)
        {
            (var back, start) = new StatsApiSetup(was.FilePath) { Needed = _ => false }.Apply(now, now, SaveSettings);
            if (back is StatsApiSetupResult.Locked or StatsApiSetupResult.NotSaved) return (back, start);
            if (back == StatsApiSetupResult.NoFolder) start = start with { StatsApiPreviousRate = null }; // that rate went with the old folder
        }
        var (result, settings) = will.Apply(start, wanted, SaveSettings);
        // Turned off counts even when the file is held: the app tries it again when the game closes.
        if (result == StatsApiSetupResult.Ok || !needed && result != StatsApiSetupResult.NotSaved)
        {
            if (moved) _statsApi.Stop(); // the new file can name another port
            return (StatsApiSetupResult.Ok, settings);
        }
        if (moved) (_, settings) = was.Apply(settings, now, SaveSettings); // the old folder stays in use
        return (result, settings);
    }
}
