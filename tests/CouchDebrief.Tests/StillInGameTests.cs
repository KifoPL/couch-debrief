using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;

namespace CouchDebrief.Tests;

/// <summary>Nothing in the coach's window moves while Rocket League runs, also with the window in front on a second monitor: a loop there costs
/// the game frames. With the game closed the same things do move, so these tests see what they look for. The question field has its own test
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
                        Analyze = (_, _) => Task.FromResult<RocketLeague.RocketLeagueMetrics?>(AskFixture.Tonight[0]),
                        AskCoach = (_, _) => new TaskCompletionSource<string>().Task,
                    },
                    "goal" => GoalFixture.Running(played: 15, ask: (_, _) => new TaskCompletionSource<string>().Task),
                    _ => new MainViewModel(WithKey) { Scan = (3, 40) },
                };
                vm.GameRunning = running;
                vm.Refresh();
                if (what == "take") _ = vm.OnReplaySaved("a.replay");
                var w = Front(vm);
                bool Pending() => what == "take" ? vm.HeroPending : what == "goal" ? vm.GoalPending : vm.Scanning;
                for (var i = 0; i < 200 && !Pending(); i++) { Thread.Sleep(5); Settle(w); } // the replay is read on another thread
                Settle(w);
                Assert.True(Pending(), what); // the line that says so stays
                Assert.True(Loops(w) == !running, $"{what}, game running: {running}");
                Assert.False(EmptyBar(w), what); // it would read as 0%

                if (what != "take") // a game that starts or closes takes the bubble away
                {
                    vm.GameRunning = !running;
                    Settle(w);
                    Assert.True(Loops(w) == running, $"{what}, then game running: {!running}");
                }
                w.Close();
            }
    });

    /// <summary>A take, an error line and a card that arrive.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public Task Nothing_fades_in_while_the_game_runs(bool running) => Ui(() =>
    {
        var vm = new MainViewModel(WithKey with { SaveReminder = true })
        {
            Clock = () => AskFixture.Now, GameRunning = running,
            Analyze = (_, _) => Task.FromResult<RocketLeague.RocketLeagueMetrics?>(AskFixture.Tonight[0]),
            AskCoach = (_, _) => Task.FromResult("Call the ball."),
        };
        vm.Refresh();
        var w = Front(vm);
        _ = vm.OnReplaySaved("a.replay");
        vm.StatsApi = StatsApiStage.NeedsRestart;
        for (var i = 0; i < 200 && !vm.HeroTakes; i++) { Thread.Sleep(5); Settle(w); }
        Settle(w);
        var take = w.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("bubble") && t.Classes.Contains("take"));
        var card = w.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("arrive") && b.IsEffectivelyVisible);
        Assert.Equal(!running, take.IsAnimating(Visual.OpacityProperty));
        Assert.Equal(!running, card.IsAnimating(Visual.OpacityProperty));

        vm.GameRunning = !running; // a game that starts or closes with the window open
        Assert.Equal(running, w.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "Scroll").Classes.Contains("motion"));
        w.Close();
    });
}
