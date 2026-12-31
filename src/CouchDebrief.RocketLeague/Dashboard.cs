using System.Globalization;
using CouchDebrief.Core;

namespace CouchDebrief.RocketLeague;

public enum DashboardPeriod { Week, Month, All }

/// <summary>
/// One metric per match, averaged over the wins and over the losses of a period; null when no such game has it (older games lack some).
/// Outcome stats (goals, shots, saves) follow from winning, so they never count as the thing to fix.
/// </summary>
public sealed record WinLossStat(string Key, string Label, double? Wins, double? Losses, bool LowerIsBetter, bool Percent = false, bool Outcome = false)
{
    /// <summary>How much worse losses look than wins, relative to the bigger of the two; 0 when losses are not worse or a side is unknown.</summary>
    public double LossGap
    {
        get
        {
            if (Wins is not { } wins || Losses is not { } losses) return 0;
            var worse = LowerIsBetter ? losses - wins : wins - losses;
            return worse <= 0 ? 0 : worse / Math.Max(Math.Max(wins, losses), Percent ? 5 : 0.5);
        }
    }
    /// <summary>The games each average comes from.</summary>
    public int WinGames { get; init; }
    public int LossGames { get; init; }
}

public sealed record DashboardStats
{
    public required DashboardPeriod Period { get; init; }
    public required int Games { get; init; }
    public required int Wins { get; init; }
    public required int Losses { get; init; }
    public double? WinRatePct => Games > 0 ? 100.0 * Wins / Games : null;

    /// <summary>Averages over the games that have the number; null when none does.</summary>
    public required double? GoalsPerMatch { get; init; }
    public required double? ShotsPerMatch { get; init; }
    public required double? SavesPerMatch { get; init; }
    public required double? AssistsPerMatch { get; init; }
    public required double? ShotAccuracyPct { get; init; }

    /// <summary>Average time in game per week over the period.</summary>
    public required TimeSpan PerWeek { get; init; }
    public required TimeSpan Today { get; init; }
    /// <summary>True when no process-watcher sessions fall in the period, so time comes only from saved replays.</summary>
    public required bool PlaytimeFromReplays { get; init; }

    public required IReadOnlyList<WinLossStat> WinsVsLosses { get; init; }
    /// <summary>Losses where a teammate stopped playing well before the end (left, or disconnected).</summary>
    public required int LossesMateLeft { get; init; }
    /// <summary>The behaviour stat where losses look worst against wins, when there are enough of both to say so.</summary>
    public WinLossStat? BiggestGap =>
        WinsVsLosses.Where(s => !s.Outcome && s.WinGames >= MinEach && s.LossGames >= MinEach && s.LossGap >= 0.15).MaxBy(s => s.LossGap);

    public const int MinEach = 3;

    /// <summary>Time in game on each of the last seven days, oldest first; the last entry is today.</summary>
    public required IReadOnlyList<TimeSpan> LastDays { get; init; }
    /// <summary>Results of the latest games overall (not just this period), oldest first, at most <see cref="Dashboard.RecentCount"/>.</summary>
    public required IReadOnlyList<bool> RecentWins { get; init; }
}

/// <summary>Turns game history and playtime into what the dashboard shows. Pure, so it can be tested with a fixed clock.</summary>
public static class Dashboard
{
    static readonly (string Key, string Label, bool LowerIsBetter, bool Percent, bool Outcome)[] Compared =
    [
        ("goals", "Goals", false, false, true),
        ("shots", "Shots on target", false, false, true),
        ("missed_shots", "Missed shots", true, false, false),
        ("saves", "Saves", false, false, true),
        ("double_commits", "Double commits", true, false, false),
        ("dc_behind", "Double commits while behind", true, false, false),
        ("pct_zero_boost", "Time on zero boost", true, true, false),
    ];

    public const int RecentCount = 10;
    /// <summary>Fewer games than this in the previous period and the dashboard shows no change against it.</summary>
    public const int MinPrevious = 5;

    /// <summary>A teammate tracked for less than this share of my time is taken to have left.</summary>
    public const double MateLeftShare = 0.75;

    public static DateTime? Start(DashboardPeriod period, DateTime now) => period switch
    {
        DashboardPeriod.Week => now.AddDays(-7),
        DashboardPeriod.Month => now.AddDays(-30),
        _ => null,
    };

