using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;

namespace CouchDebrief.Tests;

/// <summary>Nothing in the coach's window moves while Rocket League runs, also with the window in front on a second monitor: a loop there costs
/// the game frames. With the game closed John and the bars do move, so these tests see what they look for. What comes in is there at once, always. The question field has its own test
/// in <see cref="AskJohnScreenshotTests"/>.</summary>
[Collection(HeadlessUi.Name)]
public class StillInGameTests
{
    static readonly Settings WithKey = AskFixture.WithKey;

    static MainWindow Front(MainViewModel vm)
    {
        var w = new MainWindow { DataContext = vm, Width = 960, Height = 1400 };
        w.Show();
        w.Activate();
        Settle(w);
        return w;
    }

    static void Settle(Window w)
    {
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
    }

    static Task Ui(Action body) => ScreenshotTests.Session.Dispatch(body, CancellationToken.None);

    [Fact]
    public Task John_in_front_holds_his_pose_until_the_game_closes() => Ui(() =>
    {
        var vm = new MainViewModel(WithKey) { Clock = () => AskFixture.Now };
        vm.Refresh();
        var w = Front(vm);
        var john = ScreenshotTests.HeaderJohn(w);
        Assert.True(john.Animating);

        vm.GameRunning = true;
        Assert.False(john.Animating);
        Assert.False(john.Resting); // his state's own pose, not the background still
        Assert.Equal("watching", john.Reaction);
        var frame = john.Frame;
        john.Advance(2000); // nothing to step
        Assert.Same(frame, john.Frame);

        vm.GameRunning = false;
        Assert.True(john.Animating);
        w.Close();
    });

    static bool Loops(Window w) => w.GetVisualDescendants().OfType<ProgressBar>().Any(b => b.IsEffectivelyVisible && b.IsIndeterminate);
    static bool EmptyBar(Window w) => w.GetVisualDescendants().OfType<ProgressBar>().Any(b => b.IsEffectivelyVisible && !b.IsIndeterminate);

    [Fact]
    public Task No_pending_bar_loops_while_the_game_runs() => Ui(() =>
    {
        foreach (var what in new[] { "take", "goal", "scan" })
            foreach (var running in new[] { false, true })
            {
                var vm = what switch
                {
                    "take" => new MainViewModel(WithKey)
                    {
                        Clock = () => AskFixture.Now, GameStartedAt = () => AskFixture.Now.AddMinutes(-49),
                        Analyze = (_, _) => Task.FromResult<RocketLeague.RocketLeagueMetrics?>(AskFixture.Tonight[0]),
                        AskCoach = (_, _, _) => new TaskCompletionSource<string>().Task,
                    },
                    "goal" => GoalFixture.Running(played: 15, ask: (_, _) => new TaskCompletionSource<string>().Task),
                    _ => new MainViewModel(WithKey) { Scan = (3, 40) },
                };
                vm.GameRunning = running;
                vm.DashboardOpen = what == "goal"; // its verdict waits there
                vm.Refresh();
                if (what == "take") _ = vm.OnReplaySaved("a.replay");
                var w = Front(vm);
                bool Pending() => what == "take" ? vm.Newest() is TalkTake { Ready: false } : what == "goal" ? vm.GoalPending : vm.Scanning;
                for (var i = 0; i < 200 && !Pending(); i++) { Thread.Sleep(5); Settle(w); } // the replay is read on another thread
                Settle(w);
                Assert.True(Pending(), what); // the line that says so stays
                Assert.True(Loops(w) == !running, $"{what}, game running: {running}");
                Assert.False(EmptyBar(w), what); // it would read as 0%

                if (what != "take") // a game that starts or closes ends the wait for a take
                {
                    vm.GameRunning = !running;
                    Settle(w);
                    Assert.True(Loops(w) == running, $"{what}, then game running: {!running}");
                }
                w.Close();
            }
    });

