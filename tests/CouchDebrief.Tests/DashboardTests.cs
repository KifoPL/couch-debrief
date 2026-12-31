using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;
using static CouchDebrief.Tests.DashboardFixture;

namespace CouchDebrief.Tests;

public class DashboardTests
{
    static readonly DateTime Now = new(2026, 12, 17, 20, 30, 0);

    [Fact]
    public void Splits_wins_and_losses_and_finds_the_worst_gap()
    {
        var games = History(Now).Games();
        var stats = Dashboard.Build(games, [], DashboardPeriod.All, Now);

        Assert.Equal(18, stats.Games);
        Assert.Equal(stats.Games, stats.Wins + stats.Losses);
        var dc = stats.WinsVsLosses.Single(s => s.Key == "double_commits");
        Assert.True(dc.Losses > dc.Wins);
        Assert.NotNull(stats.BiggestGap);
        Assert.Equal(2, stats.LossesMateLeft);
    }

    [Fact]
    public void Period_filters_by_match_date()
    {
        var games = History(Now).Games();
        Assert.True(Dashboard.Build(games, [], DashboardPeriod.Week, Now).Games < Dashboard.Build(games, [], DashboardPeriod.Month, Now).Games);
    }

    [Fact]
    public void Playtime_prefers_the_watcher_and_fills_gaps_from_replays()
    {
        var replays = new[] { Game(Now.AddDays(-3), true), Game(Now.AddDays(-3).AddMinutes(10), false) };
        var logged = new PlaySession[] { new(Now.AddHours(-2), Now) };
        var sessions = Dashboard.Sessions(logged, replays);

        Assert.Equal(2, sessions.Count);
        Assert.Equal(TimeSpan.FromMinutes(15), sessions[0].Length); // 5 min match + 10 min later another ending
        var stats = Dashboard.Build(replays, logged, DashboardPeriod.Week, Now);
        Assert.Equal(TimeSpan.FromHours(2), stats.Today);
        Assert.False(stats.PlaytimeFromReplays);
    }

    [Fact]
    public void Mate_left_needs_a_teammate_with_far_less_time()
    {
        Assert.True(Dashboard.MateLeft(Game(Now, false, mateMinutes: 0.1)));
        Assert.False(Dashboard.MateLeft(Game(Now, false, mateMinutes: 4.6))); // a few demos, not a leaver
    }

    [Fact]
    public void Worst_gap_is_never_an_outcome_stat()
    {
        // Losses score far fewer goals (an outcome), while behaviour differs only a little.
        var games = Enumerable.Range(0, 8).Select(i => Game(Now.AddHours(-i), i % 2 == 0, dc: 3, missed: 1,
            goals: i % 2 == 0 ? 3 : 0, shots: i % 2 == 0 ? 4 : 1, saves: i % 2 == 0 ? 2 : 0)).ToList();
        var stats = Dashboard.Build(games, [], DashboardPeriod.All, Now);

        Assert.True(stats.WinsVsLosses.Single(s => s.Key == "goals").LossGap > stats.WinsVsLosses.Where(s => !s.Outcome).Max(s => s.LossGap));
        Assert.NotNull(stats.BiggestGap);
        Assert.False(stats.BiggestGap!.Outcome);
        Assert.DoesNotContain(stats.BiggestGap.Key, new[] { "goals", "shots", "saves" });
    }

    [Fact]
    public void Next_game_fix_names_the_stat_both_numbers_and_the_fix()
    {
        var stats = Dashboard.Build(History(Now).Games(), [], DashboardPeriod.All, Now);
        var fix = CoachLine.NextGame(stats);

        Assert.NotNull(fix);
        Assert.StartsWith(stats.BiggestGap!.Label, fix);
        Assert.Contains("in losses", fix);
        Assert.Contains("in wins", fix);
        Assert.Null(CoachLine.NextGame(Dashboard.Build([], [], DashboardPeriod.All, Now)));
    }

    [Fact]
    public void Previous_period_is_the_same_length_just_before()
    {
        var games = History(Now).Games();
        var week = Dashboard.Previous(games, [], DashboardPeriod.Week, Now);

        Assert.NotNull(week);
        Assert.Equal(games.Count(g => Dashboard.PlayedAt(g) is { } t && t >= Now.AddDays(-14) && t <= Now.AddDays(-7)), week!.Games);
        Assert.Null(Dashboard.Previous(games, [], DashboardPeriod.All, Now));
        Assert.Null(Dashboard.Previous(games, [], DashboardPeriod.Month, Now)); // nothing 30 to 60 days back
    }

