using System.Globalization;

namespace CouchDebrief.RocketLeague;

/// <summary>One behaviour stat of a game (or a session's average) against your usual in games with the same result.</summary>
public sealed record StatVsUsual(string Key, string Label, double This, double? Usual, bool LowerIsBetter, bool Percent)
{
    /// <summary>How much better than usual, relative to the bigger of the two; negative is worse, null without a usual.</summary>
    public double? Gap => Usual is { } u
        ? (LowerIsBetter ? u - This : This - u) / Math.Max(Math.Max(Math.Abs(u), Math.Abs(This)), Percent ? 5 : 0.5)
        : null;

    public bool Better => Gap >= Baseline.Notable;
    public bool Worse => Gap <= -Baseline.Notable;

    /// <summary>
    /// Better by enough to be praised for: a count needs one whole time fewer than usual (0 against a usual 0.2 is no news) or every shot
    /// on target. Double commits while behind never are: they are 0 whenever the team hardly trailed.
    /// </summary>
    public bool Praise => Better && Key != Baseline.WhileBehind
        && (Percent || PerfectShots > 0 || Math.Round(Usual!.Value - This, 6) >= 1); // rounded: averages one apart can differ by 0.9999999
    /// <summary>On missed shots: how many shots were taken when every one was on target, from <see cref="Baseline.MinPerfectShots"/> a game; else 0.</summary>
    public int PerfectShots { get; init; }
    /// <summary>How many games the usual comes from, when some of them lack the stat; null when all have it.</summary>
    public int? UsualGames { get; init; }
    /// <summary>The stat with its numbers, to end a sentence with.</summary>
    public string Fact => Praise && PerfectShots > 0 ? $"{PerfectShots} of {PerfectShots} shots on target" : $"{Label.ToLowerInvariant()} {ThisText}, you average {UsualText}";

    public string ThisText => Baseline.Format(this, This);
    public string UsualText => Usual is { } u ? Baseline.Format(this, u) : "–";
}

/// <summary>Something unusual about how the team lined up in a game, against games with the same result. Never a verdict: only something the coach may bring up.</summary>
public sealed record TeamNote(string Key, double This, double Usual);

/// <summary>A game against your usual win (if it was a win) or your usual loss (if it was a loss).</summary>
public sealed record GameVsUsual(bool Win, int UsualCount, IReadOnlyList<StatVsUsual> Stats)
{
    /// <summary>No earlier game with this result: this one sets the bar.</summary>
    public bool FirstOfKind => UsualCount == 0;

    /// <summary>The stat furthest from usual, either way, when one is good enough to praise or worse than usual.</summary>
    public StatVsUsual? Standout => Stats.Where(s => s.Praise || s.Worse).MaxBy(s => Math.Abs(s.Gap!.Value));

    public string Kind => Win ? "win" : "loss";
    /// <summary>"3v3 " or "1v1 " so a first game in a new mode says which; empty for 2v2, which reads as before.</summary>
    public string Mode { get; init; } = "";
    /// <summary>The team's spacing or rotation, only when it was far from usual; null in most games.</summary>
    public TeamNote? Team { get; init; }
}

/// <summary>One stat of the session's wins or of its losses.</summary>
public sealed record SessionStat(bool Win, StatVsUsual Stat);

/// <summary>
/// Tonight's wins against your usual win and tonight's losses against your usual loss. Losses that came down to a teammate count
/// in the record, never in <paramref name="InLosses"/>.
/// </summary>
public sealed record SessionVsUsual(int Wins, int Losses, TimeSpan Played, GameVsUsual? InWins, GameVsUsual? InLosses)
{
    public int Games => Wins + Losses;
    /// <summary>The one stat to work on, from the games' own calls; null when nothing needs fixing.</summary>
    public SessionStat? Fix { get; init; }
    /// <summary>Losses that came down to a teammate.</summary>
    public int TeammateLosses { get; init; }
    /// <summary>The stat to praise: the one furthest on the good side of usual.</summary>
    public SessionStat? WentWell => Stats.Where(s => s.Stat.Praise).MaxBy(s => s.Stat.Gap);
    public IEnumerable<SessionStat> Stats => new[] { InWins, InLosses }.OfType<GameVsUsual>().SelectMany(g => g.Stats.Select(s => new SessionStat(g.Win, s)));
}

