using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.ViewModels;

/// <summary>Where the live events from Rocket League stand, in the player's terms.</summary>
public enum StatsApiStage { GameClosed, NeedsRestart, Connecting, Connected, NoAnswer }

/// <summary>The save reminder on the dashboard: offered once, then quiet unless the game has to restart.</summary>
public partial class MainViewModel
{
    /// <summary>Saves the settings and makes the game's file match. Returns the settings to use from here on: after a failure not the
    /// wanted ones. The app wires it.</summary>
    public Func<Settings, (StatsApiSetupResult Result, Settings Settings)> ApplySettings { get; init; } = wanted => (StatsApiSetupResult.Ok, wanted);

    /// <summary>What the band above the dashboard says. The band shows first, so a screen reader hears its words change.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsReminder), nameof(ReminderDone), nameof(ReminderFace), nameof(ReminderSays))]
    public partial ReminderShows Reminder { get; set; }
    public bool ShowsReminder => Reminder != ReminderShows.Nothing;
    public bool ReminderDone => Reminder == ReminderShows.GotIt;
    public string ReminderFace => $"john-tone-{Settings.CoachTone.ToString().ToLowerInvariant()}.svg";
    public string ReminderSays => SaveReminder.Line(Reminder, Settings.CoachTone);

    [ObservableProperty] public partial StatsApiStage StatsApi { get; set; }
    partial void OnStatsApiChanged(StatsApiStage value)
    {
        NotifyReminder();
        FollowShowMe();
    }
    StatsApiSetupResult _reminderProblem; // why "Remind me" did not work

    bool GoalAsks => GoalOffered || GoalEnds || GoalDone;
    /// <summary>One question at a time: start with Windows, then the goal, then this one.</summary>
    public bool ReminderOffered => HasGames && !AskStartup && !GoalAsks && Settings is { SaveReminder: false, SaveReminderAsked: false };
    /// <summary>Not a question, so it shows next to one.</summary>
    bool ReminderRestart => Settings.SaveReminder && StatsApi == StatsApiStage.NeedsRestart;
    public bool ReminderAsCard => ReminderOffered || ReminderRestart;
    public string ReminderYes => _reminderProblem == StatsApiSetupResult.Ok ? "Remind me" : "Try again";
    public string ReminderTitle => ReminderRestart ? "Restart Rocket League to finish"
        : _reminderProblem != StatsApiSetupResult.Ok ? "The reminder isn't on yet"
        : $"Want {Settings.CoachFirst} to remind you to save replays?";
    public string ReminderText => ReminderRestart ? "The save reminder works from your first match after that."
        : Explain(_reminderProblem) ?? $"If you forget, you hear a short sound on the score screen and {Settings.CoachFirst} says so in this window. This changes one of Rocket League's settings files and keeps the rest of it.";

    /// <summary>What went wrong and what to do about it; null when nothing did.</summary>
    internal static string? Explain(StatsApiSetupResult result) => result switch
    {
        StatsApiSetupResult.NoFolder => "Rocket League's settings folder isn't here yet. Start the game once, then try again.",
        StatsApiSetupResult.Locked => "Couldn't change TAStatsAPI.ini. Close Rocket League, then try again.",
        StatsApiSetupResult.NotSaved => "Couldn't save your settings. Try again.",
        _ => null,
    };

    [RelayCommand]
    void AnswerReminder(bool yes)
    {
        _reminderProblem = StatsApiSetupResult.Ok;
        if (yes) (_reminderProblem, Settings) = ApplySettings(Settings with { SaveReminder = true, SaveReminderAsked = true });
        else
        {
            Settings = Settings with { SaveReminderAsked = true };
            SaveSettings?.Invoke();
        }
        NotifyReminder();
    }

    /// <summary>For the Settings window. Null when it worked, with the settings to use; else what to tell the player.</summary>
    internal StatsApiSetupResult TrySave(ref Settings wanted)
    {
        (var result, wanted) = ApplySettings(wanted);
        if (result != StatsApiSetupResult.Ok) Settings = wanted;
        return result;
    }

    void NotifyReminder()
    {
        foreach (var n in (string[])[nameof(ReminderOffered), nameof(ReminderAsCard), nameof(ReminderYes), nameof(ReminderTitle), nameof(ReminderText)])
            OnPropertyChanged(n);
    }
}
