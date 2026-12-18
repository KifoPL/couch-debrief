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

    public string ThisText => Baseline.Format(this, This);
    public string UsualText => Usual is { } u ? Baseline.Format(this, u) : "–";
}

/// <summary>A game against your usual win (if it was a win) or your usual loss (if it was a loss).</summary>
public sealed record GameVsUsual(bool Win, int UsualCount, IReadOnlyList<StatVsUsual> Stats)
{
    /// <summary>No earlier game with this result: this one sets the bar.</summary>
    public bool FirstOfKind => UsualCount == 0;

    /// <summary>The stat furthest from usual, either way, when one is far enough to mention.</summary>
    public StatVsUsual? Standout => Stats.Where(s => s.Gap is { } g && Math.Abs(g) >= Baseline.Notable).MaxBy(s => Math.Abs(s.Gap!.Value));

    public string Kind => Win ? "win" : "loss";
    /// <summary>"3v3 " or "1v1 " so a first game in a new mode says which; empty for 2v2, which reads as before.</summary>
    public string Mode { get; init; } = "";
}

/// <summary>Tonight's wins against your usual win and tonight's losses against your usual loss.</summary>
public sealed record SessionVsUsual(int Wins, int Losses, TimeSpan Played, GameVsUsual? InWins, GameVsUsual? InLosses)
{
    public int Games => Wins + Losses;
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
        ("dc_behind", "Double commits while behind", true, false),
        ("missed_shots", "Missed shots", true, false),
        ("pct_zero_boost", "Time on zero boost", true, true),
    ];

    /// <summary>Gaps smaller than this (15% of the bigger value) count as "about usual".</summary>
    public const double Notable = 0.15;

    /// <summary>
    /// <paramref name="game"/> against the games in <paramref name="history"/> with the same result, the game itself left out.
    /// </summary>
    public static GameVsUsual Compare(RocketLeagueMetrics game, IReadOnlyList<RocketLeagueMetrics> history) =>
        Average([game], game.Result == "W", history.Where(h => h.File != game.File && SameMode(h, game)).ToList());

    /// <summary>A 3v3 game is only ever measured against 3v3 games, a 1v1 against 1v1.</summary>
    static bool SameMode(RocketLeagueMetrics a, RocketLeagueMetrics b) => (a.TeamSize ?? 2) == (b.TeamSize ?? 2);

    /// <summary>The session's games against everything saved before it.</summary>
    public static SessionVsUsual Session(IReadOnlyList<RocketLeagueMetrics> tonight, IReadOnlyList<RocketLeagueMetrics> history, TimeSpan played)
    {
        var files = tonight.Select(g => g.File).ToHashSet();
        // The stats compare tonight's main mode (most games); the record counts every game.
        var mode = ReplaySet.Modes(tonight).FirstOrDefault(2);
        var main = tonight.Where(g => (g.TeamSize ?? 2) == mode).ToList();
        var before = history.Where(h => !files.Contains(h.File) && (h.TeamSize ?? 2) == mode).ToList();
        var wins = main.Where(g => g.Result == "W").ToList();
        var losses = main.Where(g => g.Result != "W").ToList();
        return new(tonight.Count(g => g.Result == "W"), tonight.Count(g => g.Result != "W"), played,
            wins.Count > 0 ? Average(wins, true, before) : null,
            losses.Count > 0 ? Average(losses, false, before) : null);
    }

    static GameVsUsual Average(IReadOnlyList<RocketLeagueMetrics> games, bool win, IReadOnlyList<RocketLeagueMetrics> before)
    {
        var same = before.Where(h => (h.Result == "W") == win).ToList();
        static double Avg(IEnumerable<RocketLeagueMetrics> sel, string key) =>
            sel.Select(g => g.Players.TryGetValue(g.Me, out var m) ? m.GetValueOrDefault(key) : 0).DefaultIfEmpty(0).Average();
        var teammates = games.Count == 0 || ReplaySet.HasTeammates(games[0].TeamSize);
        return new(win, same.Count, [.. Stats.Where(s => teammates || !ReplaySet.TeammateKeys.Contains(s.Key)).Select(s =>
            new StatVsUsual(s.Key, s.Label, Avg(games, s.Key), same.Count > 0 ? Avg(same, s.Key) : null, s.LowerIsBetter, s.Percent))])
        { Mode = games.Count > 0 && games[0].TeamSize is 1 or 3 ? ReplaySet.ModeName(games[0].TeamSize) + " " : "" };
    }

    /// <summary>Numbers in English sentences: "2.4" on every machine, as CoachLine writes them.</summary>
    public static string Format(StatVsUsual s, double v) => s.Percent
        ? v.ToString("0", CultureInfo.InvariantCulture) + "%"
        : Math.Abs(v - Math.Round(v)) < 0.05 ? Math.Round(v).ToString("0", CultureInfo.InvariantCulture) : v.ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>The one-line verdict for a game: which stat stood out against your usual win or loss, with both numbers.</summary>
    public static string Verdict(GameVsUsual vs)
    {
        if (vs.FirstOfKind) return $"Your first {vs.Mode}{vs.Kind} on record. It sets the bar.";
        if (vs.Standout is not { } s) return $"About your usual {vs.Mode}{vs.Kind}. Nothing stands out.";
        return $"{(s.Better ? "Better" : "Worse")} than your usual {vs.Mode}{vs.Kind}: {s.Label.ToLowerInvariant()} {s.ThisText}, you average {s.UsualText}.";
    }
}
