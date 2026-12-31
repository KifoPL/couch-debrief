using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App;

/// <summary>The save reminder: the game's events and new replay files go in, the band in the coach's window and a sound come out. The rules are in <see cref="SaveReminder"/>.</summary>
public partial class App
{
    // Tests replace these.
    internal Func<Settings, bool> SaveSettings = s => s.Save();
    internal Action<Action, TimeSpan> After = (act, wait) => DispatcherTimer.RunOnce(act, wait);
    internal Func<int, Task<ChimeResult>> PlayReminder = Chime.Play;
    internal Action<string> Log = line => CrashLog.Note(line);

    SaveReminder? _reminder;

    /// <summary>Tells the reminder what happened, if the player wants one.</summary>
    internal void Remind(Action<SaveReminder> news)
    {
        if (!_vm!.Settings.SaveReminder) return;
        if (_reminder is null)
        {
            _reminder = new(After, _matches);
            _reminder.Changed += ShowReminder;
        }
        news(_reminder);
    }

    /// <summary>Only sets what the window says. It must never show, restore or activate the window: a game in full screen would minimise.</summary>
    void ShowReminder()
    {
        var (was, settings) = (_vm!.Reminder, _vm.Settings);
        _vm.Reminder = _reminder!.Shows;
        if (_vm.Reminder == ReminderShows.SaveIt)
        {
            var window = (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
            Log($"reminder due, window {WindowIs(window)}, sound {(settings.ReminderSound ? $"{settings.ReminderVolume}%" : "off")}");
            if (settings.ReminderSound) _ = Sound(settings.ReminderVolume);
        }
        else if (_vm.Reminder == ReminderShows.Nothing)
            Log($"reminder gone, {(was == ReminderShows.GotIt ? "saved" : _reminder.FollowsMatch ? "left" : "reset")}");
    }

    async Task Sound(int volume)
    {
        var result = await PlayReminder(volume);
        if (result == ChimeResult.Failed) Log("reminder sound could not play");
        else if (result == ChimeResult.Skipped) Log("reminder sound skipped, one was already playing");
    }

    /// <summary>For the log. "Visible" can still be behind the game: the app cannot tell.</summary>
    internal static string WindowIs(Window? w) => w is not { IsVisible: true } ? "in the tray" : w.WindowState == WindowState.Minimized ? "minimized" : "visible";

    internal void OnStatsApiStatus(StatsApiStatus status)
    {
        if (status == StatsApiStatus.Connected) _matches.Connected(justStarted: GameStart() is { } start && DateTime.Now - start < ReplayOpener.GameBoots);
        else
        {
            _matches.Lost();
            _opener?.Lost();
            _reminder?.Reset();
        }
        ShowStatsApi();
    }

    void ShowStatsApi()
    {
        _vm!.StatsApi = !_vm.GameRunning ? StatsApiStage.GameClosed
            : _statsApi.Status == StatsApiStatus.Connected ? StatsApiStage.Connected
            : _vm.SessionStart is { } started && StatsApiSetup(_vm.Settings).NeedsRestart(started) ? StatsApiStage.NeedsRestart
            : _statsApi.Status == StatsApiStatus.NoAnswer ? StatsApiStage.NoAnswer : StatsApiStage.Connecting;
        ShowMatch();
    }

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
