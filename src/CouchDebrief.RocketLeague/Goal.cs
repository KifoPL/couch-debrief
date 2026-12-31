using System.Globalization;
using System.Text.Json.Serialization;

namespace CouchDebrief.RocketLeague;

[JsonConverter(typeof(JsonStringEnumConverter<GoalResult>))]
public enum GoalResult { Improved, NoChange, Worse }

/// <summary>A stat a goal can be about. Its value over some games is sum(<paramref name="Of"/>) / sum(<paramref name="Per"/>), or per game without one.</summary>
/// <param name="FixKey">The behaviour stat it belongs to, for the advice and the "Fix this next" row.</param>
public sealed record GoalStat(string Key, string Label, string Aim, bool LowerIsBetter, bool Percent, string FixKey, string Of, string? Per = null);

/// <summary>All a goal needs from one game, copied out of the history so a rebuilt or cleared history changes nothing.</summary>
/// <param name="Of">The stat's sum in this game, <paramref name="Per"/> what it is divided by (1 for a per-game stat).</param>
public sealed record GoalGame(string File, DateTime At, string Result, double Of, double Per);

/// <summary>One goal: a stat, a mode, when it started, and the games before it, frozen at the start.</summary>
public sealed record Goal(string Stat, int Mode, DateTime Start, IReadOnlyList<GoalGame> Baseline)
{
    /// <summary>Set while replays were still being read: <see cref="Baseline"/> is taken again, once, when they are all in.</summary>
    public bool BaselineOpen { get; init; }
    /// <summary>The counting (<see cref="RocketLeagueMetrics.Counting"/>) of all its numbers; a goal behind it is counted again when its games are, see <see cref="Goals.Recount"/>.</summary>
    public int Counting { get; init; }
    /// <summary>It got to its last game and still could not be counted again, so before and after cannot be compared: no better, no worse.</summary>
    public bool Mixed { get; init; }
    /// <summary>The games that counted so far, oldest first; never more than <see cref="Goals.Length"/>.</summary>
    public IReadOnlyList<GoalGame> Games { get; init; } = [];
    /// <summary>Decided once, at the last game.</summary>
    public GoalResult? Result { get; init; }
    /// <summary>The coach's words on the verdict: the model's, or the local line when it could not answer. Null until there are any.</summary>
    public string? Verdict { get; init; }
}

/// <summary>A stat you could pick now, with where you are and how much worse it looks in losses.</summary>
public sealed record GoalOption(GoalStat Stat, double Before, double LossGap, IReadOnlyList<GoalGame> Baseline);

/// <summary>The rules of a 15-game goal. Pure: history in, numbers and verdict out.</summary>
public static class Goals
{
    public const int Length = 15;
    /// <summary>Fewer earlier games than this and there is no "before" worth comparing with.</summary>
    public const int MinBaseline = 10;
    public const int MaxBaseline = 30;
    /// <summary>The numbers show "so far" from this many games; before that it is too early.</summary>
    public const int FirstLook = 5;
    /// <summary>Shorter than half a match (an early forfeit) says nothing about habits.</summary>
    public const int MinSeconds = 150;
    /// <summary>How often plain luck may look at least this good before the change counts as real.</summary>
    public const double Luck = 0.10;

    public static readonly IReadOnlyList<GoalStat> Stats =
    [
        new("double_commits", "Double commits", "Fewer double commits", true, false, "double_commits", "double_commits"),
        new("shot_accuracy", "Shot accuracy", "Better shot accuracy", false, true, "missed_shots", "shots", "shot_attempts"),
        new("pct_zero_boost", "Time on zero boost", "Less time on zero boost", true, true, "pct_zero_boost", "pct_zero_boost"),
    ];

    public static GoalStat Stat(string key) => Stats.First(s => s.Key == key);

    /// <summary>The behaviour stat a goal has for <paramref name="key"/>: double commits while behind are double commits.</summary>
    public static string FixKeyOf(string key) => key == Baseline.WhileBehind ? "double_commits" : key;

    /// <summary>A game a goal or its baseline may use: counted the current way, dated, at least half a match, and nobody left you short-handed.</summary>
    public static bool Counts(RocketLeagueMetrics g) => g.Counting == RocketLeagueMetrics.CurrentCounting && Dashboard.PlayedAt(g) is not null && g.LengthSeconds >= MinSeconds && !Dashboard.MateLeft(g);

    static GoalGame Game(GoalStat s, RocketLeagueMetrics g)
    {
        var me = g.Players[g.Me];
        return new(g.File, Dashboard.PlayedAt(g)!.Value, g.Result, me.GetValueOrDefault(s.Of), s.Per is null ? 1 : me.GetValueOrDefault(s.Per));
    }