/// <summary>
/// Your own baseline: every game you have saved, split into wins and losses, so a game is only ever measured against
/// games with the same result (a loss against your losses, a win against your wins). Pure, so tests use fixed data.
/// </summary>
public static class Baseline
{
    /// <summary>The behaviour stats; goals, shots and saves follow from winning, so they say nothing about what to change.</summary>
    public static readonly (string Key, string Label, bool LowerIsBetter, bool Percent)[] Stats =
    [
        ("double_commits", "Double commits", true, false),
        (WhileBehind, "Double commits while behind", true, false),
        ("missed_shots", "Missed shots", true, false),
        ("pct_zero_boost", "Time on zero boost", true, true),
    ];

    /// <summary>Gaps smaller than this (15% of the bigger value) count as "about usual".</summary>
    public const double Notable = 0.15;
    /// <summary>The key of double commits while behind: something to fix, never to praise.</summary>
    public const string WhileBehind = "dc_behind";
    /// <summary>Car lengths to the nearest teammate, and percent of play with the whole team ahead of the ball (see ReplayAnalyzer's TeamMin).</summary>
    public const string TeamDistance = "teammate_distance_cars", TeamAhead = "pct_team_ahead";
    /// <summary>Fewer shots a game than this, all on target, is luck.</summary>
    public const int MinPerfectShots = 3;

    /// <summary>
    /// <paramref name="game"/> against the games in <paramref name="history"/> with the same result, the game itself left out.
    /// </summary>
    public static GameVsUsual Compare(RocketLeagueMetrics game, IReadOnlyList<RocketLeagueMetrics> history)
    {
        var before = history.Where(h => h.File != game.File && SameMode(h, game)).ToList();
        return Average([game], game.Result == "W", before) with { Team = Unusual(game, before) };
    }

    /// <summary>The stat furthest from usual when it is far: a quarter for distance; for time ahead of the ball half as much again and 10 points.</summary>
    static TeamNote? Unusual(RocketLeagueMetrics game, IReadOnlyList<RocketLeagueMetrics> before)
    {
        static double? Of(RocketLeagueMetrics g, string key) => g.Players.TryGetValue(g.Me, out var m) && m.TryGetValue(key, out var v) ? v : null;
        (TeamNote Note, double Far)? Check(string key, Func<double, double> far)
        {
            var past = before.Where(h => h.Result == game.Result).Select(h => Of(h, key)).OfType<double>().ToList(); // older games lack it: they don't count as 0
            if (Of(game, key) is not { } v || past.Count < GameCall.MinUsual) return null;
            var usual = past.Average();
            return (new(key, v, usual), Math.Abs(v - usual) / far(usual));
        }
        return new[] { Check(TeamDistance, u => u / 4), Check(TeamAhead, u => Math.Max(10, u / 2)) }
            .OfType<(TeamNote Note, double Far)>().Where(x => x.Far >= 1).OrderByDescending(x => x.Far).Select(x => x.Note).FirstOrDefault();
    }

    /// <summary>A 3v3 game is only ever measured against 3v3 games, a 1v1 against 1v1.</summary>
    static bool SameMode(RocketLeagueMetrics a, RocketLeagueMetrics b) => (a.TeamSize ?? 2) == (b.TeamSize ?? 2);

