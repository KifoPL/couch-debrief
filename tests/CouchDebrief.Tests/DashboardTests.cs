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

    static string Line(IReadOnlyList<RocketLeagueMetrics> games, IReadOnlyList<PlaySession> logged, bool running, DateTime now)
    {
        var stats = Dashboard.Build(games, logged, DashboardPeriod.Month, now);
        return CoachLine.For(games, Dashboard.Sessions(logged, games), stats, running, now);
    }

    [Fact]
    public void Coach_says_take_a_break_after_a_long_session()
    {
        var line = Line(History(Now).Games(), [new(Now.AddHours(-5).AddMinutes(-2), Now.AddMinutes(-2))], false, Now);
        Assert.Contains("5 hours", line);
        Assert.Contains("2 minutes ago", line);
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
        Assert.StartsWith("Three losses in a row", Line(games, [], true, Now));
    }

    [Fact]
    public void Coach_backs_the_default_line_with_the_worst_stat()
    {
        var line = Line(History(Now).Games(), [new(Now.AddMinutes(-40), Now)], true, Now);
        Assert.StartsWith("In losses you average", line);
    }

    [Fact]
    public void Coach_without_any_games_asks_for_replays()
    {
        Assert.Contains("haven't seen you play", Line([], [], false, Now));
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
}
