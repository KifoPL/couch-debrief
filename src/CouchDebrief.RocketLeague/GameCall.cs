using System.Globalization;

namespace CouchDebrief.RocketLeague;

/// <summary>What kind of take a game earns. Only <see cref="Fix"/> carries a correction.</summary>
public enum CallKind { Fix, KeepItUp, TeammateLeft, TeammateIdle, TeammateMissed, CleanLoss }

/// <summary>
/// The one decision about a game that the take, the line under it, John's face and the Next game strip all follow, so they never
/// disagree. Code decides it from the numbers; the model only words it. Pure.
/// </summary>
/// <param name="Stat">The stat to fix, or the one to praise; null when none stands out (and for the teammate kinds).</param>
/// <param name="Teammate">The teammate's number behind a teammate kind: missed shots, or seconds stood still.</param>
public sealed record GameCall(CallKind Kind, StatVsUsual? Stat = null, double Teammate = 0, double Mine = 0)
{
    /// <summary>Earlier games with the same result and mode needed before "usual" is trusted.</summary>
    public const int MinUsual = 5;
    /// <summary>Clearly worse than usual: half as much again, and at least this many more (counts) or points more (percent).</summary>
    public const double WorseTimes = 1.5, WorseCount = 2, WorsePoints = 8;
    /// <summary>A single slip is not a habit: a count (or percentage) under this is never the thing to fix.</summary>
    public const double MinToFix = 2, MinPercentToFix = 5;
    /// <summary>The same match saved twice can differ by two missed shots, so a teammate needs at least three.</summary>
    public const double MateMissed = 3, MateMissedTimes = 3;
    /// <summary>Seconds a teammate stood still while the ball was in play (stretches of 10 s and up, summed).</summary>
    public const double MateIdleSeconds = 20;

    public bool NothingToFix => Kind != CallKind.Fix;
    public bool OnTeammate => Kind is CallKind.TeammateLeft or CallKind.TeammateIdle or CallKind.TeammateMissed;

    public static GameCall For(RocketLeagueMetrics game, GameVsUsual? usual = null, WinLossStat? focus = null)
    {
        var vs = usual ?? Baseline.Compare(game, []);
        var me = game.Players.GetValueOrDefault(game.Me);
        var candidates = vs.Stats.Where(s => !s.Better).ToList(); // what beat the usual game is never the fix, whatever the rule
        var bad = candidates.Where(s => ClearlyBad(s, vs.UsualCount, me)).OrderBy(s => s.Gap ?? 0).FirstOrDefault();
        var praise = vs.Stats.Where(s => s.Better).MaxBy(s => s.Gap);

        if (game.Result == "W")
            return bad is null || Dashboard.MateLeft(game) ? new(CallKind.KeepItUp, praise) : new(CallKind.Fix, bad);

        if (me is not null && ReplaySet.HasTeammates(game.TeamSize))
        {
            if (Dashboard.MateLeft(game)) return new(CallKind.TeammateLeft);
            var mates = game.Players.Where(p => p.Key != game.Me && p.Value.GetValueOrDefault("team") == me.GetValueOrDefault("team")).Select(p => p.Value).ToList();
            var idle = mates.Select(m => m.GetValueOrDefault("idle_seconds")).DefaultIfEmpty(0).Max();
            if (idle >= MateIdleSeconds) return new(CallKind.TeammateIdle, Teammate: idle);
            var mine = me.GetValueOrDefault("missed_shots");
            var missed = mates.Where(m => m.GetValueOrDefault("missed_shots") > m.GetValueOrDefault("shots"))
                .Select(m => m.GetValueOrDefault("missed_shots")).DefaultIfEmpty(0).Max();
            if (missed >= MateMissed && missed >= MateMissedTimes * Math.Max(1, mine)) return new(CallKind.TeammateMissed, Teammate: missed, Mine: mine);
        }

        // A loss: the clearly bad stat, else the one worse than the usual loss, else the long-term focus, if this game had it at all.
        static bool Counts(StatVsUsual s) => s.This >= (s.Percent ? MinPercentToFix : MinToFix);
        var fix = bad ?? candidates.Where(s => s.Worse && Counts(s)).MinBy(s => s.Gap)
                  ?? (focus is null ? null : candidates.FirstOrDefault(s => s.Key == focus.Key && Counts(s) && s.This > focus.Wins * (1 + Baseline.Notable)))
                  // Too few losses to know the usual one: fixed limits, so a new player's losses still get their one fix.
                  ?? (vs.UsualCount >= MinUsual ? null : candidates.Where(s => s.This >= FewGamesLimit(s.Key)).MaxBy(s => s.This / FewGamesLimit(s.Key)));
        return fix is null ? new(CallKind.CleanLoss, praise) : new(CallKind.Fix, fix);
    }

    static double FewGamesLimit(string key) => key switch { "missed_shots" => 2, "double_commits" => 3, "dc_behind" => 2, _ => 20 };

    static bool ClearlyBad(StatVsUsual s, int usualGames, IReadOnlyDictionary<string, double>? me)
    {
        // More shots off target than on is bad even when it is usual.
        if (s.Key == "missed_shots" && s.This >= MateMissed && s.This > (me?.GetValueOrDefault("shots") ?? 0)) return true;
        if (usualGames >= MinUsual && s.Usual is { } u) return s.This - u >= (s.Percent ? WorsePoints : WorseCount) && s.This >= WorseTimes * u;
        return s.Key switch { "double_commits" => s.This >= 5, "dc_behind" => s.This >= 3, "pct_zero_boost" => s.This >= 25, _ => false };
    }

    /// <summary>The chip in front of <see cref="Line"/>: always a word, so it never rests on colour.</summary>
    public string Mark(GameVsUsual vs) => OnTeammate ? "Tough luck"
        : vs.FirstOfKind ? "New bar"
        : Stat is { Better: true } ? "↑ Better"
        : Stat is { Worse: true } ? "↓ Worse" : "≈ Usual";

    /// <summary>The fact behind the take in one line, with both numbers.</summary>
    public string Line(GameVsUsual vs)
    {
        static string N(double v) => Math.Round(v).ToString("0", CultureInfo.InvariantCulture);
        return Kind switch
        {
            CallKind.TeammateLeft => "Your teammate left before the end.",
            CallKind.TeammateIdle => $"Your teammate stood still for {N(Teammate)} seconds.",
            CallKind.TeammateMissed => $"Missed shots: your teammate {N(Teammate)}, you {N(Mine)}.",
            _ when vs.FirstOfKind => Baseline.Verdict(vs),
            _ when Stat is not { } => $"About your usual {vs.Mode}{vs.Kind}. Nothing stands out.",
            _ => $"{(Stat!.Better ? "Better than" : Stat.Worse ? "Worse than" : "About")} your usual {vs.Mode}{vs.Kind}: {Stat.Label.ToLowerInvariant()} {Stat.ThisText}, you average {Stat.UsualText}.",
        };
    }
}