    /// <summary>The stat over these games; null when there is nothing to divide by (no games, or no shot taken).</summary>
    public static double? Value(GoalStat s, IEnumerable<GoalGame> games)
    {
        double of = 0, per = 0;
        foreach (var g in games) { of += g.Of; per += g.Per; }
        return per == 0 ? null : of / per * (s.Per is null ? 1 : 100);
    }

    /// <summary>What you could work on now, the coach's pick first; empty while there is too little to compare with.</summary>
    /// <param name="history">One mode's games, oldest first.</param>
    /// <param name="fixKey">The dashboard's "Fix this next" stat, so the coach asks for the same thing.</param>
    public static IReadOnlyList<GoalOption> Options(IReadOnlyList<RocketLeagueMetrics> history, string? fixKey)
    {
        var before = history.Where(Counts).TakeLast(MaxBaseline).ToList();
        if (before.Count < MinBaseline) return [];
        var pick = fixKey is null ? null : FixKeyOf(fixKey);
        var options = new List<GoalOption>();
        foreach (var s in Stats.Where(s => ReplaySet.HasTeammates(before[^1].TeamSize) || !ReplaySet.TeammateKeys.Contains(s.Key)))
        {
            IReadOnlyList<GoalGame> games = [.. before.Select(g => Game(s, g))];
            if (Value(s, games) is not { } now || Format(s, now) == Format(s, s.LowerIsBetter ? 0 : 100)) continue; // no shots, or nothing left to gain
            var gap = Value(s, games.Where(g => g.Result == "W")) is { } wins && Value(s, games.Where(g => g.Result == "L")) is { } losses
                ? Better(s, losses, wins) : 0;
            options.Add(new(s, now, gap, games));
        }
        return [.. options.OrderByDescending(o => o.Stat.FixKey == pick).ThenByDescending(o => o.LossGap)];
    }

    /// <summary>The newest games from before the goal started.</summary>
    static IReadOnlyList<GoalGame> Earlier(GoalStat s, Goal goal, IReadOnlyList<RocketLeagueMetrics> history) =>
        [.. history.Where(g => Counts(g) && Dashboard.PlayedAt(g) <= goal.Start).TakeLast(MaxBaseline).Select(g => Game(s, g))];

    /// <summary>The goal with the games before its start as the whole history has them; never fewer than it was started with.</summary>
    public static Goal CloseBaseline(Goal goal, IReadOnlyList<RocketLeagueMetrics> history)
    {
        var s = Stat(goal.Stat);
        var before = Earlier(s, goal, history);
        return goal with { BaselineOpen = false, Baseline = before.Count >= goal.Baseline.Count && Value(s, before) is not null ? before : goal.Baseline };
    }

    /// <summary>
    /// A goal from before the counting changed, once the saved games have been read again: the same games with their new numbers on
    /// both sides, so neither looks better for it. A counted game whose replay is gone no longer counts. Null while that is not possible,
    /// and the goal keeps all it has: too few earlier games are counted again, or the history has lost some of the goal's games (a damaged file).
    /// A finished goal is never passed here: its verdict stands.
    /// </summary>
    /// <param name="holds">Whether the history has this file at all, with old numbers too.</param>
    public static Goal? Recount(Goal goal, IReadOnlyList<RocketLeagueMetrics> history, Func<string, bool> holds)
    {
        if (!goal.Baseline.Concat(goal.Games).All(g => holds(g.File))) return null;
        var s = Stat(goal.Stat);
        var before = Earlier(s, goal, history);
        if (before.Count < MinBaseline || Value(s, before) is null) return null;
        // Played fills the games in again from the history.
        return goal with { Counting = RocketLeagueMetrics.CurrentCounting, BaselineOpen = false, Baseline = before, Games = [] };
    }

    /// <summary>
    /// The goal's games so far: its mode, played after it started, the first 15 that count, whenever they were read. Games it
    /// already counted stay with the numbers they had, also when the history has lost them.
    /// </summary>
    /// <param name="history">The goal's mode, duplicates dropped.</param>
    /// <param name="holds">Whether the history has this file at all, duplicates included.</param>
    public static IReadOnlyList<GoalGame> Played(Goal goal, IReadOnlyList<RocketLeagueMetrics> history, Func<string, bool> holds)
    {
        var s = Stat(goal.Stat);
        var files = history.Select(g => g.File).ToHashSet();
        // Held but not listed: another copy of the match turned up that was written first, and that one counts.
        var kept = goal.Games.Where(g => files.Contains(g.File) || !holds(g.File)).ToList();
        var known = kept.Select(g => g.File).ToHashSet();
        var lost = kept.Where(g => !files.Contains(g.File)).ToList();
        var added = history.Where(g => !known.Contains(g.File) && Counts(g) && Dashboard.PlayedAt(g) > goal.Start).Select(g => Game(s, g))
            .Where(g => !lost.Any(l => (l.At - g.At).Duration() <= ReplaySet.Slack)); // a copy of a game the history has lost
        return [.. kept.Concat(added).OrderBy(g => g.At).Take(Length)];
    }