    /// <summary>
    /// The session's games against everything saved before it. <paramref name="callOf"/> gives the call already made on a game;
    /// a game without one is judged here against the games before the session.
    /// </summary>
    public static SessionVsUsual Session(IReadOnlyList<RocketLeagueMetrics> tonight, IReadOnlyList<RocketLeagueMetrics> history, TimeSpan played,
        Func<RocketLeagueMetrics, GameCall?>? callOf = null)
    {
        var files = tonight.Select(g => g.File).ToHashSet();
        // The stats compare tonight's main mode (most games); the record counts every game.
        var mode = ReplaySet.Modes(tonight).FirstOrDefault(2);
        var main = tonight.Where(g => (g.TeamSize ?? 2) == mode).ToList();
        var before = history.Where(h => !files.Contains(h.File) && (h.TeamSize ?? 2) == mode).ToList();
        var wins = main.Where(g => g.Result == "W").ToList();
        var calls = main.Select(g => (Game: g, Win: g.Result == "W", Call: callOf?.Invoke(g) ?? GameCall.For(g, Compare(g, before)))).ToList();
        var losses = calls.Where(c => !c.Win && !c.Call.OnTeammate).Select(c => c.Game).ToList();
        var s = new SessionVsUsual(tonight.Count(g => g.Result == "W"), tonight.Count(g => g.Result != "W"), played,
            wins.Count > 0 ? Average(wins, true, before) : null,
            losses.Count > 0 ? Average(losses, false, before) : null)
        { TeammateLosses = calls.Count(c => c.Call.OnTeammate) };

        // The stat most games were told to fix, unless over the whole session it went better than usual. Ties: the worse
        // average, then losses before wins, then the order of Stats (the sort keeps it).
        int Fixes(SessionStat x) => calls.Count(c => c.Win == x.Win && c.Call.Kind == CallKind.Fix && c.Call.Stat?.Key == x.Stat.Key);
        return s with
        {
            Fix = s.Stats.Where(x => !x.Stat.Better && Fixes(x) > 0)
                .OrderByDescending(Fixes).ThenBy(x => x.Stat.Gap ?? 0).ThenBy(x => x.Win).FirstOrDefault(),
        };
    }

    static GameVsUsual Average(IReadOnlyList<RocketLeagueMetrics> games, bool win, IReadOnlyList<RocketLeagueMetrics> before)
    {
        var same = before.Where(h => (h.Result == "W") == win).ToList();
        // Like with like: games whose replay is gone keep their old counting, so they step aside once enough others are counted as these are.
        if (games.Count > 0 && same.Where(h => h.Counting == games[^1].Counting).ToList() is var alike && alike.Count >= GameCall.MinUsual) same = alike;
        // A game without the stat is left out: it is not a 0.
        static List<double> Known(IEnumerable<RocketLeagueMetrics> sel, string key) =>
            [.. sel.Select(g => g.Players.TryGetValue(g.Me, out var m) && m.TryGetValue(key, out var v) ? v : (double?)null).OfType<double>()];
        var (missed, attempts) = (Known(games, "missed_shots"), Known(games, "shot_attempts"));
        var perfect = missed.Count == games.Count && attempts.Count == games.Count && missed.Sum() == 0 && attempts.Sum() >= MinPerfectShots * games.Count
            ? (int)Math.Round(attempts.Sum()) : 0;
        var teammates = games.Count == 0 || ReplaySet.HasTeammates(games[0].TeamSize);
        return new(win, same.Count, [.. Stats.Where(s => teammates || !ReplaySet.TeammateKeys.Contains(s.Key))
            .Select(s => (Stat: s, This: Known(games, s.Key), Usual: Known(same, s.Key))).Where(x => x.This.Count > 0).Select(x =>
            new StatVsUsual(x.Stat.Key, x.Stat.Label, x.This.Average(), x.Usual.Count > 0 ? x.Usual.Average() : null, x.Stat.LowerIsBetter, x.Stat.Percent)
            { PerfectShots = x.Stat.Key == "missed_shots" ? perfect : 0, UsualGames = x.Usual.Count < same.Count ? x.Usual.Count : null })])
        { Mode = games.Count > 0 && games[0].TeamSize is 1 or 3 ? ReplaySet.ModeName(games[0].TeamSize) + " " : "" };
    }

    /// <summary>Numbers in English sentences: "2.4" on every machine, as CoachLine writes them.</summary>
    public static string Format(StatVsUsual s, double v) => s.Percent
        ? v.ToString("0", CultureInfo.InvariantCulture) + "%"
        : Math.Abs(v - Math.Round(v)) < 0.05 ? Math.Round(v).ToString("0", CultureInfo.InvariantCulture) : v.ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>The one-line verdict for a game: which stat stood out against your usual win or loss, with its numbers.</summary>
    public static string Verdict(GameVsUsual vs)
    {
        if (vs.FirstOfKind) return $"Your first {vs.Mode}{vs.Kind} on record. It sets the bar.";
        if (vs.Standout is not { } s) return $"About your usual {vs.Mode}{vs.Kind}. Nothing stands out.";
        return $"{(s.Praise ? "Better" : "Worse")} than your usual {vs.Mode}{vs.Kind}: {s.Fact}.";
    }
}
