using System.Globalization;
using CouchDebrief.Core;

namespace CouchDebrief.RocketLeague;

/// <summary>
/// The one or two lines the coach opens the dashboard with. Rule based and local, so it works without an AI key;
/// the first rule that fits wins. Voice: dry and teasing, never mean, every line points at one thing to do.
/// </summary>
public static class CoachLine
{
    public static readonly TimeSpan LongSession = TimeSpan.FromHours(3);
    public static readonly TimeSpan RecentlyStopped = TimeSpan.FromMinutes(45);
    public static readonly TimeSpan LongBreak = TimeSpan.FromDays(3);

    /// <param name="games">All known games, oldest first.</param>
    /// <param name="sessions">Merged play sessions (see <see cref="Dashboard.Sessions"/>), any order.</param>
    /// <param name="stats">The dashboard's current period, for the stat-backed default line.</param>
    public static string For(IReadOnlyList<RocketLeagueMetrics> games, IReadOnlyList<PlaySession> sessions,
        DashboardStats stats, bool gameRunning, DateTime now)
    {
        var last = sessions.OrderBy(s => s.End).LastOrDefault();
        var hasLast = sessions.Count > 0;

        if (!hasLast && games.Count == 0)
            return gameRunning
                ? "I'm watching. Save a replay after your next match and I'll have opinions."
                : "I haven't seen you play yet. Start the game and save a few replays, then we talk.";

        if (gameRunning && hasLast && now - last.End < TimeSpan.FromMinutes(10) && now - last.Start >= LongSession)
            return $"{Duration(now - last.Start)} straight. Your decisions don't get sharper after hour three. Stand up, drink some water, then queue.";

        if (!gameRunning && hasLast && now - last.End < RecentlyStopped && last.Length >= LongSession)
            return $"{Duration(last.Length)} of Rocket League, finished {Ago(now - last.End)}. That's the day done, bro. Go touch some grass.";

        if (LossStreak(games, now) is var streak and >= 3)
            return $"{Words(streak)} losses in a row. Queueing tilted is how it becomes {Words(streak + 1).ToLowerInvariant()}. Take five, then one more.";

        if (!gameRunning && hasLast && now - last.End >= LongBreak)
            return $"{(int)(now - last.End).TotalDays} days off. Ten minutes of free play or a training pack before ranked, or your first games pay for it.";

        if (games.Count < 5)
            return $"Only {games.Count} {(games.Count == 1 ? "game" : "games")} in. Save a few more and I'll start judging properly.";

        if (stats.BiggestGap is { } gap)
            return $"In losses you average {Value(gap, gap.Losses)} {gap.Label.ToLowerInvariant()}, in wins {Value(gap, gap.Wins)}. {Fix(gap.Key)}";

        if (gameRunning && hasLast && now.Date == last.Start.Date && now - last.Start < TimeSpan.FromMinutes(15))
            return "Fresh session. Warm up for five minutes before your first ranked game.";

        return stats.WinRatePct is { } wr
            ? $"{wr:0}% wins over {stats.Games} games. Nothing on fire, so pick one thing per game and own it."
            : "Nothing new to roast. Go play.";
    }

    /// <summary>Losses at the end of the latest run of games played within an hour of each other, if that run ended in the last few hours.</summary>
    static int LossStreak(IReadOnlyList<RocketLeagueMetrics> games, DateTime now)
    {
        var dated = games.Select(g => (g.Result, At: Dashboard.PlayedAt(g))).Where(x => x.At is not null).OrderBy(x => x.At).ToList();
        if (dated.Count == 0 || now - dated[^1].At!.Value > TimeSpan.FromHours(3)) return 0;
        var n = 0;
        for (var i = dated.Count - 1; i >= 0 && dated[i].Result == "L"; i--)
        {
            if (i < dated.Count - 1 && dated[i + 1].At!.Value - dated[i].At!.Value > TimeSpan.FromHours(1)) break;
            n++;
        }
        return n;
    }

    static string Fix(string key) => key switch
    {
        "goals" or "shots" => "You stop shooting when it goes wrong. Take the open shot instead of the safe pass.",
        "missed_shots" => "Fewer hopeful shots from distance; take the touch to set it up first.",
        "saves" => "When you're losing you're out of position for saves. Rotate back post, not ball side.",
        "double_commits" => "Call it early, out loud: mine or yours.",
        "dc_behind" => "Going behind makes you both chase. Down a goal, the second man waits.",
        "pct_zero_boost" => "You run dry when it goes wrong. Grab small pads on the way back.",
        _ => "Watch that one next game.",
    };

    static string Value(WinLossStat s, double v) => s.Percent ? $"{v:0}% of the time on" : v.ToString("0.0", CultureInfo.InvariantCulture);

    static string Ago(TimeSpan t) => t.TotalMinutes < 1.5 ? "a minute ago" : $"{(int)t.TotalMinutes} minutes ago";

    public static string Duration(TimeSpan t) => t.Minutes == 0
        ? $"{(int)t.TotalHours} {Plural((int)t.TotalHours, "hour")}"
        : $"{(int)t.TotalHours} {Plural((int)t.TotalHours, "hour")} {t.Minutes} min";

    static string Plural(int n, string word) => n == 1 ? word : word + "s";

    static string Words(int n) => n switch
    {
        3 => "Three", 4 => "Four", 5 => "Five", 6 => "Six", 7 => "Seven", 8 => "Eight", 9 => "Nine", 10 => "Ten",
        _ => n.ToString(CultureInfo.InvariantCulture),
    };
}
