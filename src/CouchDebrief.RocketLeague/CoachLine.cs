using System.Globalization;
using CouchDebrief.Core;

namespace CouchDebrief.RocketLeague;

/// <summary>John's face while he says the line; each maps to one pose in the expression art.</summary>
public enum CoachMood { Smug, Unimpressed, Watching, Proud, Asleep, Shocked }

public sealed record CoachSays(string Text, CoachMood Mood);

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
    /// <param name="mode">The shown mode ("1v1") when the player has more than one; null keeps the lines mode-free.</param>
    /// <param name="goal">The end of the default line while a 15-game goal is on the dashboard, so it never points at another stat.</param>
    public static CoachSays For(IReadOnlyList<RocketLeagueMetrics> games, IReadOnlyList<PlaySession> sessions,
        DashboardStats stats, bool gameRunning, DateTime now, string? mode = null, string? goal = null)
    {
        var last = sessions.OrderBy(s => s.End).LastOrDefault();
        var hasLast = sessions.Count > 0;
        var dated = Dated(games);

        if (!hasLast && games.Count == 0)
            return gameRunning
                ? new("I'm watching. Save a replay after your next match and I'll have opinions.", CoachMood.Watching)
                : new("I haven't seen you play yet. Play a few games and save the replays, and I'll tell you what I see.", CoachMood.Asleep);

        if (gameRunning && hasLast && now - last.End < TimeSpan.FromMinutes(10) && now - last.Start >= LongSession)
            return new($"That's {Duration(now - last.Start)} straight, and we're past hour three. Get up and grab some water before you queue again.",
                CoachMood.Asleep);

        if (!gameRunning && hasLast && now - last.End < RecentlyStopped && last.Length >= LongSession)
            return new($"{Duration(last.Length)} of Rocket League, and you finished {Ago(now - last.End)}. That's plenty for one day, so go touch some grass.",
                CoachMood.Asleep);

        if (dated.Count > 0 && now - dated[^1].At < RecentlyStopped && dated[^1].Game.Result == "L" && Dashboard.MateLeft(dated[^1].Game))
            return new($"Your teammate bailed on that one, {Ago(now - dated[^1].At)}, so I'm not holding that loss against you. "
                       + $"It's happened in {stats.LossesMateLeft} of your {stats.Losses} losses this period.", CoachMood.Shocked);

        if (Streak(dated, now, "L") is var losses and >= 3)
            return new($"{Words(losses)} losses in a row. If you're tilted, queueing again is how it gets to {Words(losses + 1).ToLowerInvariant()}, so take five minutes first.",
                CoachMood.Unimpressed);

        if (Streak(dated, now, "W") is var wins and >= 3)
            return new($"{Words(wins)} wins in a row. Whatever you're doing, keep doing it.", CoachMood.Proud);

        if (!gameRunning && hasLast && now - last.End >= LongBreak)
            return new($"You've had {(int)(now - last.End).TotalDays} days off. Do ten minutes of free play before ranked so you've shaken the rust off by your first game.",
                CoachMood.Asleep);

        if (games.Count < 5)
            return new(mode is null
                ? $"Only {games.Count} {(games.Count == 1 ? "game" : "games")} in. Save a few more and I'll start judging properly."
                : $"Only {Count(games.Count)} {mode} {(games.Count == 1 ? "game" : "games")} in. Save a few more and I'll start judging your {mode} properly.",
                gameRunning ? CoachMood.Watching : CoachMood.Smug);

        if (gameRunning && hasLast && now.Date == last.Start.Date && now - last.Start < TimeSpan.FromMinutes(15))
            return new(stats.WinRatePct is { } fresh
                ? $"Fresh session. You're winning {fresh:0}% of your games this period, so warm up with five minutes of free play before the first one."
                : "Fresh session. Warm up with five minutes of free play before your first game.", CoachMood.Watching);

        if (stats.BiggestGap is { } gap)
            return new($"{stats.WinRatePct:0}% wins over {stats.Games} games, and {goal ?? "one stat sets your losses apart from your wins. It's on the dashboard."}",
                gap.LossGap >= 0.4 ? CoachMood.Unimpressed : CoachMood.Smug);

        return stats.WinRatePct is { } wr
            ? new($"{wr:0}% wins over {stats.Games} games, and {goal ?? "nothing stands out as a problem. Pick one thing to work on each game."}",
                gameRunning ? CoachMood.Watching : CoachMood.Smug)
            : new("I've got nothing new for this period. Play a few games and I'll have a look.", gameRunning ? CoachMood.Watching : CoachMood.Smug);
    }

    /// <summary>
    /// The one thing to fix next game: the behaviour stat where losses look worst, with both numbers and the fix.
    /// Null when there aren't enough wins and losses to say.
    /// </summary>
    public static string? NextGame(DashboardStats stats) => stats.BiggestGap is { } gap
        ? $"{gap.Label}: {Value(gap, gap.Losses!.Value)} {(gap.Percent ? "in losses" : "a game in losses")}, {Value(gap, gap.Wins!.Value)} in wins. {Fix(gap.Key)}"
        : null;

    static List<(RocketLeagueMetrics Game, DateTime At)> Dated(IReadOnlyList<RocketLeagueMetrics> games) =>
        [.. games.Select(g => (g, At: Dashboard.PlayedAt(g))).Where(x => x.At is not null).Select(x => (x.g, x.At!.Value)).OrderBy(x => x.Item2)];

    /// <summary>Games with this result at the end of the latest run played within an hour of each other, if that run ended in the last few hours.</summary>
    static int Streak(List<(RocketLeagueMetrics Game, DateTime At)> dated, DateTime now, string result)
    {
        if (dated.Count == 0 || now - dated[^1].At > TimeSpan.FromHours(3)) return 0;
        var n = 0;
        for (var i = dated.Count - 1; i >= 0 && dated[i].Game.Result == result; i--)
        {
            if (i < dated.Count - 1 && dated[i + 1].At - dated[i].At > TimeSpan.FromHours(1)) break;
            n++;
        }
        return n;
    }

    public static string Fix(string key) => key switch
    {
        "missed_shots" => "Pick a corner before you shoot.",
        "double_commits" => "Call it before you go, so only one of you goes for the ball.",
        "dc_behind" => "When you're behind and your teammate's already going, wait for the next ball.",
        "pct_zero_boost" => "Pick up the small pads on your way back so you don't run out.",
        _ => "Watch that one next game.",
    };

    static string Value(WinLossStat s, double v) => s.Percent ? $"{v:0}%" : v.ToString("0.0", CultureInfo.InvariantCulture);

    static string Ago(TimeSpan t) => t.TotalMinutes < 1.5 ? "a minute ago" : $"{(int)t.TotalMinutes} minutes ago";

    public static string Duration(TimeSpan t) => t.Minutes == 0
        ? $"{(int)t.TotalHours} {Plural((int)t.TotalHours, "hour")}"
        : $"{(int)t.TotalHours} {Plural((int)t.TotalHours, "hour")} {t.Minutes} min";

    static string Plural(int n, string word) => n == 1 ? word : word + "s";

    /// <summary>A small count spelled out, so "1 1v1 game" reads "one 1v1 game".</summary>
    static string Count(int n) => n switch { 0 => "no", 1 => "one", 2 => "two", _ => Words(n).ToLowerInvariant() };

    static string Words(int n) => n switch
    {
        3 => "Three", 4 => "Four", 5 => "Five", 6 => "Six", 7 => "Seven", 8 => "Eight", 9 => "Nine", 10 => "Ten",
        _ => n.ToString(CultureInfo.InvariantCulture),
    };
}
