using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.RocketLeague;
using static CouchDebrief.Tests.GoalFixture;

namespace CouchDebrief.Tests;

/// <summary>Every stage of the 15-game goal in the real window: nothing clipped at both widths, and all of it by keyboard.</summary>
[Collection(HeadlessUi.Name)]
public class GoalScreenshotTests
{
    static readonly Func<Goal, CancellationToken, Task<string>> Never = (_, _) => new TaskCompletionSource<string>().Task;
    static readonly Func<Goal, CancellationToken, Task<string>> Down = (_, _) => Task.FromException<string>(new HttpRequestException("down"));
    static Func<Goal, CancellationToken, Task<string>> Says(string words) => (_, _) => Task.FromResult(words);

    static MainViewModel Offer(Action<MainViewModel>? then = null, int before = 34)
    {
        var vm = Vm(Before(before), () => Now);
        then?.Invoke(vm);
        return vm;
    }

    /// <summary>The next game lands the way a real one does, with John's take on it.</summary>
    static MainViewModel Saved(MainViewModel vm, int game)
    {
        var saving = vm.OnReplaySaved($"{game}");
        while (!saving.IsCompleted) Dispatcher.UIThread.RunJobs();
        return vm;
    }

    static readonly (string Name, Func<MainViewModel> Make, GoalStage Stage, bool Full)[] Stages =
    [
        ("offer-01-idle", () => Offer(), GoalStage.Offer, true),
        ("offer-02-focus", () => Offer(), GoalStage.Offer, false),
        ("offer-03-another-picked", () => Offer(x => { x.ChooseGoalCommand.Execute(null); x.PickGoalCommand.Execute(Accuracy); }), GoalStage.Offer, false),
        ("offer-04-not-now", () => Offer(x => x.DeclineGoalCommand.Execute(null)), GoalStage.Declined, false),
        ("offer-05-too-few-games", () => Offer(before: 8), GoalStage.Hidden, false),
        ("running-01-just-started", () => Running(), GoalStage.Running, false),
        ("running-02-too-early", () => Running(played: 3), GoalStage.Running, false),
        ("running-03-midway", () => Running(played: 9), GoalStage.Running, true),
        ("running-04-midway-shot-accuracy", () => Running(Accuracy, 11, Story.Accuracy), GoalStage.Running, false),
        ("running-05-end-confirm", () => { var x = Running(played: 9); x.AskEndGoalCommand.Execute(null); return x; }, GoalStage.Running, false),
        ("running-06-with-a-take", () => Saved(Running(played: 8), 8), GoalStage.Running, false),
        ("verdict-01-pending", () => Running(played: 15, ask: Never), GoalStage.Verdict, false),
        ("verdict-02-improved", () => Running(played: 15, ask: Says("2.8 a game. Your teammate's allowed to touch the ball now. Keep calling it.")), GoalStage.Verdict, true),
        ("verdict-03-no-change", () => Running(played: 15, story: Story.Same,
            ask: Says("From 4.9 to 4.5. That's a rounding error with a couch. Same goal again, but this time say mine out loud.")), GoalStage.Verdict, false),
        ("verdict-04-could-be-luck-no-key", () => Running(played: 15, story: Story.Lucky, key: false), GoalStage.Verdict, false),
        ("verdict-05-worse", () => Running(played: 15, story: Story.Worse,
            ask: Says("I said fewer and you went for a record. 6.5 a game. Call it before you go, every time.")), GoalStage.Verdict, false),
        ("verdict-06-ai-failed", () => Running(played: 15, ask: Down), GoalStage.Verdict, false),
        ("verdict-07-with-the-15th-games-take", () => Saved(Running(played: 14), 14), GoalStage.Verdict, false),
    ];

    [Fact]
    public Task Every_stage_renders() => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            foreach (var (name, make, stage, full) in Stages)
                foreach (var (size, width, tall) in new[] { ("960x680", 960.0, false), ("720x680", 720.0, false), ("960-full", 960.0, true), ("720-full", 720.0, true) })
                {
                    if (tall && !full) continue;
                    var vm = make();
                    vm.DashboardOpen = true;
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(stage, vm.GoalStage);
                    Assert.Equal(stage == GoalStage.Verdict && !name.Contains("pending"), vm.GoalWorded && vm.GoalVerdict.Length > 0);
                    var w = ScreenshotTests.Open(() => new MainWindow { DataContext = vm }, width, 680, tall, $"{name} {size}");
                    Assert.Equal(stage != GoalStage.Hidden, w.GetVisualDescendants().OfType<GoalStrip>().Single().IsEffectivelyVisible);
                    if (name.EndsWith("focus", StringComparison.Ordinal))
                    {
                        w.Activate();
                        Find(w, "Start the 15-game goal").Focus(NavigationMethod.Tab);
                        w.UpdateLayout();
                    }
                    ScreenshotTests.Keep(w, $"goal-{name}-{size}");
                    w.Close();
                }
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    /// <summary>The visible button with this text or accessible name.</summary>
    static Control Find(Window w, string name) => w.GetVisualDescendants().OfType<Button>()
        .Single(b => b.IsEffectivelyVisible && b.FindAncestorOfType<GoalStrip>() is not null && (AutomationProperties.GetName(b) ?? b.Content as string) == name);