    /// <summary>Runs real frames for this long; 0 runs none, as in a window that Windows does not draw.</summary>
    static void Frames(Window w, int ms)
    {
        Settle(w);
        for (var watch = System.Diagnostics.Stopwatch.StartNew(); watch.ElapsedMilliseconds < ms; Thread.Sleep(5))
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Settle(w);
        }
    }

    /// <summary>Everything that shows, its parents counted in, is fully there. The links beside an older take wait for the pointer or the focus.</summary>
    static void AllThere(MainWindow w, string when)
    {
        Settle(w);
        var seen = w.GetVisualDescendants().Where(v => v.IsEffectivelyVisible && !v.GetVisualAncestors().OfType<StackPanel>().Any(p => p.Classes.Contains("beside")) && (v is TextBlock { Text.Length: > 0 } or ProgressBar || v is Border b && b.Classes.Contains("seg"))).ToList();
        Assert.NotEmpty(seen);
        foreach (var v in seen)
        {
            var opacity = v.GetSelfAndVisualAncestors().TakeWhile(p => p != w).Aggregate(1.0, (all, p) => all * p.Opacity);
            Assert.True(opacity == 1, $"{when}: {v} \"{(v as TextBlock)?.Text}\" is at {opacity}");
        }
    }

    /// <summary>His words in the newest bubble.</summary>
    static TextBlock Bubble(MainWindow w) => w.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("words") && t.DataContext is TalkItem { Last: true });

    /// <summary>The empty bubble of dev .182: a fade that had not ended when the game started left the coach's next line at opacity 0 for good.</summary>
    [Theory]
    [InlineData("open", 0), InlineData("open", 60), InlineData("open", 400)]
    [InlineData("hidden", 0), InlineData("hidden", 60), InlineData("minimized", 0), InlineData("minimized", 60)]
    public Task His_line_is_there_whenever_the_game_starts_or_closes(string window, int ms) => Ui(() =>
    {
        void Away(MainWindow w) { if (window == "hidden") w.Hide(); else if (window == "minimized") w.WindowState = WindowState.Minimized; }
        void Back(MainWindow w) { if (window == "hidden") w.Show(); else w.WindowState = WindowState.Normal; Frames(w, 400); }

        var clock = AskFixture.Now;
        var vm = AskFixture.Vm(running: true, pump: () => Dispatcher.UIThread.RunJobs(), then: () => clock = clock.AddSeconds(1)); // one thing after another
        var w = Front(vm);
        Frames(w, 400);

        Away(w);
        vm.GameRunning = false; // his summary and the Tonight strip
        Frames(w, ms);
        var summary = vm.Talk[^1].Text; // a window out of sight has not laid it out
        Assert.Equal(vm.SummaryTake, summary);
        vm.GameRunning = true;
        Back(w);
        Assert.False(string.IsNullOrEmpty(Bubble(w).Text) || Bubble(w).Text == summary);
        AllThere(w, "the game started");

        Away(w);
        var saving = vm.OnReplaySaved("now"); // a new line while the game runs
        while (!saving.IsCompleted) Frames(w, 5);
        Frames(w, ms);
        Back(w);
        Assert.True(vm.HeroTakes);
        Assert.Equal(vm.Newest().Text, Bubble(w).Text);
        AllThere(w, "a take came");

        Away(w);
        vm.GameRunning = false;
        Frames(w, ms);
        Back(w);
        Assert.Equal(vm.Newest().Text, Bubble(w).Text);
        AllThere(w, "the game closed");
        w.Close();
    });

    /// <summary>Everything else that used to fade in: at once, and also after a game that starts or closes in the same moment.</summary>
    [Theory]
    [InlineData("error"), InlineData("card"), InlineData("conceded"), InlineData("answer"), InlineData("verdict"), InlineData("segment"), InlineData("bar")]
    public Task What_comes_in_is_there_at_once_and_stays(string what) => Ui(() =>
    {
        foreach (var running in new[] { false, true })
            foreach (var ms in new[] { 0, 60 })
            {
                var vm = what switch
                {
                    "verdict" => GoalFixture.Running(played: 15),
                    "segment" => GoalFixture.Running(played: 5),
                    "bar" => GoalFixture.Running(played: 15, ask: (_, _) => new TaskCompletionSource<string>().Task),
                    "error" => new MainViewModel(WithKey)
                    {
                        Clock = () => AskFixture.Now, GameStartedAt = () => AskFixture.Now.AddMinutes(-49), Analyze = (_, _) => Task.FromResult<RocketLeague.RocketLeagueMetrics?>(AskFixture.Tonight[0]),
                        AskCoach = (_, _, _) => Task.FromException<string>(new CoachTakeException(TakeState.Failed)),
                    },
                    _ => AskFixture.Vm(running: running, settings: WithKey with { SaveReminder = true }, pump: () => Dispatcher.UIThread.RunJobs()),
                };
                vm.GameRunning = running;
                vm.DashboardOpen = what is "conceded" or "verdict" or "segment" or "bar";
                var w = Front(vm);
                Frames(w, 400);
                switch (what)
                {
                    case "error": _ = vm.OnReplaySaved("a.replay"); break;
                    case "card": vm.StatsApi = StatsApiStage.NeedsRestart; break;
                    case "conceded": vm.Replays.First(r => r.HasConceded).ConcededOpen = true; break;
                    case "answer": vm.Question = AskFixture.OnMe; vm.SendQuestionCommand.Execute(null); break;
                }
                bool Here() => what switch
                {
                    "error" => vm.Newest().HasAction, "card" => vm.ReminderAsCard, "answer" => vm.Turn is { Answered: true }, "bar" => vm.GoalPending, "verdict" => vm.GoalDone, _ => true,
                };
                for (var i = 0; i < 400 && !Here(); i++) { Thread.Sleep(5); Settle(w); }
                Assert.True(Here(), what);
                var when = $"{what}, game running: {running}, {ms} ms";
                AllThere(w, when);
                Frames(w, ms);
                vm.GameRunning = !running;
                Assert.Equal(running, w.FindControl<ScrollViewer>("Scroll")!.Classes.Contains("motion")); // the chevron
                AllThere(w, $"{when}, then the other way");
                Frames(w, 300);
                AllThere(w, $"{when}, a moment later");
                w.Close();
            }
    });
}
