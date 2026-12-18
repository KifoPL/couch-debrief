using System.Globalization;

namespace CouchDebrief.RocketLeague;

/// <summary>Short, human lines about one game for the replay list. Whiffs stay out until that metric is tuned.</summary>
public static class GameNotes
{
    public static string Headline(RocketLeagueMetrics g)
    {
        var length = TimeSpan.FromSeconds(g.LengthSeconds);
        var head = $"{(g.Result == "W" ? "Win" : "Loss")} {g.Score.Replace('-', '–')} · {(int)length.TotalMinutes}:{length.Seconds:00}";
        return g.TeamSize is 1 or 3 ? $"{head} · {ReplaySet.ModeName(g.TeamSize)}" : head; // 2v2 reads as before
    }

    public static string Details(RocketLeagueMetrics g)
    {
        if (!g.Players.TryGetValue(g.Me, out var m)) return "You weren't tracked in this one.";
        int N(string k) => m.TryGetValue(k, out var v) ? (int)Math.Round(v) : 0;
        var dc = N("double_commits");
        var strict = N("dc_strict");
        var attempts = N("shot_attempts");
        if (!ReplaySet.HasTeammates(g.TeamSize))
        {
            // 1v1: no teammate to double commit with, and you are always the last one back.
            var saves = N("saves");
            return string.Join(" · ", attempts == 0 ? "no shot attempts" : $"{attempts} shot {(attempts == 1 ? "attempt" : "attempts")}, {attempts - N("missed_shots")} on target",
                saves == 0 ? "no saves" : $"{saves} {(saves == 1 ? "save" : "saves")}");
        }
        var parts = new List<string>
        {
            dc == 0 ? "no double commits" : $"{dc} double {(dc == 1 ? "commit" : "commits")}" + (strict > 0 ? $" ({strict} strict)" : ""),
            attempts == 0 ? "no shot attempts" : $"{attempts} shot {(attempts == 1 ? "attempt" : "attempts")}, {attempts - N("missed_shots")} on target",
            $"last back {N("pct_last_man").ToString(CultureInfo.InvariantCulture)}%",
        };
        return string.Join(" · ", parts);
    }
}