    /// <summary>How much better <paramref name="now"/> is than <paramref name="before"/>, as a share of the bigger one.</summary>
    static double Better(GoalStat s, double before, double now) =>
        (s.LowerIsBetter ? before - now : now - before) / Math.Max(Math.Max(before, now), s.Percent ? 5 : 0.5);

    const double Rounding = 1e-9; // 2.3 - 1.8 is 0.4999999 in binary

    /// <summary>At least 15% better or worse.</summary>
    static bool IsNotable(double gap) => Math.Abs(gap) >= Baseline.Notable - Rounding;
    /// <summary>At least half a time a game, or 2 points.</summary>
    static bool IsFelt(GoalStat s, double before, double after) => Math.Abs(after - before) >= (s.Percent ? 2 : 0.5) - Rounding;

    /// <summary>The goal's verdict over these games; always no change when its two sides are not counted alike.</summary>
    public static GoalResult Judge(Goal goal, IReadOnlyList<GoalGame> games) => goal.Mixed ? GoalResult.NoChange : Judge(Stat(goal.Stat), goal.Baseline, games);

    /// <summary>
    /// Improved or worse only when the change is big enough to feel (15%, and half a time or 2 points) and luck rarely does the
    /// same: the games' before/after labels are shuffled within the wins and within the losses, so winning more is not progress.
    /// </summary>
    public static GoalResult Judge(GoalStat s, IReadOnlyList<GoalGame> before, IReadOnlyList<GoalGame> after)
    {
        if (Value(s, before) is not { } b || Value(s, after) is not { } a) return GoalResult.NoChange;
        var gap = Better(s, b, a);
        if (!IsNotable(gap) || !IsFelt(s, b, a)) return GoalResult.NoChange;

        const int rounds = 2000;
        var random = new Random(15); // fixed, so the same games always get the same verdict
        var groups = before.Concat(after).GroupBy(g => g.Result).Select(r => (Games: r.ToArray(), After: after.Count(g => g.Result == r.Key))).ToList();
        var asGood = 0;
        for (var i = 0; i < rounds; i++)
        {
            List<GoalGame> x = [], y = [];
            foreach (var (games, n) in groups)
            {
                random.Shuffle(games);
                y.AddRange(games[..n]);
                x.AddRange(games[n..]);
            }
            if (Value(s, x) is { } xb && Value(s, y) is { } ya && Better(s, xb, ya) is var g && (gap > 0 ? g >= gap - Rounding : g <= gap + Rounding)) asGood++;
        }
        return asGood > rounds * Luck ? GoalResult.NoChange : gap > 0 ? GoalResult.Improved : GoalResult.Worse;
    }

    public static string Format(GoalStat s, double v) => s.Percent
        ? v.ToString("0", CultureInfo.InvariantCulture) + "%"
        : v.ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>The coach's verdict without an AI (the numbers stand next to it): rule based like <see cref="CoachLine"/>.</summary>
    public static string LocalVerdict(Goal goal)
    {
        var s = Stat(goal.Stat);
        if (Value(s, goal.Games) is not { } after) return "Not one shot in fifteen games, so there's nothing to judge. You have to shoot first.";
        if (goal.Mixed) return "I count this one differently now and your older replays are gone, so there's nothing fair to compare. Call it a warm-up.";
        var before = Value(s, goal.Baseline) ?? after;
        var gap = Better(s, before, after);
        var looks = gap > 0 ? "Looks better" : "Looks worse";
        return goal.Result switch
        {
            GoalResult.Improved => "That doesn't look like luck, and I did check. Pick the next thing before it creeps back.",
            GoalResult.Worse => $"Wrong way. We had one job. {CoachLine.Fix(s.FixKey)}",
            _ when IsNotable(gap) && !IsFelt(s, before, after) => $"{looks}, but by less than {(s.Percent ? "2 points" : "0.5 a game")}. That's too small to call.",
            _ when IsNotable(gap) => $"{looks}, but {Length} games can do that by luck, so I'm not calling it.",
            _ => $"Fifteen games and it hasn't moved. {CoachLine.Fix(s.FixKey)}",
        };
    }
}
