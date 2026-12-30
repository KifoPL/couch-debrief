using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>The coach tone: kept in settings.json, picked in the Settings window.</summary>
public sealed class SettingsTests : IDisposable
{
    readonly string _path = Path.Combine(Path.GetTempPath(), $"couch-debrief-settings-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void The_tone_round_trips_as_a_word()
    {
        new Settings { CoachTone = CoachTone.Savage }.Save(_path);

        Assert.Contains("\"CoachTone\": \"Savage\"", File.ReadAllText(_path));
        Assert.Equal(CoachTone.Savage, Settings.Load(_path).CoachTone);
    }

    [Fact]
    public void A_file_from_before_the_tone_loads_as_honest()
    {
        File.WriteAllText(_path, """{ "CoachFirstName": "Agnes", "AiModel": "some/model" }""");

        var s = Settings.Load(_path);
        Assert.Equal(CoachTone.Honest, s.CoachTone);
        Assert.Equal("Agnes", s.CoachFirstName);
    }

    [Fact]
    public void A_copilot_file_from_before_the_download_loads_unchanged_and_the_players_no_is_kept()
    {
        File.WriteAllText(_path, """{ "UseCopilot": true, "CopilotLogin": "example-player", "CopilotTokenProtected": "t", "CoachFirstName": "Agnes" }""");
        var s = Settings.Load(_path);
        Assert.Equal(new Settings { UseCopilot = true, CopilotLogin = "example-player", CopilotTokenProtected = "t", CoachFirstName = "Agnes" }, s);
        Assert.False(s.CopilotDownloadDeclined);

        (s with { CopilotDownloadDeclined = true }).Save(_path);
        Assert.Equal(s with { CopilotDownloadDeclined = true }, Settings.Load(_path));
    }

    [Fact]
    public void An_empty_file_keeps_every_default()
    {
        File.WriteAllText(_path, "{}");
        Assert.Equal(new Settings(), Settings.Load(_path));
    }

    [Theory]
    [InlineData("\"Brutal\"")] // a tone from a newer build, or a hand edit
    [InlineData("7")]
    [InlineData("\"1\"")]
    [InlineData("null")]
    [InlineData("{ \"x\": 1 }")]
    public void An_unknown_tone_loads_as_honest_and_keeps_every_other_setting(string tone)
    {
        File.WriteAllText(_path, $$"""{ "CoachFirstName": "Agnes", "AiKeyProtected": "secret", "CoachTone": {{tone}}, "AiModel": "some/model" }""");

        var s = Settings.Load(_path);
        Assert.Equal(CoachTone.Honest, s.CoachTone);
        Assert.Equal("Agnes", s.CoachFirstName);
        Assert.Equal("secret", s.AiKeyProtected);
        Assert.Equal("some/model", s.AiModel);
    }

    [Fact]
    public void Settings_start_at_the_saved_tone_and_save_the_picked_one()
    {
        var vm = new SettingsViewModel(new Settings { CoachTone = CoachTone.Gentle });
        Assert.Equal(CoachTone.Gentle, vm.Tone);
        Assert.True(vm.IsGentle);
        Assert.False(vm.IsHonest || vm.IsSavage);

        Settings? saved = null;
        vm.Saved += s => saved = s;
        vm.IsSavage = true;
        Assert.True(vm.IsSavage);
        Assert.False(vm.IsGentle);
        vm.SaveCommand.Execute(null);

        Assert.Equal(CoachTone.Savage, saved?.CoachTone);
    }

    [Fact]
    public void Cancel_keeps_the_saved_tone()
    {
        var original = new Settings { CoachTone = CoachTone.Honest };
        var vm = new SettingsViewModel(original);
        Settings? saved = null;
        vm.Saved += s => saved = s;
        var cancelled = false;
        vm.Cancelled += () => cancelled = true;

        vm.IsGentle = true;
        vm.CancelCommand.Execute(null);

        Assert.True(cancelled);
        Assert.Null(saved);
        Assert.Equal(CoachTone.Honest, original.CoachTone);
    }

    [Fact]
    public void A_file_from_before_the_save_reminder_loads_with_it_off_and_not_asked()
    {
        File.WriteAllText(_path, """{ "CoachFirstName": "Agnes" }""");
        Assert.True(Settings.Load(_path) is { SaveReminder: false, SaveReminderAsked: false });

        var on = new Settings { SaveReminder = true, SaveReminderAsked = true };
        on.Save(_path);
        Assert.Equal(on, Settings.Load(_path));
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public void A_file_with_the_old_replay_file_guess_keeps_every_other_setting(string guess)
    {
        var s = new Settings
        {
            CoachFirstName = "Agnes", CoachTone = CoachTone.Savage, StartWithWindows = false, AiKeyProtected = "secret", PlayerId = "me",
            SaveReminder = true, SaveReminderAsked = true, StatsApiPreviousRate = "0",
        };
        s.Save(_path);
        var file = File.ReadAllText(_path);
        File.WriteAllText(_path, file.Replace("\"SaveReminderAsked\": true,", $"\"SaveReminderAsked\": true, \"ReplaysLandOnLeave\": {guess},"));
        Assert.Contains("ReplaysLandOnLeave", File.ReadAllText(_path));

        Assert.Equal(s, Settings.Load(_path));
        Settings.Load(_path).Save(_path);
        Assert.Equal(file, File.ReadAllText(_path));
    }

    /// <summary>The Settings window over an app whose save of the reminder ends like this.</summary>
    static (SettingsViewModel Vm, MainViewModel App, List<Settings> Saved) Reminder(Settings now, StatsApiSetupResult result = StatsApiSetupResult.Ok, bool otherNeeds = false)
    {
        MainViewModel app = null!;
        app = new MainViewModel(now) { ApplySettings = wanted => (result, result == StatsApiSetupResult.Ok ? wanted : app.Settings) };
        var vm = new SettingsViewModel(now, () => app.Settings) { Updates = app, NeedsStatsApi = s => s.SaveReminder || otherNeeds };
        var saved = new List<Settings>();
        vm.Saved += saved.Add;
        return (vm, app, saved);
    }

    [Theory]
    [InlineData(StatsApiSetupResult.NoFolder, "Rocket League's settings folder isn't here yet. Start the game once, then try again.")]
    [InlineData(StatsApiSetupResult.Locked, "Couldn't change TAStatsAPI.ini. Close Rocket League, then try again.")]
    [InlineData(StatsApiSetupResult.NotSaved, "Couldn't save your settings. Try again.")]
    public void A_reminder_that_cannot_be_turned_on_keeps_Settings_open_with_the_reason(StatsApiSetupResult result, string error)
    {
        var (vm, app, saved) = Reminder(new(), result);
        vm.SaveReminder = true;
        vm.SaveCommand.Execute(null);
        Assert.Empty(saved);
        Assert.Equal(error, vm.Error);
        Assert.False(app.Settings.SaveReminder);
        vm.SaveReminder = false;
        Assert.Null(vm.Error);
    }

    [Fact]
    public void The_switch_is_saved_and_answers_the_offer()
    {
        var (vm, _, saved) = Reminder(new());
        vm.SaveCommand.Execute(null);
        Assert.True(saved[^1] is { SaveReminder: false, SaveReminderAsked: false }); // untouched: the offer may still come
        vm.SaveReminder = true;
        vm.SaveCommand.Execute(null);
        Assert.True(saved[^1] is { SaveReminder: true, SaveReminderAsked: true });
    }

    [Fact]
    public void The_line_under_the_switch_follows_the_game_while_Settings_is_open()
    {
        var (vm, app, _) = Reminder(new() { SaveReminder = true, StatsApiPreviousRate = "0" });
        var told = new List<string?>();
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.ReminderStatus)) told.Add(vm.ReminderStatus); };
        Assert.Equal("On. It starts with Rocket League.", vm.ReminderStatus);
        app.StatsApi = StatsApiStage.NeedsRestart;
        app.StatsApi = StatsApiStage.Connecting;
        Assert.False(vm.ReminderIsProblem);
        app.StatsApi = StatsApiStage.NoAnswer;
        Assert.True(vm.ReminderIsProblem);
        app.StatsApi = StatsApiStage.Connected;
        Assert.Equal(["Restart Rocket League to finish.", "Connecting to Rocket League…",
            "Rocket League isn't sending match events. Restart the game. If that doesn't help, turn this off, save, and turn it on again.",
            "On. If you forget, you hear a short sound on the score screen and John says so in the main window."], told);
        vm.SaveReminder = false;
        Assert.Equal("Rocket League goes back to its old setting the next time it starts.", vm.ReminderStatus);