    [Fact]
    public void Last_days_and_recent_results_end_today()
    {
        var stats = Dashboard.Build(History(Now).Games(), [new(Now.AddHours(-2), Now)], DashboardPeriod.Week, Now);

        Assert.Equal(7, stats.LastDays.Count);
        Assert.Equal(TimeSpan.FromHours(2), stats.LastDays[^1]);
        Assert.Equal(Dashboard.RecentCount, stats.RecentWins.Count);
    }

    static CoachSays Says(IReadOnlyList<RocketLeagueMetrics> games, IReadOnlyList<PlaySession> logged, bool running, DateTime now)
    {
        var stats = Dashboard.Build(games, logged, DashboardPeriod.Month, now);
        return CoachLine.For(games, Dashboard.Sessions(logged, games), stats, running, now);
    }

    internal static string Line(IReadOnlyList<RocketLeagueMetrics> games, IReadOnlyList<PlaySession> logged, bool running, DateTime now) =>
        Says(games, logged, running, now).Text;

    [Fact]
    public void Coach_says_take_a_break_after_a_long_session()
    {
        var line = Line(History(Now).Games(), [new(Now.AddHours(-5).AddMinutes(-2), Now.AddMinutes(-2))], false, Now);
        Assert.Contains("5 hours", line);
        Assert.Contains("2 minutes ago", line);
        Assert.Equal(CoachMood.Asleep, Says(History(Now).Games(), [new(Now.AddHours(-5).AddMinutes(-2), Now.AddMinutes(-2))], false, Now).Mood);
    }

    [Theory]
    [InlineData(3, 0, "3 hours of Rocket League")]
    [InlineData(3, 20, "3 hours 20 min of Rocket League")]
    [InlineData(6, 5, "6 hours 5 min of Rocket League")]
    public void Coach_uses_the_real_session_length(int hours, int minutes, string expected)
    {
        var end = Now.AddMinutes(-10);
        var line = Line([], [new(end.AddHours(-hours).AddMinutes(-minutes), end)], false, Now);
        Assert.StartsWith(expected, line);
        Assert.Contains("10 minutes ago", line);
    }

    [Fact]
    public void Coach_says_stand_up_mid_marathon()
    {
        Assert.Contains("hour three", Line([], [new(Now.AddHours(-3.5), Now)], true, Now));
    }

    [Fact]
    public void Coach_says_warm_up_after_days_off()
    {
        var old = Now.AddDays(-6).AddHours(-1);
        var line = Line([.. Enumerable.Range(0, 6).Select(i => Game(old.AddMinutes(i * 7), i % 2 == 0))], [], false, Now);
        Assert.Contains("6 days off", line);
    }

    [Fact]
    public void Coach_calls_out_a_loss_streak()
    {
        var games = Enumerable.Range(0, 3).Select(i => Game(Now.AddMinutes(-60 + i * 8), false)).ToList();
        var says = Says(games, [], true, Now);
        Assert.StartsWith("Three losses in a row", says.Text);
        Assert.Equal(CoachMood.Unimpressed, says.Mood);
    }

    [Fact]
    public void Coach_is_proud_of_a_win_streak()
    {
        var games = Enumerable.Range(0, 4).Select(i => Game(Now.AddMinutes(-60 + i * 8), true)).ToList();
        var says = Says(games, [], false, Now);
        Assert.StartsWith("Four wins in a row", says.Text);
        Assert.Equal(CoachMood.Proud, says.Mood);
    }

    [Fact]
    public void Coach_is_shocked_when_the_teammate_just_left()
    {
        var games = new[] { Game(Now.AddMinutes(-30), true), Game(Now.AddMinutes(-20), false), Game(Now.AddMinutes(-10), false, mateMinutes: 0.5) };
        var says = Says(games, [], false, Now);
        Assert.Contains("teammate bailed", says.Text);
        Assert.Equal(CoachMood.Shocked, says.Mood);
    }

    [Fact]
    public void Coach_backs_the_default_line_with_a_stat_and_points_at_the_fix()
    {
        var line = Line(History(Now).Games(), [new(Now.AddMinutes(-40), Now)], true, Now);
        Assert.Matches(@"^\d+% wins over \d+ games", line);
        Assert.Contains("on the dashboard", line);
        // Regression: it used to say "your losses all look the same", contradicting the losses-vs-wins gap on the card below.
        Assert.DoesNotContain("look the same", line);
        Assert.Contains("losses apart from your wins", line);
    }

    [Fact]
    public void Coach_without_any_games_asks_for_replays()
    {
        var says = Says([], [], false, Now);
        Assert.Contains("haven't seen you play", says.Text);
        Assert.Equal(CoachMood.Asleep, says.Mood);
        Assert.Equal(CoachMood.Watching, Says([], [], true, Now).Mood);
    }

