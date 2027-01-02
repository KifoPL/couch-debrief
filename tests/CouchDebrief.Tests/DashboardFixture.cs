using CouchDebrief.App.ViewModels;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>Made-up but plausible games (2v2 unless asked) for dashboard tests and screenshots.</summary>
static class DashboardFixture
{
    /// <summary>When Rocket League started, one time for each start in turn; after the last one, the moment the app sees it, as when Windows does not say.</summary>
    public static Func<DateTime?> Started(params DateTime[] starts)
    {
        var next = 0;
        return () => next < starts.Length ? starts[next++] : null;
    }

    /// <summary>Opens every earlier session in the conversation.</summary>
    public static void OpenPiles(this MainViewModel vm)
    {
        if (vm.Talk.OfType<TalkOlder>().SingleOrDefault() is { Open: false }) vm.ToggleOlderCommand.Execute(null);
        foreach (var pile in vm.Talk.OfType<TalkSession>().Where(s => s.Piled).ToList()) vm.ToggleSessionCommand.Execute(pile);
    }

    /// <param name="teamSize">2 by default; a 1v1 game has no teammate (and so no teammate stats), a 3v3 game two.</param>
    public static RocketLeagueMetrics Game(DateTime playedAt, bool win, double dc = 3, double missed = 1, double goals = 1,
        double shots = 2, double saves = 1, double mateMinutes = 5, int length = 300, int teamSize = 2,
        double mateMissed = 0, double mateShots = 0, double mateIdle = 0)
    {
        var me = new Dictionary<string, double>
        {
            ["team"] = 0, ["minutes"] = 5, ["goals"] = goals, ["shots"] = shots, ["saves"] = saves, ["assists"] = 0.5,
            ["shot_attempts"] = shots + missed, ["missed_shots"] = missed, ["double_commits"] = dc, ["dc_behind"] = dc / 2,
            ["pct_zero_boost"] = win ? 9 : 13,
        };
        if (teamSize == 1) { me["double_commits"] = 0; me["dc_behind"] = 0; me["assists"] = 0; } // what the analyzer gives a solo player
        var players = new Dictionary<string, IReadOnlyDictionary<string, double>> { ["me"] = me };
        for (var i = 1; i < teamSize; i++) players[i == 1 ? "mate" : $"mate{i}"] = new Dictionary<string, double> { ["team"] = 0, ["minutes"] = mateMinutes };
        if (teamSize > 1)
        {
            // the last teammate, so 3v3 also shows that any one of them is enough
            var mate = (Dictionary<string, double>)players[teamSize == 2 ? "mate" : "mate2"];
            if (mateMissed > 0) mate["missed_shots"] = mateMissed;
            if (mateShots > 0) mate["shots"] = mateShots;
            if (mateIdle > 0) mate["idle_seconds"] = mateIdle;
        }
        for (var i = 0; i < teamSize; i++) players[$"opp-{playedAt:MMddHHmm}{(char)('a' + i)}"] = new Dictionary<string, double> { ["team"] = 1, ["minutes"] = 5 };
        return new()
        {
            File = $"{playedAt:yyyyMMddHHmmss}{(teamSize == 2 ? "" : teamSize)}{(win ? "W" : "L")}.replay", Date = playedAt.ToString("yyyy-MM-dd HH-mm-ss"),
            Map = "Stadium_P", Me = "me", Result = win ? "W" : "L", Score = win ? "3-1" : "1-3", LengthSeconds = length,
            TeamSize = teamSize, MyTeam = 0, Conceded = [], Overtime = false, Counting = RocketLeagueMetrics.CurrentCounting, Players = players,
        };
    }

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

    /// <summary>
    /// <see cref="History"/> (18 2v2 games) plus 9 3v3 games (more double commits) and 7 1v1 games (more shots), spread
    /// over the same weeks and all older than the newest 2v2 game.
    /// </summary>
    public static GameHistory MixedHistory(DateTime now)
    {
        var h = History(now);
        for (var i = 0; i < 9; i++)
        {
            var win = i % 9 is 0 or 2 or 5 or 7 or 8;
            var at = now.AddDays(-2 - i * 3).AddHours(-3);
            h.Add(Game(at, win, dc: win ? 5 : 8 + i % 2, missed: win ? 1 : 2, goals: win ? 1.2 : 0.4, shots: win ? 2 : 1, teamSize: 3), at.ToUniversalTime());
        }
        for (var i = 0; i < 7; i++)
        {
            var win = i % 7 is 1 or 3 or 6;
            var at = now.AddDays(-3 - i * 2).AddHours(-5);
            h.Add(Game(at, win, missed: win ? 2 : 4, goals: win ? 4 : 1.5, shots: win ? 6 : 3, saves: win ? 3 : 1, teamSize: 1), at.ToUniversalTime());
        }
        return h;
    }
}
