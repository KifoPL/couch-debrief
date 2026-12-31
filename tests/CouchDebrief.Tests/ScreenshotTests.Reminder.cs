using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>The save reminder: the band in the coach's window, the dashboard's offer and the switch in Settings.</summary>
public partial class ScreenshotTests
{
    static Task Still(Action body) => Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try { body(); }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    /// <summary>Lays the window out until the pictures, read on another thread, are in.</summary>
    static void Settled(Window w)
    {
        for (var i = 0; i < 200; i++)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            if (w.GetVisualDescendants().OfType<Avalonia.Svg.Skia.Svg>().Where(s => s.IsEffectivelyVisible).All(s => s.Bounds.Width > 0)) return;
            Thread.Sleep(5);
        }
    }

    [Fact]
    public Task Reminder_band_renders_in_every_tone_and_coach() => Still(() =>
    {
        var pictures = new HashSet<string>();
        foreach (var coach in Enum.GetValues<CoachVariant>())
            foreach (var tone in Enum.GetValues<CoachTone>())
                foreach (var (width, height) in new[] { (960, 680), (720, 680), (720, 520) })
                    foreach (var what in new[] { ReminderShows.SaveIt, ReminderShows.GotIt })
                    {
                        var vm = ReminderDash();
                        vm.Settings = vm.Settings with { CoachVariant = coach, CoachTone = tone };
                        vm.Reminder = what;
                        var name = $"reminder-{what}-{coach}-{tone}-{width}x{height}".ToLowerInvariant();
                        var w = Open(() => new MainWindow { DataContext = vm }, width, height, false, name); // checks that no text is cut off
                        Settled(w);
                        var band = w.GetVisualDescendants().OfType<SaveBand>().Single();
                        Assert.Equal((new Avalonia.Point(), (double)width), (band.TranslatePoint(new(), w)!.Value, band.Bounds.Width));
                        Assert.InRange(band.Bounds.Height, 144, 200);
                        var line = Assert.Single(band.GetVisualDescendants().OfType<TextBlock>());
                        Assert.Equal(SaveReminder.Line(what, tone), line.Text);
                        Assert.Equal(Avalonia.Automation.AutomationLiveSetting.Assertive, Avalonia.Automation.AutomationProperties.GetLiveSetting(line));
                        var picture = Assert.Single(band.GetVisualDescendants().OfType<Avalonia.Svg.Skia.Svg>());
                        Assert.Equal(108, picture.Bounds.Width);
                        pictures.Add(picture.Source!);
                        Keep(w, name);
                        w.Close();
                    }
        Assert.Equal(9, pictures.Count); // each coach's own portrait for each tone
    });

    /// <summary>The band comes and goes above a dashboard that is scrolled down, with a question being typed under an open answer.</summary>
    [Fact]
    public Task Reminder_band_leaves_the_dashboard_as_it_was() => Still(() =>
    {
        var vm = AskFixture.Vm(running: true, settings: AskFixture.WithKey with { SaveReminder = true }, pump: () => Avalonia.Threading.Dispatcher.UIThread.RunJobs());
        vm.Question = AskFixture.GoalsAgainst;
        vm.SendQuestionCommand.Execute(null);
        vm.Question = AskFixture.OnMe;
        vm.DashboardOpen = true;
        var w = Open(() => new MainWindow { DataContext = vm }, 720, 680, false, "reminder over a scrolled dashboard");
        Settled(w);
        var band = w.GetVisualDescendants().OfType<SaveBand>().Single();
        var scroll = w.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "Scroll");
        scroll.Offset = scroll.Offset.WithY(300);
        Settled(w);
        var before = (scroll.Offset, vm.Question, vm.TalkOpen);
        Assert.Equal((300d, true, false), (scroll.Offset.Y, vm.TalkOpen, band.IsVisible));
        foreach (var what in new[] { ReminderShows.SaveIt, ReminderShows.GotIt, ReminderShows.Nothing })
        {
            vm.Reminder = what;
            Settled(w);
            Assert.Equal(what != ReminderShows.Nothing, band.IsEffectivelyVisible);
            Assert.Equal(before, (scroll.Offset, vm.Question, vm.TalkOpen));
        }
        w.Close();
    });

    /// <summary>With animations on, as in the app: the band is a still picture that is there at once.</summary>
    [Fact]
    public Task Reminder_band_does_not_move() => Session.Dispatch(() =>
    {
        var vm = ReminderDash();
        var w = new MainWindow { DataContext = vm, Width = 960, Height = 680 };
        w.Show();
        vm.Reminder = ReminderShows.SaveIt;
        w.UpdateLayout();
        var band = w.GetVisualDescendants().OfType<SaveBand>().Single();
        foreach (var c in band.GetVisualDescendants().OfType<Control>().Prepend(band))
        {
            Assert.IsNotType<CouchDebrief.App.John.JohnView>(c);
            Assert.True(c.Transitions is null or { Count: 0 });
            Assert.False(c.IsAnimating(Avalonia.Visual.OpacityProperty) || c.IsAnimating(Avalonia.Visual.RenderTransformProperty));
            Assert.All(c.Styles.OfType<Avalonia.Styling.Style>(), s => Assert.Empty(s.Animations));
        }
        w.Close();
    }, CancellationToken.None);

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
                List<string?> Texts() => [.. w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text)];
                var talk = Texts();
                Keep(w, $"conversation-{stage}-{width}x680");
                vm.DashboardOpen = true; // the goal is there, the coach's offer is with him
                Settled(w);
                var dashboard = Texts();
                foreach (var s in says) Assert.Contains(s, s.Contains("goal") ? dashboard : talk);
                Keep(w, $"dashboard-{stage}-{width}x680");
                vm.DashboardOpen = false;
                w.Close();
            }
        }
        var vm = ReminderDash();
        Both(vm, "01-goal-asks-first");
        Assert.False(vm.ReminderAsCard);
        vm.StartGoalCommand.Execute(null);
        Both(vm, "02-offer-goal-running", "Want John to remind you to save replays?",
            "If you forget, you hear a short sound on the score screen and John says so in this window. This changes one of Rocket League's settings files and keeps the rest of it.", "Remind me", "Not now");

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
            void Shot(string stage, string says, bool on, StatsApiStage api, bool running, bool? toggle = null, StatsApiSetupResult result = StatsApiSetupResult.Ok, bool sound = true, bool fails = false)
            {
                foreach (var width in new[] { 600, 480 })
                {
                    var main = ReminderDash(result);
                    main.GameRunning = running;
                    main.Settings = main.Settings with { SaveReminder = on, ReminderSound = sound, StatsApiPreviousRate = on ? "0" : null };
                    main.StatsApi = api;
                    var vm = new SettingsViewModel(main.Settings, () => main.Settings) { Updates = main, Log = _ => { }, PlayReminder = _ => Task.FromResult(ChimeResult.Failed) };
                    vm.SetPlayers([new("me", "Kestrel", "Epic", 14, 15)], "me");
                    if (fails) vm.HearItCommand.Execute(null);
                    if (toggle is { } t) vm.SaveReminder = t;
                    if (result != StatsApiSetupResult.Ok) vm.SaveCommand.Execute(null);
                    Assert.Equal(result != StatsApiSetupResult.Ok, vm.Error is not null);
                    var w = Open(() => new SettingsWindow { DataContext = vm }, width, 720, false, $"reminder switch {stage} {width}");
                    var line = w.GetVisualDescendants().OfType<TextBlock>().Single(x => x.IsEffectivelyVisible && x.Text == vm.ReminderStatus);
                    Assert.StartsWith(says, line.Text);
                    var slider = w.GetVisualDescendants().OfType<Slider>().Single();
                    Assert.Equal(vm.SaveReminder && sound, slider.IsEffectivelyVisible);
                    Assert.Equal(vm.SaveReminder, w.GetVisualDescendants().OfType<ToggleSwitch>().Single(t => t.OnContent as string == "Play a sound with it").IsEffectivelyVisible);
                    var failure = w.GetVisualDescendants().OfType<TextBlock>().SingleOrDefault(x => x.IsEffectivelyVisible && x.Text is { } t && t.StartsWith("The sound didn't play."));
                    Assert.Equal(fails && sound, failure is not null);
                    (failure ?? line).BringIntoView();
                    w.UpdateLayout();
                    var scroll = line.FindAncestorOfType<ScrollViewer>()!;
                    scroll.Offset = scroll.Offset.WithY(Math.Min(scroll.Offset.Y + 28, scroll.Extent.Height - scroll.Viewport.Height)); // not flush with the edge
                    w.UpdateLayout();
                    Keep(w, $"settings-{stage}-{width}x720");
                    w.Close();
                }
            }
            Shot("01-off", "If you forget, you hear a short sound", false, StatsApiStage.GameClosed, false);
            Shot("02-turned-on-not-saved", "Save changes one setting", false, StatsApiStage.Connecting, true, toggle: true);
            Shot("03-saved-restart-needed", "Restart Rocket League", true, StatsApiStage.NeedsRestart, true);
            Shot("04-on-game-closed", "On. It starts with", true, StatsApiStage.GameClosed, false);
            Shot("05-connecting", "Connecting", true, StatsApiStage.Connecting, true);
            Shot("06-connected", "On. If you forget, you hear a short sound", true, StatsApiStage.Connected, true);
            Shot("07-no-answer", "Rocket League isn't sending", true, StatsApiStage.NoAnswer, true);
            Shot("08-error-no-folder", "Save changes one setting", false, StatsApiStage.GameClosed, false, toggle: true, result: StatsApiSetupResult.NoFolder);
            Shot("09-turned-off-not-saved", "Rocket League goes back", true, StatsApiStage.Connected, true, toggle: false);
            Shot("10-sound-off", "On. If you forget, John says so in the main window. Keep it open", true, StatsApiStage.Connected, true, sound: false);
            Shot("11-sound-failed", "On. If you forget, you hear a short sound", true, StatsApiStage.Connected, true, fails: true);
            Shot("12-sound-failed-then-off", "On. If you forget, John says so", true, StatsApiStage.Connected, true, sound: false, fails: true);
        }
        finally { SettingsWindow.Motion = true; }
    });
}