    /// <param name="games">One mode's games; in 1v1 (no teammates) the double-commit rows are left out.</param>
    public static DashboardStats Build(IReadOnlyList<RocketLeagueMetrics> games, IReadOnlyList<PlaySession> sessions,
        DashboardPeriod period, DateTime now, IReadOnlyList<RocketLeagueMetrics>? playtimeGames = null)
    {
        var teammates = games.Count == 0 || ReplaySet.HasTeammates(games[^1].TeamSize);
        var from = Start(period, now);
        var inPeriod = games.Where(g => from is null || PlayedAt(g) is not { } t || (t >= from && t <= now)).ToList();
        var mine = inPeriod.Select(g => g.Players[g.Me]).ToList();
        var wins = inPeriod.Where(g => g.Result == "W").ToList();
        var losses = inPeriod.Where(g => g.Result == "L").ToList();

        // A game without the number is left out: it is not a 0.
        static double? Avg(IEnumerable<RocketLeagueMetrics> sel, string key) => sel.Select(g => g.Players[g.Me].TryGetValue(key, out var v) ? v : (double?)null).Average();

        static int Having(IEnumerable<RocketLeagueMetrics> sel, string key) => sel.Count(g => g.Players[g.Me].ContainsKey(key));

        var shooting = mine.Where(m => m.ContainsKey("shot_attempts") && m.ContainsKey("shots")).ToList();
        var attempts = shooting.Sum(m => m["shot_attempts"]);
        var onTarget = shooting.Sum(m => m["shots"]);

        var all = Sessions(sessions, playtimeGames ?? games); // time played is every mode
        var logged = sessions.Any(s => from is null || s.End >= from);
        var periodStart = from ?? (all.Count > 0 ? all.Min(s => s.Start) : now);
        var weeks = Math.Max(1, (now - periodStart).TotalDays / 7);

        return new()
        {
            Period = period,
            Games = inPeriod.Count, Wins = wins.Count, Losses = losses.Count,
            GoalsPerMatch = Avg(inPeriod, "goals"), ShotsPerMatch = Avg(inPeriod, "shots"),
            SavesPerMatch = Avg(inPeriod, "saves"), AssistsPerMatch = Avg(inPeriod, "assists"),
            ShotAccuracyPct = attempts > 0 ? 100 * onTarget / attempts : null,
            PerWeek = TimeSpan.FromTicks((long)(Overlap(all, periodStart, now).Ticks / weeks)),
            Today = Overlap(all, now.Date, now),
            PlaytimeFromReplays = !logged,
            WinsVsLosses = [.. Compared.Where(c => teammates || !ReplaySet.TeammateKeys.Contains(c.Key)).Select(c => new WinLossStat(c.Key, c.Label, Avg(wins, c.Key), Avg(losses, c.Key), c.LowerIsBetter, c.Percent, c.Outcome) { WinGames = Having(wins, c.Key), LossGames = Having(losses, c.Key) })],
            LossesMateLeft = losses.Count(MateLeft),
            LastDays = [.. Enumerable.Range(0, 7).Select(i => now.Date.AddDays(i - 6)).Select(d => Overlap(all, d, d.AddDays(1) < now ? d.AddDays(1) : now))],
            RecentWins = [.. games.Select(g => (g, At: PlayedAt(g))).Where(x => x.At is not null && x.At <= now).OrderBy(x => x.At)
                .TakeLast(RecentCount).Select(x => x.g.Result == "W")],
        };
    }

    /// <summary>
    /// The same period length just before this one (the 7 or 30 days before), for showing change.
    /// Null for all time, or when too few dated games fall in it to compare against.
    /// </summary>
    public static DashboardStats? Previous(IReadOnlyList<RocketLeagueMetrics> games, IReadOnlyList<PlaySession> sessions,
        DashboardPeriod period, DateTime now)
    {
        if (Start(period, now) is not { } from) return null;
        var dated = games.Where(g => PlayedAt(g) is not null).ToList();
        var prev = Build(dated, sessions, period, from);
        return prev.Games >= MinPrevious ? prev : null;
    }

    /// <summary>When the match was played (the replay header date, local time), or null if it can't be read.</summary>
    public static DateTime? PlayedAt(ReplayMetrics g) =>
        DateTime.TryParseExact(g.Date, "yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var t) ? t : null;

    public static bool MateLeft(RocketLeagueMetrics g)
    {
        if (!g.Players.TryGetValue(g.Me, out var me)) return false;
        var team = me.GetValueOrDefault("team");
        var myMinutes = me.GetValueOrDefault("minutes");
        return myMinutes > 0.5 && g.Players.Any(p => p.Key != g.Me && p.Value.GetValueOrDefault("team") == team
                                                    && p.Value.GetValueOrDefault("minutes") < MateLeftShare * myMinutes);
    }

    /// <summary>
    /// Watcher sessions, plus sessions rebuilt from saved replays for times the watcher did not see
    /// (before the app was installed, or while it was closed). Replays saved less than 30 minutes apart
    /// count as one session, from the first match's start to the last match's end.
    /// </summary>
    public static IReadOnlyList<PlaySession> Sessions(IReadOnlyList<PlaySession> logged, IReadOnlyList<RocketLeagueMetrics> games)
    {
        var fromReplays = new List<PlaySession>();
        foreach (var (g, end) in games.Select(g => (g, PlayedAt(g))).Where(x => x.Item2 is not null).OrderBy(x => x.Item2))
        {
            var start = end!.Value.AddSeconds(-g.LengthSeconds);
            if (fromReplays.Count > 0 && start - fromReplays[^1].End < TimeSpan.FromMinutes(30))
                fromReplays[^1] = fromReplays[^1] with { End = end.Value };
            else
                fromReplays.Add(new(start, end.Value));
        }
        return [.. logged.Concat(fromReplays.Where(r => !logged.Any(l => l.Start < r.End && r.Start < l.End))).OrderBy(s => s.Start)];
    }

    static TimeSpan Overlap(IEnumerable<PlaySession> sessions, DateTime from, DateTime to) =>
        TimeSpan.FromTicks(sessions.Sum(s =>
        {
            var a = s.Start > from ? s.Start : from;
            var b = s.End < to ? s.End : to;
            return b > a ? (b - a).Ticks : 0;
        }));
}
