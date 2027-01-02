using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>Mode pills (issue #9, variant B): one mode's numbers at a time, pills only for players with more than one mode.</summary>
public partial class ScreenshotTests
{
    /// <summary>A game saved tonight, in each mode.</summary>
    static RocketLeagueMetrics SavedTonight(int teamSize, int minutesAgo = 20) => teamSize switch
    {
        3 => DashboardFixture.Game(Now.AddMinutes(-minutesAgo), false, dc: 11, missed: 2, goals: 0, shots: 1, teamSize: 3),
        1 => DashboardFixture.Game(Now.AddMinutes(-minutesAgo), true, missed: 1, goals: 4, shots: 7, saves: 3, teamSize: 1),
        _ => DashboardFixture.Game(Now.AddMinutes(-minutesAgo), false, dc: 7, missed: 3, shots: 1),
    };

    /// <summary>The game running, these replays saved one after another tonight, the clock at 20:30.</summary>
    static MainViewModel ModesWindow(GameHistory history, params int[] saves)
    {
        var clock = Now.AddMinutes(-7 * saves.Length);
        var games = saves.Select((m, i) => SavedTonight(m, 7 * (saves.Length - i))).ToList();
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            History = history, Clock = () => clock, GameStartedAt = () => Now.AddMinutes(-40), GameRunning = true, PlaySessions = [new(Now.AddMinutes(-40), Now)],
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(games[int.Parse(path)]),
            AskSession = (_, _, _) => Task.FromResult("One win, two losses across two modes. The 3v3 losses were the double commits again."),
        };
        for (var i = 0; i < games.Count; i++)
        {
            clock = clock.AddMinutes(7);
            var saving = vm.OnReplaySaved(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            while (!saving.IsCompleted) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
        vm.Refresh();
        return vm;
    }

    static readonly (string Size, double Width, bool Full)[] ModeSizes = [("960x680", 960, false), ("720x680", 720, false), ("960-full", 960, true)];

    /// <summary>Renders at the fold, narrow and full height (nothing cut off), and returns the pills' labels as shown.</summary>
    static List<string> RenderModes(string name, Func<MainViewModel> make)
    {
        MainWindow.Motion = false;
        try
        {
            List<string> pills = [];
            foreach (var (size, width, full) in ModeSizes)
            {
                var w = Open(() => { var vm = make(); vm.DashboardOpen = true; return new MainWindow { DataContext = vm }; }, width, 680, full, $"{name} {size}");
                pills = [.. w.GetVisualDescendants().OfType<Avalonia.Controls.RadioButton>()
                    .Where(r => r.GroupName == "mode" && r.IsEffectivelyVisible).Select(r => (r.IsChecked == true ? "*" : "") + r.Content)];
                Keep(w, $"modes-{name}-{size}");
                w.Close();
            }
            return pills;
        }
        finally { MainWindow.Motion = true; }
    }

    [Fact]
    public Task A_2v2_only_player_sees_no_mode_pills() => Session.Dispatch(() =>
    {
        var vm = ModesWindow(DashboardFixture.History(Now), 2);
        Assert.False(vm.ShowModePills);
        Assert.Equal(2, vm.Mode);
        Assert.Empty(RenderModes("only-2v2", () => ModesWindow(DashboardFixture.History(Now), 2)));
    }, CancellationToken.None);

    [Fact]
    public Task Mixed_history_opens_on_the_newest_games_mode_with_pills_in_2v2_3v3_1v1_order() => Session.Dispatch(() =>
    {
        var vm = ModesWindow(DashboardFixture.MixedHistory(Now), 3);
        Assert.True(vm.ShowModePills);
        Assert.Equal(3, vm.Mode);
        Assert.Equal("Worse than your usual 3v3 loss: double commits 11, you average 8.5.", vm.Latest!.Verdict);
        Assert.Equal("Loss 1–3 · 5:00 · 3v3", vm.Latest.Title);
        Assert.Equal("5 W · 5 L", vm.WinLoss); // the 3v3 games only: 9 before plus tonight's
        Assert.Equal(["2v2", "*3v3", "1v1"], RenderModes("mixed-newest-3v3", () => ModesWindow(DashboardFixture.MixedHistory(Now), 3)));
    }, CancellationToken.None);

    [Fact]
    public Task Picking_1v1_switches_every_number_below_and_drops_the_teammate_ones() => Session.Dispatch(() =>
    {
        var vm = ModesWindow(DashboardFixture.MixedHistory(Now), 3);
        var today = vm.Today;
        var days = vm.Days;

        vm.PickModeCommand.Execute(1);

        Assert.Equal(1, vm.Mode);
        Assert.Equal("3 W · 4 L", vm.WinLoss);
        Assert.Equal(7, vm.Recent.Count);
        Assert.False(vm.HasMateLeft);
        Assert.DoesNotContain(vm.Comparisons, c => c.Label.Contains("double commit", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("double commit", vm.NextGame ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.Equal(today, vm.Today); // time played counts every mode
        Assert.Equal(days, vm.Days);

        // the pick holds when another game comes in
        vm.History.Add(SavedTonight(2, 1), Now.ToUniversalTime());
        vm.Refresh();
        Assert.Equal(1, vm.Mode);

        Assert.Equal(["2v2", "3v3", "*1v1"], RenderModes("1v1", () =>
        {
            var v = ModesWindow(DashboardFixture.MixedHistory(Now), 3);
            v.PickModeCommand.Execute(1);
            return v;
        }));
    }, CancellationToken.None);

    [Fact]
    public Task Picking_3v3_counts_teammate_left_early_and_keeps_double_commits() => Session.Dispatch(() =>
    {
        var vm = ModesWindow(DashboardFixture.MixedHistory(Now), 2);
        Assert.Equal(2, vm.Mode);
        vm.PickModeCommand.Execute(3);
        Assert.Equal(3, vm.Mode);
        Assert.True(vm.HasMateLeft);
        Assert.Contains(vm.Comparisons, c => c.Label == "Double commits");
        RenderModes("3v3", () =>
        {
            var v = ModesWindow(DashboardFixture.MixedHistory(Now), 3);
            v.PickModeCommand.Execute(3);
            return v;
        });
    }, CancellationToken.None);

    [Fact]
    public Task Played_today_counts_every_mode_when_time_comes_from_replays() => Session.Dispatch(() =>
    {
        var h = DashboardFixture.History(Now);
        h.Add(SavedTonight(3, 60), Now.ToUniversalTime());
        h.Add(SavedTonight(2, 30), Now.ToUniversalTime());
        var vm = new MainViewModel(new Settings()) { History = h, Clock = () => Now };
        vm.Refresh();
        var all = vm.Today;
        vm.PickModeCommand.Execute(3);
        Assert.Equal(all, vm.Today); // the one 3v3 game alone would be 5 min
        Assert.NotEqual("5 min", all);
    }, CancellationToken.None);

    [Fact]
    public Task A_first_1v1_game_after_only_2v2_sets_the_bar_and_brings_the_pills() => Session.Dispatch(() =>
    {
        var vm = ModesWindow(DashboardFixture.History(Now), 2, 1);
        Assert.Equal("Your first 1v1 win on record. It sets the bar.", vm.Latest!.Verdict);
        Assert.Equal("8 shot attempts, 7 on target · 3 saves", vm.Latest.Details);
        Assert.Equal(1, vm.Mode);
        Assert.Equal(["2v2", "*1v1"], RenderModes("first-1v1", () => ModesWindow(DashboardFixture.History(Now), 2, 1)));
    }, CancellationToken.None);

    [Fact]
    public Task A_mixed_night_sums_up_every_game_once_the_game_closes() => Session.Dispatch(() =>
    {
        MainViewModel Closed()
        {
            var v = ModesWindow(DashboardFixture.MixedHistory(Now), 3, 1, 3);
            v.GameRunning = false;
            while (v.SummaryState is TakeState.Pending) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            return v;
        }
        var vm = Closed();
        Assert.True(vm.HasSummary);
        Assert.Equal(3, vm.SummaryDots.Count);
        RenderModes("mixed-night-closed", Closed);
    }, CancellationToken.None);
}
