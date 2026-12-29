namespace CouchDebrief.RocketLeague;

/// <summary>Mean of one metric over a set of games: the coached player (all, wins, losses) and everyone else.</summary>
public readonly record struct MetricAverage(string Key, string Label, double Me, double MeWins, double MeLosses, double Lobby);

/// <summary>Attempt = a touch in their half heading at the goal mouth; on target = what Rocket League counts as a shot.</summary>
public readonly record struct Shooting(int Attempts, int OnTarget, int Goals)
{
    public double? AccuracyPct => Attempts > 0 ? 100.0 * OnTarget / Attempts : null;
    public double? ConversionPct => OnTarget > 0 ? 100.0 * Goals / OnTarget : null;
}

public sealed record ConcededSummary(int Goals, int LastBack, int InOpponentHalf, int LowBoost, double AvgDistOwnGoal);

public sealed record ReplaySummary(int Games, int Wins, int Losses, IReadOnlyList<MetricAverage> Averages,
    Shooting ShootingAll, Shooting ShootingWins, Shooting ShootingLosses, ConcededSummary? Conceded);

/// <summary>Several replays at once: which ones count, and their averages. Port of main() in rl_analyze.py.</summary>
public static class ReplaySet
{
    /// <summary>Stats that need a teammate. They are 0 in 1v1, which reads as "perfect", so 1v1 never shows or sends them.</summary>
    public static readonly IReadOnlySet<string> TeammateKeys = new HashSet<string>
    {
        "double_commits", "dc_strict", "dcs_def", "dcs_behind", "dc_def", "dc_mid", "dc_off", "dc_ahead", "dc_tied", "dc_behind",
        "dc_kickoff", "pct_last_man", "avg_mate_dist", "pct_both_ahead",
    };

    /// <summary>"1v1", "2v2", "3v3"; a replay without a team size counts as 2v2, as before.</summary>
    public static string ModeName(int? teamSize) => $"{teamSize ?? 2}v{teamSize ?? 2}";

    public static bool HasTeammates(int? teamSize) => teamSize != 1;

    /// <summary>The modes in these games, most played first (ties: 2v2, 3v3, 1v1).</summary>
    public static IReadOnlyList<int> Modes(IEnumerable<RocketLeagueMetrics> games) =>
        [.. games.GroupBy(g => g.TeamSize ?? 2).OrderByDescending(m => m.Count()).ThenBy(m => m.Key switch { 2 => 0, 3 => 1, _ => 2 }).Select(m => m.Key)];

    public static readonly IReadOnlyList<(string Key, string Label)> Keys =
    [
        ("avg_boost", "avg boost"), ("pct_zero_boost", "% on 0 boost"), ("boost_per_min", "boost collected/min"),
        ("avg_speed", "avg speed"), ("pct_supersonic", "% supersonic"), ("pct_def_third", "% defensive third"),
        ("pct_off_third", "% offensive third"), ("pct_ahead_of_ball", "% ahead of ball"), ("pct_last_man", "% last man"),
        ("pct_both_ahead", "% both ahead of ball"), ("avg_mate_dist", "avg teammate dist"), ("pct_air", "% in air"),
        ("double_commits", "dc/game (loose)"),
        ("dc_strict", "strict dc/game"), ("dcs_def", "strict dc def third"), ("dcs_behind", "strict dc behind"),
        ("dc_def", "dc in def third"), ("dc_mid", "dc in mid third"), ("dc_off", "dc in off third"),
        ("dc_ahead", "dc while ahead"), ("dc_tied", "dc while tied"), ("dc_behind", "dc while behind"),
        ("dc_kickoff", "dc <3s after kickoff"), ("touches", "touches/game"),
        ("whiffs", "whiffs/game"), ("whiff_def", "whiffs in def third"), ("whiff_off", "whiffs in off third"),
        ("shot_attempts", "shot attempts/game"), ("missed_shots", "missed (off target)"), ("shots", "shots/game"),
        ("goals", "goals/game"), ("saves", "saves/game"), ("score", "score/game"),
    ];

    /// <summary>Analyses each replay (unreadable ones and games without <paramref name="me"/> are left out), then <see cref="Select"/>.</summary>
    public static async Task<IReadOnlyList<RocketLeagueMetrics>> AnalyzeAsync(IEnumerable<string> replayPaths, string me,
        bool allModes = false, string? since = null, int? last = null, CancellationToken ct = default)
    {
        var games = new List<(RocketLeagueMetrics, DateTime)>();
        foreach (var path in replayPaths.OrderBy(Path.GetFileName, StringComparer.Ordinal))
        {
            try
            {
                if (await ReplayAnalyzer.AnalyzeAsync(path, me, ct) is { } g) games.Add((g, File.GetLastWriteTimeUtc(path)));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // a replay rrrocket cannot read (or reads differently than expected) should not sink the whole set
            }
        }
        return Select(games, allModes, since, last);
    }