    [Fact]
    public void History_round_trips_through_disk()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cd-history-{Guid.NewGuid():N}.json");
        try
        {
            var h = GameHistory.Load("me", path);
            h.Add(Game(Now, true), Now.ToUniversalTime());
            h.Skip("broken.replay");
            h.Save();

            var back = GameHistory.Load("me", path);
            Assert.Single(back.Games());
            Assert.True(back.Knows("broken.replay"));
            Assert.Empty(GameHistory.Load("someone-else", path).Games());
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void An_older_app_does_not_save_over_a_newer_history()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cd-history-{Guid.NewGuid():N}.json");
        try
        {
            const string newer = """{"Version":999,"PlayerId":"me","Games":[],"Skipped":["kept.replay"]}""";
            File.WriteAllText(path, newer);

            var h = GameHistory.Load("me", path);
            Assert.False(h.Knows("kept.replay"));
            h.Add(Game(Now, true), Now.ToUniversalTime());
            h.Save();

            Assert.Equal(newer, File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    /// <summary>Older games lack some numbers. They are left out of the average, and a stat known on one side only has nothing to compare with.</summary>
    [Fact]
    public void A_missing_stat_is_not_a_zero()
    {
        var now = AskFixture.Now;
        static RocketLeagueMetrics Without(RocketLeagueMetrics g, params string[] keys) => g with
        {
            Players = new Dictionary<string, IReadOnlyDictionary<string, double>>(g.Players) { [g.Me] = g.Players[g.Me].Where(p => !keys.Contains(p.Key)).ToDictionary() },
        };
        RocketLeagueMetrics Game(int hours, bool win, double dc) => AskFixture.Game(now.AddHours(-hours), win, win ? "2-0" : "0-2", dc);
        RocketLeagueMetrics[] games = [Game(5, true, 4), Without(Game(4, true, 4), "double_commits", "shots"), Without(Game(3, false, 6), "dc_behind")];

        var stats = Dashboard.Build(games, [], DashboardPeriod.Week, now);
        Assert.Equal(4, stats.WinsVsLosses.Single(s => s.Key == "double_commits").Wins); // not 2
        var behind = stats.WinsVsLosses.Single(s => s.Key == "dc_behind");
        Assert.Equal((null, 0), (behind.Losses, behind.LossGap));
        Assert.Equal((2, 100 * 4.0 / 6), (stats.ShotsPerMatch, stats.ShotAccuracyPct)); // attempts without shots would read as misses

        var h = GameHistory.InMemory();
        foreach (var g in games) h.Add(g, now.ToUniversalTime());
        var vm = new MainViewModel(AskFixture.WithKey) { History = h, Clock = () => now };
        vm.Refresh();
        Assert.Contains(vm.Comparisons, r => r is { Label: "Double commits", Wins: "4.0", Losses: "6.0" });
        Assert.DoesNotContain(vm.Comparisons, r => r.Label == "Double commits while behind");
    }

    [Fact]
    public void The_coach_gets_no_zero_for_a_side_without_games()
    {
        var focus = new WinLossStat("double_commits", "Double commits", 1, null, true);
        var loss = AskFixture.Tonight[2];
        var user = System.Text.Json.Nodes.JsonNode.Parse(CoachPrompt.Build(loss, "John", focus: focus, call: new GameCall(CallKind.Fix, Baseline.Compare(loss, []).Stats.First(s => s.Key == "double_commits"))).User)!;
        Assert.Equal((1, null), ((double?)user["focus"]!["per_win"], user["focus"]!["per_loss"]));
    }

    /// <summary>"Fix this next" needs three wins and three losses that have the stat, not just three of each.</summary>
    [Theory, InlineData(2, false), InlineData(3, true)]
    public void A_stat_that_few_games_have_is_not_the_one_to_fix(int losses, bool found)
    {
        var now = AskFixture.Now;
        RocketLeagueMetrics Game(int i, bool win)
        {
            var g = AskFixture.Game(now.AddHours(-i - 1), win, win ? "2-0" : "0-2", win ? 1 : 6, missed: 1, boost: 10);
            var has = win || i < 2 * losses;
            return g with { Players = new Dictionary<string, IReadOnlyDictionary<string, double>>(g.Players) { [g.Me] = g.Players[g.Me].Where(p => p.Key != "dc_behind" && (has || p.Key != "double_commits")).ToDictionary() } };
        }
        var stats = Dashboard.Build([.. Enumerable.Range(0, 10).Select(i => Game(i, i % 2 == 1))], [], DashboardPeriod.Week, now);
        Assert.Equal((5, 5, losses), (stats.Wins, stats.Losses, stats.WinsVsLosses.Single(s => s.Key == "double_commits").LossGames));
        Assert.Equal(found ? "double_commits" : null, stats.BiggestGap?.Key);
    }
}
