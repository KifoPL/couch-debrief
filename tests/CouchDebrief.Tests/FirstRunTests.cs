using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;

namespace CouchDebrief.Tests;

/// <summary>A stranger's first start: asked before starting with Windows, told while old replays are read, pointed at a folder that isn't there.</summary>
public sealed class FirstRunTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("couch-debrief-firstrun-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void A_first_run_starts_without_Windows_and_asks_once()
    {
        var s = Settings.Load(Path.Combine(_dir, "settings.json"));
        Assert.False(s.StartWithWindows);
        Assert.False(s.StartupAsked);

        bool? applied = null;
        var vm = new MainViewModel(s) { ApplyStartup = on => applied = on };
        Assert.True(vm.AskStartup);
        vm.AnswerStartupCommand.Execute(true);
        Assert.False(vm.AskStartup);
        Assert.True(vm.Settings.StartWithWindows);
        Assert.True(applied);
    }

    [Fact]
    public void Settings_saved_before_the_question_keep_starting_with_Windows_and_never_ask()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """{ "StartWithWindows": true, "CoachFirstName": "Agnes" }""");
        var s = Settings.Load(path);
        Assert.True(s.StartWithWindows);
        Assert.True(s.StartupAsked);
        Assert.False(new MainViewModel(s).AskStartup);
    }

    [Fact]
    public void Not_now_keeps_it_off_and_the_answer_survives_a_restart()
    {
        var path = Path.Combine(_dir, "settings.json");
        var vm = new MainViewModel(Settings.FirstRun) { ApplyStartup = _ => { } };
        vm.AnswerStartupCommand.Execute(false);
        vm.Settings.Save(path);
        var again = Settings.Load(path);
        Assert.False(again.StartWithWindows);
        Assert.True(again.StartupAsked);
    }

    /// <summary>A first run with old replays: start with Windows, then the goal, then the reminder. Never two at once.</summary>
    [Fact]
    public void The_dashboard_asks_one_thing_at_a_time()
    {
        var vm = GoalFixture.Vm(GoalFixture.Before(), () => GoalFixture.Now);
        vm.Settings = vm.Settings with { StartupAsked = false };
        Assert.True(vm is { AskStartup: true, GoalOffered: false, ReminderOffered: false, ShowNextGame: true }); // the plain strip stays
        vm.AnswerStartupCommand.Execute(false);
        Assert.True(vm is { AskStartup: false, GoalOffered: true, ReminderOffered: false });
        vm.StartGoalCommand.Execute(null);
        Assert.True(vm is { AskStartup: false, GoalOffered: false, ReminderOffered: true });
        vm.AnswerReminderCommand.Execute(false);
        Assert.False(vm.ReminderAsCard);
    }

    [Fact]
    public void The_startup_scan_says_how_far_it_is()
    {
        var vm = new MainViewModel(new Settings());
        Assert.False(vm.Scanning);
        vm.Scan = (12, 40);
        Assert.True(vm.Scanning);
        Assert.Equal("12 of 40 read. Your numbers fill in as they land.", vm.ScanLine);
        vm.Scan = null;
        Assert.Equal("", vm.ScanLine);
    }

    [Fact]
    public void A_typed_folder_that_isnt_there_warns_but_the_default_never_does()
    {
        var vm = new SettingsViewModel(new Settings()) { FolderExists = _ => false };
        Assert.Null(vm.FolderWarning); // the default: the game makes it on the first saved replay
        vm.ReplayFolder = @"D:\Nowhere";
        Assert.NotNull(vm.FolderWarning);
        vm.ResetReplayFolderCommand.Execute(null);
        Assert.Null(vm.FolderWarning);
    }

    [Fact]
    public void Check_for_updates_is_offered_only_to_a_copy_that_can_update()
    {
        Assert.False(new MainViewModel(new Settings()).CanCheckNow);
        var vm = new MainViewModel(new Settings()) { CheckUpdate = _ => Task.FromResult<string?>(null) };
        Assert.True(vm.CanCheckNow);
    }

    [Fact]
    public Task The_first_run_window_asks_about_startup_and_shows_the_scan() => ScreenshotTests.Session.Dispatch(() =>
    {
        var vm = new CouchDebrief.App.ViewModels.MainViewModel(Settings.FirstRun) { Scan = (3, 40) };
        vm.Refresh();
        var w = ScreenshotTests.Open(() => new CouchDebrief.App.Views.MainWindow { DataContext = vm }, 960, 680, false, "first run");
        var texts = w.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("Start Couch Debrief with Windows?", texts);
        Assert.Contains("3 of 40 read. Your numbers fill in as they land.", texts);
        Assert.DoesNotContain("Nothing to roast yet", texts);
        ScreenshotTests.Keep(w, "main-first-run");
        w.Close();
    }, CancellationToken.None);
}