    /// <summary>
    /// Drops matches saved twice, sorts by date, keeps 2v2 unless <paramref name="allModes"/>, then applies
    /// <paramref name="since"/> (a date prefix like "2026-12-14") and <paramref name="last"/> (newest N).
    /// </summary>
    public static IReadOnlyList<RocketLeagueMetrics> Select(IEnumerable<(RocketLeagueMetrics Game, DateTime Written)> games,
        bool allModes = false, string? since = null, int? last = null, int? mode = null)
    {
        // The same match saved twice (e.g. again later from match history) has a different file name:
        // keep the copy written first. See SameMatch for what counts as the same match.
        var unique = new List<RocketLeagueMetrics>();
        foreach (var g in games.OrderBy(g => g.Written).Select(g => g.Game))
            if (!unique.Any(u => SameMatch(u, g)))
                unique.Add(g);

        var kept = unique.OrderBy(g => g.Date, StringComparer.Ordinal)
            .Where(g => g.Players.ContainsKey(g.Me))            // no tracked frames for me
            .Where(g => mode is { } m ? g.TeamSize == m : allModes || g.TeamSize == 2)
            .Where(g => since is null || string.CompareOrdinal(g.Date, since) >= 0)
            .ToList();
        return last > 0 && last < kept.Count ? kept.GetRange(kept.Count - last.Value, last.Value) : kept;
    }

    /// <summary>
    /// The same match saved twice: same players and score, recorded length within 30 s (rl_analyze.py's rule), and, unlike
    /// the script, played at the same time when both replays carry a date, so a rematch with the same score still counts.
    /// One copy may carry a UTC date instead of a local one, so a gap of exactly the local UTC offset also matches.
    /// A car seen only between a goal and the next kickoff has no row in the newer counting (<see cref="RocketLeagueMetrics.Counting"/>),
    /// so against an older one its players may be fewer, never others.
    /// </summary>
    public static bool SameMatch(RocketLeagueMetrics a, RocketLeagueMetrics b) =>
        a.Score == b.Score && Math.Abs(a.LengthSeconds - b.LengthSeconds) <= 30
        && SamePlayers(a, b)
        && SameTime(Dashboard.PlayedAt(a), Dashboard.PlayedAt(b));

    static bool SamePlayers(RocketLeagueMetrics a, RocketLeagueMetrics b)
    {
        var (older, newer) = a.Counting <= b.Counting ? (a.Players, b.Players) : (b.Players, a.Players);
        return newer.Keys.All(older.ContainsKey) && (a.Counting != b.Counting || a.Players.Count == b.Players.Count);
    }

    // Shorter than any match, so a rematch never fits; long enough for copies whose dates differ by a little.
    internal static readonly TimeSpan Slack = TimeSpan.FromMinutes(3);

    static bool SameTime(DateTime? a, DateTime? b)
    {
        if (a is not { } x || b is not { } y) return true;
        var gap = (x - y).Duration();
        var utcShift = TimeZoneInfo.Local.GetUtcOffset(x).Duration();
        return gap <= Slack || (gap - utcShift).Duration() <= Slack;
    }

    /// <summary>A stat's label in that mode: with two teammates "both ahead" is the whole team.</summary>
    public static string Label(string key, string label, int? teamSize) =>
        key == "pct_both_ahead" && teamSize == 3 ? "% whole team ahead" : label;

    public static ReplaySummary Summarize(IReadOnlyList<RocketLeagueMetrics> games)
    {
        var wins = games.Where(g => g.Result == "W").ToList();
        var losses = games.Where(g => g.Result == "L").ToList();
        static IEnumerable<IReadOnlyDictionary<string, double>> Mine(IEnumerable<RocketLeagueMetrics> sel) =>
            sel.Select(g => g.Players[g.Me]);
        static double Mean(IEnumerable<IReadOnlyDictionary<string, double>> rows, string key)
        {
            double sum = 0; var n = 0;
            foreach (var r in rows) { sum += r[key]; n++; }
            return n > 0 ? sum / n : 0;
        }
        static Shooting Shots(IEnumerable<RocketLeagueMetrics> sel)
        {
            var rows = Mine(sel).ToList();
            return new((int)rows.Sum(r => r["shot_attempts"]), (int)rows.Sum(r => r["shots"]), (int)rows.Sum(r => r["goals"]));
        }

        var size = games.Count > 0 ? games[0].TeamSize : 2; // one mode's games (see Select's mode)
        var lobby = games.SelectMany(g => g.Players.Where(p => p.Key != g.Me).Select(p => p.Value)).ToList();
        var conceded = games.SelectMany(g => g.Conceded).ToList();
        return new(games.Count, wins.Count, losses.Count,
            [.. Keys.Where(k => HasTeammates(size) || !TeammateKeys.Contains(k.Key)).Select(k => new MetricAverage(k.Key, Label(k.Key, k.Label, size),
                Mean(Mine(games), k.Key), Mean(Mine(wins), k.Key), Mean(Mine(losses), k.Key), Mean(lobby, k.Key)))],
            Shots(games), Shots(wins), Shots(losses),
            conceded.Count == 0 ? null : new(conceded.Count, conceded.Count(c => c.LastBack), conceded.Count(c => c.MyY > 0),
                conceded.Count(c => c.MyBoost < 20), conceded.Average(c => (double)c.DistOwnGoal)));
    }
}
