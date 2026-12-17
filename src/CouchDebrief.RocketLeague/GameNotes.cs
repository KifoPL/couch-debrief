using System.Globalization;

namespace CouchDebrief.RocketLeague;

/// <summary>Short, human lines about one game for the replay list. Whiffs stay out until that metric is tuned.</summary>
public static class GameNotes
{
    public static string Headline(RocketLeagueMetrics g)
    {
        var length = TimeSpan.FromSeconds(g.LengthSeconds);
        return $"{(g.Result == "W" ? "Win" : "Loss")} {g.Score.Replace('-', '–')} · {(int)length.TotalMinutes}:{length.Seconds:00}";
    }

    public static string Details(RocketLeagueMetrics g)
    {
        if (!g.Players.TryGetValue(g.Me, out var m)) return "You weren't tracked in this one.";
        int N(string k) => m.TryGetValue(k, out var v) ? (int)Math.Round(v) : 0;
        var dc = N("double_commits");
        var strict = N("dc_strict");
        var attempts = N("shot_attempts");
        var parts = new List<string>
        {
            dc == 0 ? "no double commits" : $"{dc} double {(dc == 1 ? "commit" : "commits")}" + (strict > 0 ? $" ({strict} strict)" : ""),
            attempts == 0 ? "no shot attempts" : $"{attempts} shot {(attempts == 1 ? "attempt" : "attempts")}, {attempts - N("missed_shots")} on target",
            $"last back {N("pct_last_man").ToString(CultureInfo.InvariantCulture)}%",
        };
        return string.Join(" · ", parts);
    }
}
