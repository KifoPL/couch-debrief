using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>Made-up but plausible 2v2 games for dashboard tests and screenshots.</summary>
static class DashboardFixture
{
    public static RocketLeagueMetrics Game(DateTime playedAt, bool win, double dc = 3, double missed = 1, double goals = 1,
        double shots = 2, double saves = 1, double mateMinutes = 5, int length = 300) => new()
    {
        File = $"{playedAt:yyyyMMddHHmmss}{(win ? "W" : "L")}.replay", Date = playedAt.ToString("yyyy-MM-dd HH-mm-ss"),
        Map = "Stadium_P", Me = "me", Result = win ? "W" : "L", Score = win ? "3-1" : "1-3", LengthSeconds = length,
        TeamSize = 2, MyTeam = 0, Conceded = [],
        Players = new Dictionary<string, IReadOnlyDictionary<string, double>>
        {
            ["me"] = new Dictionary<string, double>
            {
                ["team"] = 0, ["minutes"] = 5, ["goals"] = goals, ["shots"] = shots, ["saves"] = saves, ["assists"] = 0.5,
                ["shot_attempts"] = shots + missed, ["missed_shots"] = missed, ["double_commits"] = dc, ["dc_behind"] = dc / 2,
                ["pct_zero_boost"] = win ? 9 : 13,
            },
            ["mate"] = new Dictionary<string, double> { ["team"] = 0, ["minutes"] = mateMinutes },
            [$"opp-{playedAt:MMddHHmm}a"] = new Dictionary<string, double> { ["team"] = 1, ["minutes"] = 5 },
            [$"opp-{playedAt:MMddHHmm}b"] = new Dictionary<string, double> { ["team"] = 1, ["minutes"] = 5 },
        },
    };

    /// <summary>18 games over the last two weeks: wins with fewer double commits, two losses where the mate left.</summary>
    public static GameHistory History(DateTime now)
    {
        var h = GameHistory.InMemory();
        for (var i = 0; i < 18; i++)
        {
            var win = i % 5 is 0 or 2 or 3;
            var at = now.AddDays(-(i / 3) * 2).AddHours(-1 - (i % 3) * 0.15);
            h.Add(Game(at, win, dc: win ? 3 + i % 2 : 5 + i % 3, missed: win ? 1 : 2, goals: win ? 1.5 : 0.5, shots: win ? 2.5 : 1.5,
                mateMinutes: !win && i is 4 or 11 ? 1.2 : 5), at.ToUniversalTime());
        }
        return h;
    }

    /// <summary><see cref="History"/> plus 10 older games 32 to 50 days back (4W 6L, more double commits), so "30 days" has something to compare with.</summary>
    public static GameHistory HistoryWithPast(DateTime now)
    {
        var h = History(now);
        for (var i = 0; i < 10; i++)
        {
            var win = i % 5 is 0 or 3;
            var at = now.AddDays(-32 - i * 2).AddHours(-2);
            h.Add(Game(at, win, dc: win ? 4 : 6, missed: 2, goals: win ? 1.2 : 0.4, shots: win ? 2 : 1.2, saves: 1.2), at.ToUniversalTime());
        }
        return h;
    }
}
