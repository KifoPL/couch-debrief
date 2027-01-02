using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;
using static CouchDebrief.Tests.ConcededTests;

namespace CouchDebrief.Tests;

/// <summary>The goals against in the real window, with a 15-game goal running: every stage at both widths, and all of it by keyboard.</summary>
[Collection(HeadlessUi.Name)]
public class ConcededScreenshotTests
{
    /// <summary>Eight games into a goal, then these games land the way real ones do.</summary>
    static MainViewModel Vm(params RocketLeagueMetrics[] games)
    {
        var history = GoalFixture.Before();
        var store = GoalStore.InMemory();
        GoalFixture.Running(played: 8, history: history, store: store);
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            History = history, SavedGoal = store, HistoryRead = true, Clock = () => GoalFixture.Now, GameStartedAt = () => GoalFixture.Now.AddMinutes(-41), GameRunning = true,
            PlaySessions = [new(GoalFixture.Now.AddMinutes(-41), GoalFixture.Now)],
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(games.Single(g => g.File == path)),
            AskCoach = (g, _, _) => Task.FromResult(g.Result == "W" ? "One double commit all game. Keep calling it that early."
                : g.TeamSize == 1 ? "Two shots on target and one wide. Line the next one up before you hit it."
                : "5 double commits, 2 of them while you were behind. Call it before you go."),
        };
        vm.Refresh();
        foreach (var g in games)
        {
            var saving = vm.OnReplaySaved(g.File);
            while (!saving.IsCompleted) Dispatcher.UIThread.RunJobs();
        }
        Assert.True(vm.GoalRunning);
        return vm;
    }

    static readonly (string Name, RocketLeagueMetrics Game, bool Open)[] Stages =
    [
        ("01-idle", Game("1-4", Four), false), ("02-open", Game("1-4", Four), true), ("03-clean-sheet", Game("2-0", []), false),
        ("04-no-data", Game("1-3", []), false),
        ("05-1v1", Game("2-3", [At(38, 2600, 7760, 0, false, null), At(140, -4700, 610, 74, false, null), At(262, -400, 4800, 100, false, null)], 1), true),
        ("06-3v3", Game("0-2", [At(77, -1000, 4300, 41, true, 300), At(190, 900, 6100, 15, false, -4600)], 3), true),
        ("07-demolished", Game("1-3", [new(64, null, false, Demolished: true), At(201, -4950, 300, 30, true, -900), new(280, null, false)]), true),
        ("08-one-missing", Game("1-4", Four[..3]), true),
    ];

    static Task Still(Action body) => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try { body(); }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    static Border Card(Window w, ReplayEntry entry) => w.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("cushion") && b.DataContext == entry);
    static ToggleButton Disclosure(Window w, ReplayEntry entry) => Card(w, entry).GetVisualDescendants().OfType<ToggleButton>().Single();

    static void Settle(Window w)
    {
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
    }

    static void Press(Window w, PhysicalKey key)
    {
        w.KeyPressQwerty(key, RawInputModifiers.None);
        w.KeyReleaseQwerty(key, RawInputModifiers.None);
        Settle(w);
    }

    static void InSight(Window w, ReplayEntry entry)
    {
        var card = Card(w, entry);
        var top = card.TranslatePoint(default, w)!.Value.Y;
        Assert.True(top >= -0.5 && top + card.Bounds.Height <= w.Height + 0.5, $"the card is at {top} to {top + card.Bounds.Height}");
    }

    [Fact]
    public Task Every_stage_renders() => Still(() =>
    {
        foreach (var (name, game, open) in Stages)
            foreach (var (size, width, tall) in new[] { ("960x680", 960.0, false), ("720x680", 720.0, false), ("960-full", 960.0, true), ("720-full", 720.0, true) })
            {
                var vm = Vm(game);
                var latest = vm.Latest!;
                if (open && tall) latest.ConcededOpen = true;
                vm.DashboardOpen = true;
                var w = ScreenshotTests.Open(() => new MainWindow { DataContext = vm }, width, 680, tall, $"{name} {size}");
                Assert.True(w.GetVisualDescendants().OfType<GoalStrip>().Single().IsEffectivelyVisible);
                Assert.Equal(latest.HasConceded, Disclosure(w, latest).IsEffectivelyVisible);
                Assert.DoesNotContain(w.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Show me");
                if (!tall && open)
                {
                    vm.DashboardOpen = false; // the real way there: the link under his bubble, which opens the dashboard and scrolls
                    Settle(w);
                    vm.SeeConcededCommand.Execute(latest);
                    Settle(w);
                    Settle(w);
                    InSight(w, latest);
                }
                else if (!tall && name != "01-idle") { Card(w, latest).BringIntoView(); Settle(w); }
                ScreenshotTests.Keep(w, $"conceded-{name}-{size}");
                w.Close();
            }
    });

    /// <summary>With nothing to link the row under the bubble is gone, and before the first game there is no link at all.</summary>
    [Fact]
    public Task An_empty_link_row_takes_no_height() => Still(() =>
    {
        var vm = new MainViewModel(new Settings()) { History = GameHistory.InMemory(), Clock = () => GoalFixture.Now };
        var w = new MainWindow { DataContext = vm, Width = 960, Height = 680 };
        w.Show();
        Settle(w);
        Assert.DoesNotContain(w.GetVisualDescendants().OfType<Button>(), b => b.Command == vm.SeeConcededCommand);
        w.Close();

        vm = Vm(Game("2-0", []));
        vm.SetTake(vm.Latest!, TakeState.Failed); // nothing to copy, no goal against
        w = new MainWindow { DataContext = vm, Width = 960, Height = 680 };
        w.Show();
        Settle(w);
        var link = w.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.SeeConcededCommand);
        Assert.False(((TalkTake)vm.Newest()).LinksBelow);
        Assert.False(((WrapPanel)link.Parent!).IsVisible);
        w.Close();
    });

    /// <summary>A heavy loss: the list is taller than the window, and the link still shows where it starts.</summary>
    [Fact]
    public Task A_list_taller_than_the_window_shows_its_start() => Still(() =>
    {
        var vm = Vm(Game("0-14", [.. Enumerable.Range(0, 14).Select(i => At(30 * i, -2600, 2700, 40, false, -4000))]));
        var w = new MainWindow { DataContext = vm, Width = 720, Height = 680 };
        w.Show();
        Settle(w);
        vm.SeeConcededCommand.Execute(null);
        Settle(w);
        ScreenshotTests.Keep(w, "conceded-09-fourteen-720x680");
        var disclosure = Disclosure(w, vm.Latest!);
        var top = disclosure.TranslatePoint(default, w)!.Value.Y;
        Assert.True(top >= 0 && top + disclosure.Bounds.Height <= w.Height, $"the disclosure is at {top}, the card is {Card(w, vm.Latest!).Bounds.Height} high");
        w.Close();
    });

    /// <summary>Tab and Space only: the link under John opens the newest list and the focus lands on its disclosure, which says it is open and closes it again.</summary>
    [Fact]
    public Task The_link_and_the_disclosure_work_by_keyboard() => Still(() =>
    {
        var older = Game("0-2", Four[..2], at: new(2026, 12, 17, 20, 13, 0));
        var vm = Vm(older, Game("1-4", Four));
        var w = new MainWindow { DataContext = vm, Width = 960, Height = 680 };
        w.Show();
        w.Activate();
        Settle(w);
        for (var i = 0; i < 20 && (w.FocusManager!.GetFocusedElement() as Button)?.Content as string != "See the 4 goals against"; i++) Press(w, PhysicalKey.Tab);
        Press(w, PhysicalKey.Space);

        var latest = vm.Latest!;
        var disclosure = Disclosure(w, latest);
        Assert.True(latest.ConcededOpen);
        Assert.False(vm.Replays.Single(r => r != latest).ConcededOpen);
        InSight(w, latest);
        Assert.Same(disclosure, w.FocusManager!.GetFocusedElement());
        Assert.Contains(":focus-visible", disclosure.Classes);
        var peer = ControlAutomationPeer.CreatePeerForElement(disclosure);
        Assert.Equal(("4 goals against", ToggleState.On), (peer.GetName(), peer.GetProvider<IToggleProvider>()!.ToggleState));

        Press(w, PhysicalKey.Space);
        Assert.False(latest.ConcededOpen);
        Assert.Equal(ToggleState.Off, peer.GetProvider<IToggleProvider>()!.ToggleState);
        Assert.Same(disclosure, w.FocusManager.GetFocusedElement());
        Press(w, PhysicalKey.Enter);
        Assert.True(latest.ConcededOpen);

        // on to the older game's list
        for (var i = 0; i < 6 && w.FocusManager.GetFocusedElement() is not ToggleButton { DataContext: ReplayEntry { ConcededLabel: "2 goals against" } }; i++) Press(w, PhysicalKey.Tab);
        Press(w, PhysicalKey.Space);
        Assert.True(vm.Replays.Single(r => r != latest).ConcededOpen);
        w.Close();
    });
}
