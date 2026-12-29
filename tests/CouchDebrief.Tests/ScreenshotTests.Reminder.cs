using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>The save reminder: the card over the game, the dashboard's offer and the switch in Settings.</summary>
public partial class ScreenshotTests
{
    static Task Still(Action body) => Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try { body(); }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    [Fact]
    public Task Reminder_renders_in_every_tone_and_coach() => Still(() =>
    {
        var pictures = new HashSet<string>();
        foreach (var coach in Enum.GetValues<CoachVariant>())
            foreach (var tone in Enum.GetValues<CoachTone>())
                foreach (var what in new[] { ReminderShows.SaveIt, ReminderShows.GotIt, ReminderShows.TooLate })
                {
                    var settings = new Settings { CoachVariant = coach, CoachTone = tone };
                    var w = new ReminderWindow();
                    w.Say(what, settings);
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    w.UpdateLayout();
                    var line = Assert.Single(w.GetVisualDescendants().OfType<TextBlock>());
                    Assert.Equal(SaveReminder.Line(what, tone), line.Text);
                    Assert.True(line.Bounds.Height >= line.DesiredSize.Height - 0.5, $"{line.Text} clipped");
                    var picture = Assert.Single(w.GetVisualDescendants().OfType<Avalonia.Svg.Skia.Svg>());
                    for (var i = 0; i < 200 && picture.Bounds.Width == 0; i++) // the picture is read on another thread
                    {
                        Thread.Sleep(5);
                        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                        w.UpdateLayout();
                    }
                    Assert.Equal(80, picture.Bounds.Width);
                    pictures.Add(picture.Source!);
                    Keep(w, $"reminder-{what}-{coach}-{tone}".ToLowerInvariant());
                    w.Close();
                }
        Assert.Equal(9, pictures.Count); // each coach's own portrait for each tone
    });

    static MainViewModel ReminderDash(StatsApiSetupResult result = StatsApiSetupResult.Ok)
    {
        MainViewModel vm = null!;
        vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x", PlayerId = "me", PlayerName = "Kestrel", ReplayFolderOverride = FakeReplayFolder })
        {
            History = DashboardFixture.HistoryWithPast(Now), HistoryRead = true, Clock = () => Now, PlaySessions = [new(Now.AddMinutes(-80), Now.AddMinutes(-8))],
            ApplySettings = wanted => (result, result == StatsApiSetupResult.Ok ? wanted : vm.Settings),
        };
        vm.Refresh();
        return vm;
    }

    [Fact]
    public Task Reminder_offer_renders() => Still(() =>
    {
        void Both(MainViewModel vm, string stage, params string[] says)
        {
            foreach (var width in new[] { 960, 720 })
            {
                var w = Open(() => new MainWindow { DataContext = vm }, width, 680, false, $"reminder {stage} {width}");
                var texts = w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
                foreach (var s in says) Assert.Contains(s, texts);
                Keep(w, $"dashboard-{stage}-{width}x680");
                w.Close();
            }
        }
        var vm = ReminderDash();
        Both(vm, "01-goal-asks-first");
        Assert.False(vm.ReminderAsCard);
        vm.StartGoalCommand.Execute(null);
        Both(vm, "02-offer-goal-running", "Want John to remind you to save replays?", "Remind me", "Not now");

        var declined = ReminderDash();
        declined.DeclineGoalCommand.Execute(null);
        Both(declined, "03-offer-goal-declined", "Remind me", "Set a 15-game goal");

        vm.AnswerReminderCommand.Execute(true);
        Both(vm, "04-accepted-game-closed");
        Assert.False(vm.ReminderAsCard);
        vm.GameRunning = true;
        vm.StatsApi = StatsApiStage.NeedsRestart;
        Assert.False(vm.ReminderOffered);
        Both(vm, "05-restart-needed", "Restart Rocket League to finish");

        foreach (var (stage, problem, text) in new[]
                 {
                     ("06-error-no-folder", StatsApiSetupResult.NoFolder, "Rocket League's settings folder isn't here yet. Start the game once, then try again."),
                     ("07-error-file-locked", StatsApiSetupResult.Locked, "Couldn't change TAStatsAPI.ini. Close Rocket League, then try again."),
                     ("08-error-not-saved", StatsApiSetupResult.NotSaved, "Couldn't save your settings. Try again."),
                 })
        {
            var bad = ReminderDash(problem);
            bad.StartGoalCommand.Execute(null);
            bad.AnswerReminderCommand.Execute(true);
            Assert.True(bad.Settings is { SaveReminder: false, SaveReminderAsked: false });
            Both(bad, stage, "The reminder isn't on yet", text, "Try again");
        }
    });

    [Fact]
    public Task Reminder_switch_renders() => Still(() =>
    {
        SettingsWindow.Motion = false;
        try
        {
            void Shot(string stage, string says, bool on, StatsApiStage api, bool running, bool? toggle = null, StatsApiSetupResult result = StatsApiSetupResult.Ok)
            {
                foreach (var width in new[] { 600, 480 })
                {
                    var main = ReminderDash(result);
                    main.GameRunning = running;
                    main.Settings = main.Settings with { SaveReminder = on, StatsApiPreviousRate = on ? "0" : null };
                    main.StatsApi = api;
                    var vm = new SettingsViewModel(main.Settings, () => main.Settings) { Updates = main };
                    vm.SetPlayers([new("me", "Kestrel", "Epic", 14, 15)], "me");
                    if (toggle is { } t) vm.SaveReminder = t;
                    if (result != StatsApiSetupResult.Ok) vm.SaveCommand.Execute(null);
                    Assert.Equal(result != StatsApiSetupResult.Ok, vm.Error is not null);
                    var w = Open(() => new SettingsWindow { DataContext = vm }, width, 720, false, $"reminder switch {stage} {width}");
                    var line = w.GetVisualDescendants().OfType<TextBlock>().Single(x => x.IsEffectivelyVisible && x.Text == vm.ReminderStatus);
                    Assert.StartsWith(says, line.Text);
                    line.BringIntoView();
                    w.UpdateLayout();
                    var scroll = line.FindAncestorOfType<ScrollViewer>()!;
                    scroll.Offset = scroll.Offset.WithY(Math.Min(scroll.Offset.Y + 28, scroll.Extent.Height - scroll.Viewport.Height)); // not flush with the edge
                    w.UpdateLayout();
                    Keep(w, $"settings-{stage}-{width}x720");
                    w.Close();
                }
            }
            Shot("01-off", "John speaks up", false, StatsApiStage.GameClosed, false);
            Shot("02-turned-on-not-saved", "Save changes one setting", false, StatsApiStage.Connecting, true, toggle: true);
            Shot("03-saved-restart-needed", "Restart Rocket League", true, StatsApiStage.NeedsRestart, true);
            Shot("04-on-game-closed", "On. It starts with", true, StatsApiStage.GameClosed, false);
            Shot("05-connecting", "Connecting", true, StatsApiStage.Connecting, true);
            Shot("06-connected", "On. John speaks up", true, StatsApiStage.Connected, true);
            Shot("07-no-answer", "Rocket League isn't sending", true, StatsApiStage.NoAnswer, true);
            Shot("08-error-no-folder", "Save changes one setting", false, StatsApiStage.GameClosed, false, toggle: true, result: StatsApiSetupResult.NoFolder);
            Shot("09-turned-off-not-saved", "Rocket League goes back", true, StatsApiStage.Connected, true, toggle: false);
        }
        finally { SettingsWindow.Motion = true; }
    });
}
