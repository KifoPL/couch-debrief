using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>Every kind of call in the real window and on the share card, and a session with nothing to fix.</summary>
public partial class ScreenshotTests
{
    /// <summary>One saved game with a long-term missed-shots focus behind it. The coach's words are filler: they come from an AI.</summary>
    static MainViewModel Judged(RocketLeagueMetrics game, string take = "The coach's words on this game go here, about as long as this.",
        DateTime? now = null)
    {
        var clock = Dashboard.PlayedAt(game)!.Value;
        var history = DashboardFixture.HistoryWithPast(Now);
        for (var i = 0; i < 4; i++) // off-target losses, so missed shots is what tells his losses apart
            history.Add(DashboardFixture.Game(Now.AddDays(-3 - i).AddHours(-4), win: false, dc: 5, missed: 9), Now.AddDays(-3 - i).AddHours(-4).ToUniversalTime());
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            History = history, Clock = () => clock, GameStartedAt = () => Now.AddMinutes(-41), GameRunning = true, PlaySessions = [new(Now.AddMinutes(-41), Now)],
            Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(game), AskCoach = (_, _, _) => Task.FromResult(take),
            AskSession = (_, _, _) => Task.FromResult(take),
        };
        var saving = vm.OnReplaySaved(game.File);
        while (!saving.IsCompleted) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        clock = now ?? Now;
        vm.Refresh();
        Assert.Equal("missed_shots", vm.Focus!.Key);
        return vm;
    }

    static readonly DateTime SavedAt = new(2026, 12, 17, 20, 24, 0);

    public static TheoryData<string, CallKind> Calls => new()
    {
        { "01-win-keep-it-up", CallKind.KeepItUp }, { "02-win-bad-stat", CallKind.Fix }, { "03-loss-teammate-missed", CallKind.TeammateMissed },
        { "04-loss-teammate-left", CallKind.TeammateLeft }, { "05-loss-teammate-idle", CallKind.TeammateIdle },
        { "06-loss-focus-clean", CallKind.Fix }, { "07-loss-nothing-to-fix", CallKind.CleanLoss },
    };

    static RocketLeagueMetrics GameOf(string stage) => stage[..2] switch
    {
        "01" => DashboardFixture.Game(SavedAt, win: true, shots: 8, missed: 0, dc: 2),
        "02" => DashboardFixture.Game(SavedAt, win: true, shots: 3, missed: 5, dc: 2),
        "03" => DashboardFixture.Game(SavedAt, win: false, shots: 5, missed: 0, mateShots: 1, mateMissed: 5),
        "04" => DashboardFixture.Game(SavedAt, win: false, mateMinutes: 1.4),
        "05" => DashboardFixture.Game(SavedAt, win: false, mateIdle: 48),
        "06" => DashboardFixture.Game(SavedAt, win: false, missed: 0, dc: 11),
        _ => DashboardFixture.Game(SavedAt, win: false, shots: 4, missed: 0, dc: 1),
    };

    static void NextGameShows(Avalonia.Controls.Window w, bool shown)
    {
        Assert.Equal(shown ? 1 : 0, Showing(w, "Next game"));
        Assert.Equal(shown ? 1 : 0, Showing(w, "Fix this next"));
    }

    [Theory]
    [MemberData(nameof(Calls))]
    public Task Each_call_renders(string stage, CallKind kind) => Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var vm = Judged(GameOf(stage));
            Assert.Equal(kind, vm.Latest!.Call!.Kind);
            Assert.True(vm.HeroTakes);
            Assert.Equal((1, 1), (InTalk(vm, vm.Latest.Verdict), InTalk(vm, vm.Latest.VerdictMark))); // under the bubble
            vm.DashboardOpen = true;
            if (stage == "06-loss-focus-clean") Assert.Equal("double_commits", vm.Latest.Call.Stat!.Key); // clean on the focus, so the fix is another stat
            foreach (var (size, width, full) in BaselineSizes)
            {
                var w = Open(() => new MainWindow { DataContext = vm }, width, 680, full, $"call {stage} {size}");
                NextGameShows(w, kind == CallKind.Fix);
                Assert.Equal(1, Showing(w, vm.Latest.Verdict)); // on the card
                Assert.Equal(1, Showing(w, vm.Latest.VerdictMark));
                // the worst row keeps its place and loses its Marigold while there is nothing to fix
                var name = w.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Single(t => t.Classes.Contains("name")
                    && t.FindAncestorOfType<Avalonia.Controls.Grid>() is { } row && row.Classes.Contains("worst"));
                Assert.Equal(kind == CallKind.Fix ? "#ffffc531" : "#fffff9f2", ((Avalonia.Media.ISolidColorBrush)name.Foreground!).Color.ToString());
                Keep(w, $"call-{stage}-{size}");
                w.Close();
            }
            using var card = ShareCard.Render(vm.HeroShare!, CoachId.John, "John Debrief");
            if (Environment.GetEnvironmentVariable("SCREENSHOT_DIR") is { Length: > 0 } dir)
                card.Save(Path.Combine(dir, $"share-call-{stage}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    [Fact]
    public Task The_next_game_strip_is_back_45_minutes_after_a_win_with_nothing_to_fix() => Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var vm = Judged(GameOf("01"), now: SavedAt.AddMinutes(46));
            Assert.Equal(CallKind.KeepItUp, vm.Latest!.Call!.Kind);
            vm.DashboardOpen = true;
            foreach (var (size, width, full) in BaselineSizes)
            {
                var w = Open(() => new MainWindow { DataContext = vm }, width, 680, full, $"call 08 after 45 min {size}");
                NextGameShows(w, true);
                Keep(w, $"call-08-win-keep-it-up-after-45-min-{size}");
                w.Close();
            }
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    [Theory]
    [InlineData("01-win-keep-it-up")]
    [InlineData("04-loss-teammate-left")]
    [InlineData("02-win-bad-stat")]
    public Task The_summary_of_such_a_session_renders(string stage) => Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var vm = Judged(GameOf(stage));
            vm.GameRunning = false;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal(TakeState.Ready, vm.SummaryState);
            Assert.Equal(stage.StartsWith("04") ? "watching" : "win", vm.JohnReaction);
            vm.DashboardOpen = true;
            foreach (var (size, width, full) in BaselineSizes)
            {
                var w = Open(() => new MainWindow { DataContext = vm }, width, 680, full, $"call summary {stage} {size}");
                NextGameShows(w, stage == "02-win-bad-stat");
                Assert.Equal(1, Showing(w, vm.SummaryLine));
                Keep(w, $"call-summary-{stage}-{size}");
                w.Close();
            }
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    /// <summary>The evening with every shot on target: the loss under the bubble, its card, and the Tonight strip.</summary>
    [Fact]
    public Task Every_shot_on_target_renders() => Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var playing = ReportedGames.Played();
            while (!playing.IsCompleted) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var vm = playing.Result;
            Assert.Equal(1, InTalk(vm, "Better than your usual loss: 5 of 5 shots on target.")); // under the bubble, and below on the card
            vm.DashboardOpen = true;
            foreach (var (size, width, full) in BaselineSizes)
            {
                var w = Open(() => new MainWindow { DataContext = vm }, width, 680, full, $"perfect shots {size}");
                Assert.Equal(1, Showing(w, "Better than your usual loss: 5 of 5 shots on target."));
                Assert.Equal(1, Showing(w, "Better than your usual win: 3 of 3 shots on target."));
                Assert.Equal(2, Showing(w, "About your usual win. Nothing stands out."));
                Keep(w, $"perfect-shots-{size}");
                w.Close();
            }
            vm.GameRunning = false;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            foreach (var (size, width, full) in BaselineSizes)
            {
                var w = Open(() => new MainWindow { DataContext = vm }, width, 680, full, $"perfect shots summary {size}");
                Assert.Equal(1, Showing(w, "Shots on target in tonight's losses: 5 of 5."));
                Keep(w, $"perfect-shots-summary-{size}");
                w.Close();
            }
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);
}
