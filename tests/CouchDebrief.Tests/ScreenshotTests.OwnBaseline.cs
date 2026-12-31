using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>Each game against your usual win or loss, and the session summary once the game closes (issue #3, variant C).</summary>
public partial class ScreenshotTests
{
    public enum Past { Normal, NoWinsYet, NoLossesYet }

    /// <summary>Tonight, oldest first: a loss cleaner than usual, a win sloppier than usual, a loss with wild shooting.</summary>
    static readonly (RocketLeagueMetrics Game, string Take)[] Session3 =
    [
        (DashboardFixture.Game(new(2026, 12, 17, 20, 7, 0), win: false, dc: 4, missed: 2),
            "Four double commits is two fewer than your usual loss. Still a loss. Down a goal, the second man waits."),
        (DashboardFixture.Game(new(2026, 12, 17, 20, 16, 0), win: true, dc: 6, goals: 2),
            "You won with six double commits, nearly double your usual win. Lucky. Call it early: mine or yours."),
        (DashboardFixture.Game(new(2026, 12, 17, 20, 24, 0), win: false, dc: 5, missed: 6),
            "Six missed shots, your usual loss has two. Take the touch to set it up before you shoot."),
    ];

    static GameHistory PastGames(Past past)
    {
        if (past == Past.Normal) return DashboardFixture.HistoryWithPast(Now);
        var h = GameHistory.InMemory();
        foreach (var g in DashboardFixture.History(Now).Games().Where(g => g.Result == (past == Past.NoWinsYet ? "L" : "W")).Take(6))
            h.Add(g, Dashboard.PlayedAt(g)!.Value.ToUniversalTime());
        return h;
    }

    /// <summary>The game running, tonight's chosen games saved one after another, each with John's take, the clock at 20:30.</summary>
    static MainViewModel Tonight3(Past past, int[] which, bool key = true, CoachTone tone = CoachTone.Honest,
        Func<SessionVsUsual, Action<string>, CancellationToken, Task<string>>? askSession = null)
    {
        var clock = Now;
        var vm = new MainViewModel((key ? new Settings { AiModel = "x", AiKeyProtected = "x" } : new Settings()) with { CoachTone = tone })
        {
            History = PastGames(past), Clock = () => clock, PlaySessions = [new(Now.AddMinutes(-41), Now)],
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(Session3[int.Parse(path)].Game),
            AskCoach = (game, _, _) => Task.FromResult(Session3.Single(t => t.Game == game).Take),
            // John's canned summary has to agree with the night it sums up.
            AskSession = askSession ?? ((s, _, _) => Task.FromResult(s.Wins > 0
                ? "One win, two losses. Your losses had fewer double commits than usual, but you shot like the net owed you money. Set it up first."
                : "No wins tonight, but your losses had fewer double commits than usual. Down a goal, the second man waits.")),
            GameRunning = true,
        };
        foreach (var i in which)
        {
            clock = Dashboard.PlayedAt(Session3[i].Game)!.Value;
            var saving = vm.OnReplaySaved(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            while (!saving.IsCompleted) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
        clock = Now;
        vm.Refresh();
        return vm;
    }

    static readonly (string Size, double Width, bool Full)[] BaselineSizes =
        [("960x680", 960, false), ("720x680", 720, false), ("960-full", 960, true), ("720-full", 720, true)];

    static int Showing(Avalonia.Controls.Window w, string text) =>
        w.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Count(t => t.IsEffectivelyVisible && t.Text == text);

    /// <summary>How often this shows in the conversation.</summary>
    static int InTalk(MainViewModel vm, string text)
    {
        Assert.False(vm.DashboardOpen);
        var w = Open(() => new MainWindow { DataContext = vm }, 960, 680, false, "conversation");
        var shown = Showing(w, text);
        w.Close();
        return shown;
    }

    [Theory]
    [InlineData("01-loss-vs-usual", Past.Normal, new[] { 0, 1, 2 })]
    [InlineData("02-win-vs-usual", Past.Normal, new[] { 0, 1 })]
    [InlineData("03-first-game-of-session", Past.Normal, new[] { 0 })]
    [InlineData("04-no-wins-yet", Past.NoWinsYet, new[] { 0, 1 })]
    [InlineData("05-no-losses-yet", Past.NoLossesYet, new[] { 0 })]
    public Task Game_vs_usual_renders(string stage, Past past, int[] which) => Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var vm = Tonight3(past, which);
            var latest = vm.Latest!;
            Assert.True(latest.HasVs);
            Assert.Equal(stage is "04-no-wins-yet" or "05-no-losses-yet", latest.Vs!.FirstOfKind);
            Assert.Equal(1, InTalk(vm, latest.Verdict)); // under his bubble
            vm.DashboardOpen = true;
            foreach (var (size, width, full) in BaselineSizes)
            {
                var w = Open(() => new MainWindow { DataContext = vm }, width, 680, full, $"game {stage} {size}");
                Assert.Equal(1, Showing(w, latest.Verdict)); // on its card
                Assert.Equal(which.Length, w.GetVisualDescendants().OfType<Avalonia.Controls.Border>()
                    .Count(b => b.Classes.Contains("verdict") && b.IsEffectivelyVisible));
                Keep(w, $"baseline-game-{stage}-{size}");
                w.Close();
            }
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    public static TheoryData<string, int[], bool, string> SummaryStages => new()
    {
        { "01-pending", [0, 1, 2], true, "pending" },
        { "02-ready", [0, 1, 2], true, "ready" },
        { "03-one-game", [0], true, "ready" },
        { "04-no-wins-tonight", [0, 2], true, "ready" },
        { "05-no-wins-yet", [0, 1, 2], false, "ready" },
        { "06-no-key", [0, 1, 2], true, "nokey" },
        { "07-failed", [0, 1, 2], true, "failed" },
    };

    [Theory]
    [MemberData(nameof(SummaryStages))]
    public Task Session_summary_renders(string stage, int[] which, bool normalPast, string ai) => Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var vm = Tonight3(normalPast ? Past.Normal : Past.NoWinsYet, which, key: ai != "nokey", askSession: ai switch
            {
                "pending" => (_, _, _) => new TaskCompletionSource<string>().Task,
                "failed" => (_, _, _) => Task.FromException<string>(new HttpRequestException("down")),
                _ => null,
            });
            vm.GameRunning = false; // the game closes: the session ends and its summary is built
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(vm.HasSummary);
            Assert.Equal(ai switch { "pending" => TakeState.Pending, "nokey" => TakeState.NoKey, "failed" => TakeState.Failed, _ => TakeState.Ready },
                vm.SummaryState);
            Assert.Equal(0, InTalk(vm, vm.Latest!.Verdict)); // the newest bubble is the summary now
            vm.DashboardOpen = true;
            foreach (var (size, width, full) in BaselineSizes)
            {
                var w = Open(() => new MainWindow { DataContext = vm }, width, 680, full, $"summary {stage} {size}");
                Assert.Equal(1, Showing(w, vm.SummaryLine)); // the Tonight strip
                Assert.Equal(1, Showing(w, vm.Latest!.Verdict)); // on its card
                Keep(w, $"baseline-summary-{stage}-{size}");
                w.Close();
            }
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    /// <summary>Regression: with no game yet (empty or dashboard-only), no empty verdict chip sits under John's note.</summary>
    [Fact]
    public Task No_verdict_chip_before_a_game_is_compared() => Session.Dispatch(() =>
    {
        var vm = new MainViewModel(new Settings()) { History = DashboardFixture.History(Now), Clock = () => Now };
        vm.Refresh();
        Assert.Null(vm.Latest);
        foreach (var dashboard in new[] { false, true })
        {
        vm.DashboardOpen = dashboard;
        var w = Open(() => new MainWindow { DataContext = vm }, 960, 680, false, "no verdict");
        Assert.DoesNotContain(w.GetVisualDescendants().OfType<Avalonia.Controls.Border>(), b => b.Classes.Contains("verdict") && b.IsEffectivelyVisible);
        w.Close();
        }
    }, CancellationToken.None);

    /// <summary>B10: John's summary face (a roast after 1 W 2 L) wears the saved tone's colours.</summary>
    [Theory]
    [InlineData(CoachTone.Gentle)]
    [InlineData(CoachTone.Honest)]
    [InlineData(CoachTone.Savage)]
    public Task Session_summary_wears_the_tone(CoachTone tone) => Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var vm = Tonight3(Past.Normal, [0, 1, 2], tone: tone);
            vm.GameRunning = false;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal(TakeState.Ready, vm.SummaryState);
            Assert.Equal(("unimpressed", $"roast-{tone.ToString().ToLowerInvariant()}"), (vm.HeroPose, vm.JohnReaction)); // tray and header
            foreach (var (size, width, full) in BaselineSizes)
            {
                var w = Open(() => new MainWindow { DataContext = vm }, width, 680, full, $"summary {tone} {size}");
                Assert.Equal(tone, HeaderJohn(w).Tone);
                Keep(w, $"baseline-summary-tone-{tone.ToString().ToLowerInvariant()}-{size}");
                w.Close();
            }
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);
}
