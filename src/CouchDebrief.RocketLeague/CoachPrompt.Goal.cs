using System.Text.Json;
using CouchDebrief.Core;

namespace CouchDebrief.RocketLeague;

public static partial class CoachPrompt
{
    /// <summary>
    /// The rules for a take or a summary whose stat is another one than the running goal's: that stat is a fact, and the only thing to
    /// work on is the goal's. <paramref name="applies"/> is false where the goal's stat means nothing (double commits in 1v1).
    /// </summary>
    static string BesideGoal(string of, bool applies) =>
        $"The stat named in noticed stood out in {of}: say so as a plain fact with one or two numbers from the stats, and don't tell them to work on it. "
        + "Leave every other stat out, or use one that beat its usual value as praise. "
        + (applies ? $"They are in the middle of a goal on the stat named in goal, so the one concrete thing to try next is about that stat, said once. Don't claim it went badly in {of}."
            : "Give no advice for the next game.");

    /// <summary>Whether <paramref name="stat"/> is another thing to work on than the goal's; double commits while behind are the same habit.</summary>
    static bool Beside(string? goal, string? stat) => goal is not null && stat is not null && Goals.FixKeyOf(stat) != goal;

    /// <summary>
    /// The coach's words on a finished 15-game goal. The app has already decided the verdict (<see cref="Goals.Judge"/>) and shows it
    /// with both numbers; the model only words it. Same coach and voice as the per-game take.
    /// </summary>
    public static (string System, string User) BuildGoal(Goal goal, string coachFirst, CoachId coach = CoachId.John, PlayerPronouns player = PlayerPronouns.NotSet)
    {
        var s = Goals.Stat(goal.Stat);
        var before = Goals.Value(s, goal.Baseline) ?? 0;
        var after = Goals.Value(s, goal.Games); // null: no shot in all the goal's games
        var improved = goal.Result == GoalResult.Improved;
        var rules = $"The player worked on one stat for {Goals.Length} games and the goal is now over. Give your verdict in one or two short sentences: 30 words at most, "
                    + "under 220 characters. before and after are the stat's averages, better says which way is good, and verdict is already decided from all the games: "
                    + "say the same, never argue with it, soften it or turn it around. Talk about this stat only. Use one or both of the two numbers exactly as written, "
                    + "decimals included, and no other number about their play. "
                    + "shot_accuracy is the percent of their attempts that were on target. "
                    + goal.Result switch
                    {
                        _ when after is null => $"The verdict is no change, only because they took no shots at all in these {Goals.Length} games: say that there were no shots, "
                                                + "so there is nothing to compare, and never give a percentage for these games. Give one concrete thing to try next, said once.",
                        _ when goal.Mixed => "The verdict is no change, only because the app changed how it counts this stat during the goal and the older replays are gone, "
                                             + "so before and after can't be compared: say that, and don't say which number is better.",
                        GoalResult.Improved => "The verdict is improved: give them credit for it and let them know to keep it up. " + NoAdvice,
                        GoalResult.Worse => "The verdict is worse: it went the wrong way. Give one concrete thing to try next, said once.",
                        _ => "The verdict is no change: whatever gap there is between the numbers is too small or could be luck, so don't call it progress or a step back. "
                             + "Give one concrete thing to try next, said once.",
                    }
                    + (improved ? "" : $" If you want something good to say, it's that they saw all {Goals.Length} games through.");
        var stats = new Dictionary<string, object>
        {
            ["stat"] = s.Key,
            ["better"] = s.LowerIsBetter ? "lower" : "higher",
            ["unit"] = s.Key == "double_commits" ? "a game" : s.Key == "shot_accuracy" ? "of shot attempts" : "of the game",
            ["before"] = Goals.Format(s, before),
            ["after"] = after is { } a ? Goals.Format(s, a) : "no shots taken",
            ["games"] = Goals.Length,
            ["verdict"] = goal.Result switch { GoalResult.Improved => "improved", GoalResult.Worse => "worse", _ => "no change" },
        };
        // No Shape: those lines are about one game against the usual one.
        return ($"{Persona(coachFirst, coach, player)}\n\n{rules}{Joke((int)(before * 70 + (after ?? 0) * 10))}\n\n{Voice}\n\n{Stats}\n\n{Manner(coach, improved ? Moment.Plain : Moment.Fix, player)}",
            JsonSerializer.Serialize(stats, PromptJson.Default.DictionaryStringObject));
    }
}
