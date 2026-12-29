using System.Globalization;

namespace CouchDebrief.RocketLeague;

/// <summary>
/// What the coach says about each goal against: plain facts from the replay, by rule, no AI. Every line is about the moment the
/// ball went in and only names what the replay holds.
/// </summary>
public static class ConcededNotes
{
    /// <summary>Closer to the middle of your own goal than this counts as being in the goalmouth, uu.</summary>
    const int Goalmouth = 1200;

    /// <summary>How many the other team scored, from the final score.</summary>
    public static int Count(RocketLeagueMetrics g) =>
        int.TryParse(g.Score.Split('-').LastOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    /// <summary>Every goal against, in order; games cached before <see cref="RocketLeagueMetrics.ConcededMoments"/> fall back to the old list.
    /// That one also holds goals without a team, whoever scored: with more of them than the score has, none can be trusted.</summary>
    public static IReadOnlyList<ConcededMoment> Moments(RocketLeagueMetrics g) =>
        g.ConcededMoments ?? (g.Conceded.Count > Count(g) ? [] : (ConcededMoment[])[.. g.Conceded.Select(c => new ConcededMoment(c.TimeSeconds, c, BoostKnown: c.MyBoost > 0))]);

    /// <summary>Time into the replay.</summary>
    public static string Time(ConcededMoment m) => $"{m.TimeSeconds / 60}:{m.TimeSeconds % 60:00}";

    static string Zone(int y) => y < -ReplayAnalyzer.Third ? "in your own third" : y > ReplayAnalyzer.Third ? "in their third" : "in midfield";

    public static string Line(ConcededMoment m, int? teamSize)
    {
        if (m.Demolished) return "You had just been demolished.";
        if (m.Where is not { } w) return "Your car wasn't on the pitch.";
        var mine = Zone(w.MyY);
        var place = w.DistOwnGoal < Goalmouth ? "in your goalmouth" : mine;
        var boost = !m.BoostKnown ? "" : w.MyBoost switch { 0 => " with no boost", >= 99 => " with full boost", var b => $" with {b} boost" };
        var you = $"You were {(w.LastBack ? "last back, " : "")}{place}{boost}.";
        if (!ReplaySet.HasTeammates(teamSize) || w.MateY is not { } mateY) return you;
        var mate = teamSize > 2 ? "Your deepest teammate" : "Your teammate";
        var theirs = Zone(mateY);
        var side = w.LastBack ? "ahead of" : mateY < w.MyY ? "behind" : "level with";
        return theirs == mine ? $"{you} {mate} was {theirs} too, {side} you." : $"{you} {mate} was {theirs}.";
    }
}