    static void Press(Window w, PhysicalKey key)
    {
        w.KeyPressQwerty(key, RawInputModifiers.None);
        w.KeyReleaseQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
    }

    /// <summary>The way out stays quieter than the action next to it, also under the mouse.</summary>
    [Fact]
    public Task A_soft_link_stays_muted_on_hover() => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var vm = Offer();
            vm.DashboardOpen = true;
            var w = new MainWindow { DataContext = vm, Width = 960, Height = 680 };
            w.Show();
            string Hovered(string name)
            {
                var b = Find(w, name);
                w.MouseMove(b.TranslatePoint(new(b.Bounds.Width / 2, b.Bounds.Height / 2), w)!.Value);
                Dispatcher.UIThread.RunJobs();
                Assert.True(b.IsPointerOver);
                return ((Avalonia.Media.ISolidColorBrush)b.GetVisualDescendants().OfType<Border>().Single(x => x.Name == "line").BorderBrush!).Color.ToString();
            }
            string Brush(string key) => ((Avalonia.Media.ISolidColorBrush)Avalonia.Application.Current!.FindResource(key)!).Color.ToString();
            Assert.Equal((Brush("MutedTextBrush"), Brush("ShellBrush")), (Hovered("Not now"), Hovered("Pick another")));
            w.Close();
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    static string Focused(Window w) => w.FocusManager?.GetFocusedElement() is Control c ? AutomationProperties.GetName(c) ?? (c as Button)?.Content as string ?? c.GetType().Name : "nothing";

    /// <summary>Tabs from wherever the focus is until this control has it, then presses Space.</summary>
    static void TabTo(Window w, string name)
    {
        for (var i = 0; i < 12 && Focused(w) != name; i++) Press(w, PhysicalKey.Tab);
        Assert.Equal(name, Focused(w));
        Press(w, PhysicalKey.Space);
    }

    /// <summary>
    /// The whole flow with Tab and Space only. A button that goes away when pressed hands the focus to what took its place, so the
    /// next step is a few tabs away and never back at the top of the window; the minute refresh leaves the focus alone.
    /// </summary>
    [Fact]
    public Task The_whole_flow_works_by_keyboard_and_the_refresh_keeps_the_focus() => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var history = Before();
            var clock = Start;
            var vm = Vm(history, () => clock);
            vm.DashboardOpen = true;
            var w = new MainWindow { DataContext = vm, Width = 960, Height = 680 };
            w.Show();
            w.Activate();
            Find(w, "Not now").Focus(NavigationMethod.Tab);
            Press(w, PhysicalKey.Space);
            Assert.True(vm.GoalDeclined);
            Assert.Equal("Set a 15-game goal", Focused(w));
            Press(w, PhysicalKey.Space);
            Assert.True(vm.GoalOffered);

            TabTo(w, "Pick another");
            Assert.True(vm.GoalChoosing);
            TabTo(w, "Better shot accuracy");
            Assert.Equal("Better shot accuracy over your next 15 saved games?", vm.GoalAsk);
            vm.Refresh();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Better shot accuracy", Focused(w));

            TabTo(w, "Start the 15-game goal");
            Assert.True(vm.GoalRunning);
            Assert.Equal("End goal", Focused(w));
            vm.Refresh();
            Assert.Equal("End goal", Focused(w));
            Press(w, PhysicalKey.Space);
            Assert.True(vm.GoalEnds);
            Assert.Equal("Keep going", Focused(w)); // the safe one: a second press must not end it
            Press(w, PhysicalKey.Space);
            Assert.True(vm.GoalRuns);
            Assert.Equal("End goal", Focused(w));

            clock = Now;
            Add(history, GoalGames(15, Story.Accuracy));
            vm.Refresh();
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            Find(w, "Next goal").Focus(NavigationMethod.Tab);
            Press(w, PhysicalKey.Space);
            Assert.True(vm.GoalOffered);
            w.Close();
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);
}