        vm.Closed();
        told.Clear();
        app.StatsApi = StatsApiStage.GameClosed;
        Assert.Empty(told); // a closed window lets go of the app
    }

    [Fact]
    public void The_line_says_what_Save_does_to_the_game_only_when_it_does_something()
    {
        var (vm, app, _) = Reminder(new());
        Assert.Equal("If you forget, you hear a short sound on the score screen and John says so in the main window.", vm.ReminderStatus);
        vm.SaveReminder = true;
        Assert.Equal("Save changes one setting in Rocket League's TAStatsAPI.ini and keeps the rest.", vm.ReminderStatus);
        app.GameRunning = true;
        Assert.EndsWith(" Restart the game after that.", vm.ReminderStatus);

        // Another feature needs the game's events too, on or off.
        foreach (var on in new[] { false, true })
        {
            (vm, _, _) = Reminder(new() { SaveReminder = on, StatsApiPreviousRate = "0" }, otherNeeds: true);
            vm.SaveReminder = !on;
            Assert.Equal("If you forget, you hear a short sound on the score screen and John says so in the main window.", vm.ReminderStatus);
        }
        // The player's own rate stays, so there is nothing to go back to.
        (vm, _, _) = Reminder(new() { SaveReminder = true });
        vm.SaveReminder = false;
        Assert.Equal("If you forget, you hear a short sound on the score screen and John says so in the main window.", vm.ReminderStatus);
    }

    [Fact]
    public void A_file_from_before_the_sound_loads_with_it_on_and_a_volume_out_of_range_is_clamped()
    {
        File.WriteAllText(_path, """{ "SaveReminder": true, "SaveReminderAsked": true }""");
        Assert.True(Settings.Load(_path) is { SaveReminder: true, ReminderSound: true, ReminderVolume: 70 });
        foreach (var (stored, used) in new[] { (-5, 10), (0, 10), (45, 45), (900, 100) })
        {
            File.WriteAllText(_path, $$"""{ "ReminderSound": false, "ReminderVolume": {{stored}} }""");
            Assert.Equal((false, used), (Settings.Load(_path).ReminderSound, Settings.Load(_path).ReminderVolume));
        }
    }

    [Theory]
    [InlineData("null", 70)]
    [InlineData("\"70\"", 70)]
    [InlineData("\"loud\"", 70)]
    [InlineData("true", 70)]
    [InlineData("{ \"a\": [1] }", 70)]
    [InlineData("70.5", 70)]
    [InlineData("45.0", 45)]
    [InlineData("99999999999", 100)]
    [InlineData("-1e400", 10)]
    public void A_volume_that_is_no_whole_number_keeps_every_other_setting(string stored, int used)
    {
        var s = new Settings { CoachFirstName = "Agnes", AiKeyProtected = "secret", PlayerId = "me", SaveReminder = true, ReminderSound = false, StatsApiPreviousRate = "0" };
        s.Save(_path);
        File.WriteAllText(_path, File.ReadAllText(_path).Replace("\"ReminderVolume\": 70", $"\"ReminderVolume\": {stored}"));
        Assert.Contains(stored, File.ReadAllText(_path));
        Assert.Equal(s with { ReminderVolume = used }, Settings.Load(_path));
    }

    [Fact]
    public void Hear_it_plays_the_volume_on_screen_and_only_Save_keeps_it()
    {
        var played = new List<int>();
        var now = new Settings { SaveReminder = true };
        var vm = new SettingsViewModel(now) { Log = _ => { }, PlayReminder = volume => { played.Add(volume); return Task.FromResult(ChimeResult.Played); } };
        var saved = new List<Settings>();
        vm.Saved += saved.Add;
        vm.HearItCommand.Execute(null);
        vm.ReminderVolume = 25;
        Assert.Equal("25%", vm.VolumeLabel);
        vm.HearItCommand.Execute(null);
        Assert.Equal([70, 25], played);

        vm.ReminderSound = false;
        Assert.Equal("If you forget, John says so in the main window. Keep it open to see it.",
            new SettingsViewModel(new Settings { ReminderSound = false }).ReminderStatus);
        vm.CancelCommand.Execute(null);
        Assert.Empty(saved);
        Assert.True(now is { ReminderSound: true, ReminderVolume: 70 });
        vm.SaveCommand.Execute(null);
        Assert.True(saved[^1] is { ReminderSound: false, ReminderVolume: 25 });
    }

    [Fact]
    public void Hear_it_logs_each_result_and_says_when_the_sound_failed()
    {
        var log = new List<string>();
        var result = ChimeResult.Played;
        var vm = new SettingsViewModel(new Settings { SaveReminder = true }) { Log = log.Add, PlayReminder = _ => Task.FromResult(result) };
        bool Fails(ChimeResult next) { result = next; vm.HearItCommand.Execute(null); return vm.SoundFailed; }

        Assert.False(Fails(ChimeResult.Played));
        Assert.False(Fails(ChimeResult.Skipped)); // a click while it still plays
        Assert.True(Fails(ChimeResult.Failed));
        Assert.True(Fails(ChimeResult.Skipped)); // nothing new is known
        Assert.False(Fails(ChimeResult.Played));
        Assert.Equal(["hear it, 70%, sound played", "hear it, 70%, sound skipped, one was already playing", "hear it, 70%, sound could not play",
            "hear it, 70%, sound skipped, one was already playing", "hear it, 70%, sound played"], log);
    }

    [Fact]
    public void A_yes_on_the_dashboard_while_Settings_is_open_survives_its_Save()
    {
        var (vm, app, saved) = Reminder(new());
        app.AnswerReminderCommand.Execute(true);
        Assert.True(vm.SaveReminder);
        vm.SaveCommand.Execute(null);
        Assert.True(saved[^1].SaveReminder);
    }

    [Fact]
    public void Each_tone_says_what_it_is_like_without_quoting_a_line()
    {
        var attitudes = Enum.GetValues<CoachTone>().Select(SettingsViewModel.Attitude).ToList();
        Assert.Equal(3, attitudes.Distinct().Count());
        Assert.All(attitudes, a => Assert.DoesNotContain('"', a));
    }
}
